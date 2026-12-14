using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Addressables
{
    /// <summary>
    /// Ownership-focused wrapper around Unity Addressables.
    /// <para>
    /// Ownership rule: every load/instantiate call produces an independent <see cref="AssetLease{T}"/>
    /// or <see cref="InstanceLease"/> backed by its own Addressables operation handle. Unity's
    /// internal Addressables reference counter safely handles multiple callers sharing the same key,
    /// so this loader does not maintain a duplicate asset cache.
    /// </para>
    /// </summary>
    public sealed class AddressablesAssetLoader : IDisposable
    {
        private const string LogModule = "Addressables";

        private readonly IAddressablesBackend _backend;
        private readonly FrameworkLogger _logger;
        private readonly Dictionary<int, ITrackedLease> _activeLeases = new Dictionary<int, ITrackedLease>();
        private readonly HashSet<IPendingOperationControl> _inFlightOps = new HashSet<IPendingOperationControl>();

        private int _nextLeaseId;
        private int _activeAssetLeaseCount;
        private int _activeInstanceLeaseCount;
        private bool _isDisposed;

        public int ActiveAssetLeaseCount => _activeAssetLeaseCount;
        public int ActiveInstanceLeaseCount => _activeInstanceLeaseCount;
        public int ActiveTotalLeaseCount => _activeLeases.Count;
        public int InFlightOperationCount => _inFlightOps.Count;
        public bool IsDisposed => _isDisposed;

        public AddressablesAssetLoader(
            IAddressablesBackend backend = null,
            FrameworkLogger logger = null)
        {
            _backend = backend ?? UnityAddressablesBackend.Instance;
            _logger = logger ?? new FrameworkLogger();
        }

        // ------------------------------------------------------------------
        // Standard C# Task API (always available regardless of ZEFF_UNITASK)
        // ------------------------------------------------------------------

        public Task<AssetLease<T>> LoadAssetAsync<T>(object key, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            PendingAddressablesOperation<AssetLease<T>> pending = BeginLoadAsset<T>(key, cancellationToken);
            return ToTask(pending);
        }

        public Task<AssetLoadResult<T>> TryLoadAssetAsync<T>(object key, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            PendingAddressablesOperation<AssetLease<T>> pending = BeginLoadAsset<T>(key, cancellationToken);
            var tcs = new TaskCompletionSource<AssetLoadResult<T>>();
            pending.Subscribe(
                lease => tcs.TrySetResult(AssetLoadResult<T>.Success(lease)),
                error => tcs.TrySetResult(AssetLoadResult<T>.Failure(error)),
                () => tcs.TrySetResult(AssetLoadResult<T>.Canceled()));
            return tcs.Task;
        }

        public Task<InstanceLease> InstantiateAsync(
            object key,
            Transform parent = null,
            bool instantiateInWorldSpace = false,
            CancellationToken cancellationToken = default)
        {
            PendingAddressablesOperation<InstanceLease> pending =
                BeginInstantiate(key, parent, instantiateInWorldSpace, cancellationToken);
            return ToTask(pending);
        }

        public Task<InstanceLease> InstantiateAsync(
            object key,
            Vector3 position,
            Quaternion rotation,
            Transform parent = null,
            CancellationToken cancellationToken = default)
        {
            PendingAddressablesOperation<InstanceLease> pending =
                BeginInstantiate(key, position, rotation, parent, cancellationToken);
            return ToTask(pending);
        }

        public Task<InstanceLoadResult> TryInstantiateAsync(
            object key,
            Transform parent = null,
            bool instantiateInWorldSpace = false,
            CancellationToken cancellationToken = default)
        {
            PendingAddressablesOperation<InstanceLease> pending =
                BeginInstantiate(key, parent, instantiateInWorldSpace, cancellationToken);
            var tcs = new TaskCompletionSource<InstanceLoadResult>();
            pending.Subscribe(
                lease => tcs.TrySetResult(InstanceLoadResult.Success(lease)),
                error => tcs.TrySetResult(InstanceLoadResult.Failure(error)),
                () => tcs.TrySetResult(InstanceLoadResult.Canceled()));
            return tcs.Task;
        }

        // ------------------------------------------------------------------
        // Low-level callback entry points (shared with ZeffStudio.Framework.UniTask)
        // ------------------------------------------------------------------

        /// <summary>
        /// Starts an Addressables asset load without allocating a <see cref="Task"/>.
        /// Used internally by both the Task API and the optional <c>ZeffStudio.Framework.UniTask</c> extensions.
        /// </summary>
        public PendingAddressablesOperation<AssetLease<T>> BeginLoadAsset<T>(
            object key,
            CancellationToken cancellationToken = default) where T : UnityEngine.Object
        {
            if (_isDisposed)
            {
                return PendingAddressablesOperation<AssetLease<T>>.CreateFailed(
                    new ObjectDisposedException(nameof(AddressablesAssetLoader)));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PendingAddressablesOperation<AssetLease<T>>.CreateCanceled();
            }

            if (!_backend.ValidateKey(key, out string keyDescription, out string validationError))
            {
                var ex = new AddressablesLoadException(keyDescription, validationError);
                _logger.Error(LogModule, $"Invalid key for LoadAsset<{typeof(T).Name}>: {validationError}");
                return PendingAddressablesOperation<AssetLease<T>>.CreateFailed(ex);
            }

            IAddressablesOperation<T> op;
            try
            {
                op = _backend.LoadAssetAsync<T>(key);
            }
            catch (Exception ex)
            {
                var wrapped = new AddressablesLoadException(
                    keyDescription,
                    $"Failed to start Addressables load for '{keyDescription}' ({typeof(T).Name}).",
                    ex);
                _logger.Error(LogModule, wrapped.Message);
                return PendingAddressablesOperation<AssetLease<T>>.CreateFailed(wrapped);
            }

            var pending = new PendingAddressablesOperation<AssetLease<T>>();
            _inFlightOps.Add(pending);
            pending.AttachCancellation(cancellationToken, () => _inFlightOps.Remove(pending));

            op.OnCompleted(completedOp =>
            {
                // If caller canceled (e.g. left scene) or loader was disposed while loading,
                // release the completed handle immediately so nothing leaks.
                if (pending.IsSettled || _isDisposed)
                {
                    _logger.Verbose(
                        LogModule,
                        $"Releasing canceled/abandoned asset load '{keyDescription}' ({typeof(T).Name}) on completion.");
                    completedOp.Release();
                    return;
                }

                if (!completedOp.Succeeded || completedOp.Result == null)
                {
                    Exception inner = completedOp.OperationException;
                    completedOp.Release();

                    var loadEx = new AddressablesLoadException(
                        keyDescription,
                        $"Addressables failed to load asset '{keyDescription}' as {typeof(T).Name}.",
                        inner);
                    _logger.Error(LogModule, loadEx.Message);
                    pending.TryCompleteFailure(loadEx);
                    return;
                }

                int leaseId = ++_nextLeaseId;
                var lease = new AssetLease<T>(leaseId, keyDescription, completedOp.Result, releasedLease =>
                {
                    if (_activeLeases.Remove(releasedLease.LeaseId))
                    {
                        _activeAssetLeaseCount--;
                    }

                    completedOp.Release();
                    _logger.Verbose(LogModule, $"Released AssetLease #{releasedLease.LeaseId} ('{keyDescription}').");
                });

                _activeLeases.Add(leaseId, lease);
                _activeAssetLeaseCount++;

                if (!pending.TryCompleteSuccess(lease))
                {
                    // Guard against synchronous race during cancellation callback.
                    lease.Release();
                }
                else
                {
                    _logger.Verbose(LogModule, $"Acquired AssetLease #{leaseId} ('{keyDescription}', {typeof(T).Name}).");
                }
            });

            return pending;
        }

        /// <summary>
        /// Starts an Addressables instantiate operation without allocating a <see cref="Task"/>.
        /// </summary>
        public PendingAddressablesOperation<InstanceLease> BeginInstantiate(
            object key,
            Transform parent = null,
            bool instantiateInWorldSpace = false,
            CancellationToken cancellationToken = default)
        {
            return BeginInstantiateInternal(
                key,
                () => _backend.InstantiateAsync(key, parent, instantiateInWorldSpace),
                cancellationToken);
        }

        /// <summary>
        /// Starts a positioned Addressables instantiate operation without allocating a <see cref="Task"/>.
        /// </summary>
        public PendingAddressablesOperation<InstanceLease> BeginInstantiate(
            object key,
            Vector3 position,
            Quaternion rotation,
            Transform parent = null,
            CancellationToken cancellationToken = default)
        {
            return BeginInstantiateInternal(
                key,
                () => _backend.InstantiateAsync(key, position, rotation, parent),
                cancellationToken);
        }

        private PendingAddressablesOperation<InstanceLease> BeginInstantiateInternal(
            object key,
            Func<IAddressablesOperation<GameObject>> startOperation,
            CancellationToken cancellationToken)
        {
            if (_isDisposed)
            {
                return PendingAddressablesOperation<InstanceLease>.CreateFailed(
                    new ObjectDisposedException(nameof(AddressablesAssetLoader)));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PendingAddressablesOperation<InstanceLease>.CreateCanceled();
            }

            if (!_backend.ValidateKey(key, out string keyDescription, out string validationError))
            {
                var ex = new AddressablesLoadException(keyDescription, validationError);
                _logger.Error(LogModule, $"Invalid key for Instantiate: {validationError}");
                return PendingAddressablesOperation<InstanceLease>.CreateFailed(ex);
            }

            IAddressablesOperation<GameObject> op;
            try
            {
                op = startOperation();
            }
            catch (Exception ex)
            {
                var wrapped = new AddressablesLoadException(
                    keyDescription,
                    $"Failed to start Addressables instantiate for '{keyDescription}'.",
                    ex);
                _logger.Error(LogModule, wrapped.Message);
                return PendingAddressablesOperation<InstanceLease>.CreateFailed(wrapped);
            }

            var pending = new PendingAddressablesOperation<InstanceLease>();
            _inFlightOps.Add(pending);
            pending.AttachCancellation(cancellationToken, () => _inFlightOps.Remove(pending));

            op.OnCompleted(completedOp =>
            {
                if (pending.IsSettled || _isDisposed)
                {
                    _logger.Verbose(
                        LogModule,
                        $"Releasing canceled/abandoned instance load '{keyDescription}' on completion.");
                    completedOp.Release();
                    return;
                }

                if (!completedOp.Succeeded || completedOp.Result == null)
                {
                    Exception inner = completedOp.OperationException;
                    completedOp.Release();

                    var loadEx = new AddressablesLoadException(
                        keyDescription,
                        $"Addressables failed to instantiate '{keyDescription}'.",
                        inner);
                    _logger.Error(LogModule, loadEx.Message);
                    pending.TryCompleteFailure(loadEx);
                    return;
                }

                int leaseId = ++_nextLeaseId;
                var lease = new InstanceLease(leaseId, keyDescription, completedOp.Result, releasedLease =>
                {
                    if (_activeLeases.Remove(releasedLease.LeaseId))
                    {
                        _activeInstanceLeaseCount--;
                    }

                    completedOp.Release();
                    _logger.Verbose(LogModule, $"Released InstanceLease #{releasedLease.LeaseId} ('{keyDescription}').");
                });

                _activeLeases.Add(leaseId, lease);
                _activeInstanceLeaseCount++;

                if (!pending.TryCompleteSuccess(lease))
                {
                    lease.Release();
                }
                else
                {
                    _logger.Verbose(LogModule, $"Acquired InstanceLease #{leaseId} ('{keyDescription}').");
                }
            });

            return pending;
        }

        // ------------------------------------------------------------------
        // Diagnostics & Cleanup
        // ------------------------------------------------------------------

        public void CopyActiveLeasesDebugInfo(List<AddressablesLeaseDebugInfo> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            foreach (KeyValuePair<int, ITrackedLease> entry in _activeLeases)
            {
                destination.Add(entry.Value.GetDebugInfo());
            }
        }

        /// <summary>
        /// Cancels all in-flight operations (so their handles auto-release on completion) and
        /// releases all currently active leases tracked by this loader.
        /// </summary>
        public void ReleaseAll()
        {
            if (_inFlightOps.Count > 0)
            {
                var pendingSnapshot = new List<IPendingOperationControl>(_inFlightOps);
                for (int i = 0; i < pendingSnapshot.Count; i++)
                {
                    pendingSnapshot[i].AbandonFromLoader();
                }

                _inFlightOps.Clear();
            }

            if (_activeLeases.Count > 0)
            {
                var leaseSnapshot = new List<ITrackedLease>(_activeLeases.Values);
                for (int i = leaseSnapshot.Count - 1; i >= 0; i--)
                {
                    leaseSnapshot[i].ReleaseFromOwner();
                }

                _activeLeases.Clear();
                _activeAssetLeaseCount = 0;
                _activeInstanceLeaseCount = 0;
            }
        }

        /// <summary>
        /// Returns a stable human-readable identifier for <paramref name="key"/> (including
        /// <c>AssetReference</c> GUIDs) using the configured <see cref="IAddressablesBackend"/>.
        /// </summary>
        public string DescribeKey(object key)
        {
            _backend.ValidateKey(key, out string keyDescription, out _);
            return keyDescription ?? "<null>";
        }

        // ------------------------------------------------------------------
        // Label Batch Loading & Remote Downloads (Addressables 1.21+ / 2.x)
        // ------------------------------------------------------------------

        private readonly List<DownloadProgressTracker> _activeDownloads = new List<DownloadProgressTracker>();

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed || _activeDownloads.Count == 0)
            {
                return;
            }

            for (int i = _activeDownloads.Count - 1; i >= 0; i--)
            {
                DownloadProgressTracker tracker = _activeDownloads[i];
                tracker.Progress?.Report(tracker.Operation.PercentComplete);
                if (tracker.Operation.IsDone)
                {
                    _activeDownloads.RemoveAt(i);
                }
            }
        }

        public Task<AssetGroupLease<T>> LoadAssetsByLabelAsync<T>(object labelOrKey, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            return ToTask(BeginLoadAssetsByLabel<T>(labelOrKey, cancellationToken));
        }

        public PendingAddressablesOperation<AssetGroupLease<T>> BeginLoadAssetsByLabel<T>(
            object labelOrKey,
            CancellationToken cancellationToken = default) where T : UnityEngine.Object
        {
            if (_isDisposed)
            {
                return PendingAddressablesOperation<AssetGroupLease<T>>.CreateFailed(
                    new ObjectDisposedException(nameof(AddressablesAssetLoader)));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PendingAddressablesOperation<AssetGroupLease<T>>.CreateCanceled();
            }

            if (!(_backend is IAddressablesExtendedBackend extended))
            {
                return PendingAddressablesOperation<AssetGroupLease<T>>.CreateFailed(
                    new NotSupportedException($"Configured backend '{_backend.GetType().Name}' does not implement IAddressablesExtendedBackend."));
            }

            if (!_backend.ValidateKey(labelOrKey, out string keyDescription, out string validationError))
            {
                return PendingAddressablesOperation<AssetGroupLease<T>>.CreateFailed(
                    new AddressablesLoadException(keyDescription, validationError));
            }

            IAddressablesOperation<IList<T>> op;
            try
            {
                op = extended.LoadAssetsAsync<T>(labelOrKey);
            }
            catch (Exception ex)
            {
                return PendingAddressablesOperation<AssetGroupLease<T>>.CreateFailed(
                    new AddressablesLoadException(keyDescription, $"Failed to start LoadAssetsByLabel<{typeof(T).Name}>('{keyDescription}').", ex));
            }

            var pending = new PendingAddressablesOperation<AssetGroupLease<T>>();
            _inFlightOps.Add(pending);
            pending.AttachCancellation(cancellationToken, () => _inFlightOps.Remove(pending));

            op.OnCompleted(completedOp =>
            {
                if (pending.IsSettled || _isDisposed)
                {
                    completedOp.Release();
                    return;
                }

                if (!completedOp.Succeeded || completedOp.Result == null)
                {
                    Exception inner = completedOp.OperationException;
                    completedOp.Release();
                    var loadEx = new AddressablesLoadException(
                        keyDescription,
                        $"Addressables failed to load asset group '{keyDescription}' as {typeof(T).Name}.",
                        inner);
                    _logger.Error(LogModule, loadEx.Message);
                    pending.TryCompleteFailure(loadEx);
                    return;
                }

                var snapshot = new List<T>(completedOp.Result);
                int leaseId = ++_nextLeaseId;
                var lease = new AssetGroupLease<T>(leaseId, keyDescription, snapshot, releasedLease =>
                {
                    if (_activeLeases.Remove(releasedLease.LeaseId))
                    {
                        _activeAssetLeaseCount--;
                    }

                    completedOp.Release();
                });

                _activeLeases.Add(leaseId, lease);
                _activeAssetLeaseCount++;

                if (!pending.TryCompleteSuccess(lease))
                {
                    lease.Release();
                }
            });

            return pending;
        }

        public Task<long> GetDownloadSizeAsync(object key, CancellationToken cancellationToken = default)
        {
            return ToTask(BeginGetDownloadSize(key, cancellationToken));
        }

        public PendingAddressablesOperation<long> BeginGetDownloadSize(object key, CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                return PendingAddressablesOperation<long>.CreateFailed(new ObjectDisposedException(nameof(AddressablesAssetLoader)));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PendingAddressablesOperation<long>.CreateCanceled();
            }

            if (!(_backend is IAddressablesExtendedBackend extended))
            {
                return PendingAddressablesOperation<long>.CreateFailed(
                    new NotSupportedException($"Configured backend '{_backend.GetType().Name}' does not implement IAddressablesExtendedBackend."));
            }

            if (!_backend.ValidateKey(key, out string keyDescription, out string validationError))
            {
                return PendingAddressablesOperation<long>.CreateFailed(new AddressablesLoadException(keyDescription, validationError));
            }

            IAddressablesOperation<long> op;
            try
            {
                op = extended.GetDownloadSizeAsync(key);
            }
            catch (Exception ex)
            {
                return PendingAddressablesOperation<long>.CreateFailed(
                    new AddressablesLoadException(keyDescription, $"Failed to query download size for '{keyDescription}'.", ex));
            }

            var pending = new PendingAddressablesOperation<long>();
            _inFlightOps.Add(pending);
            pending.AttachCancellation(cancellationToken, () => _inFlightOps.Remove(pending));

            op.OnCompleted(completedOp =>
            {
                bool succeeded = completedOp.Succeeded;
                long size = succeeded ? completedOp.Result : 0L;
                Exception err = completedOp.OperationException;
                completedOp.Release();

                if (pending.IsSettled || _isDisposed)
                {
                    return;
                }

                if (!succeeded)
                {
                    pending.TryCompleteFailure(new AddressablesLoadException(
                        keyDescription,
                        $"Failed to get download size for '{keyDescription}'.",
                        err));
                    return;
                }

                pending.TryCompleteSuccess(size);
            });

            return pending;
        }

        public Task<bool> DownloadDependenciesAsync(
            object key,
            IProgress<float> progress = null,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            return ToTask(BeginDownloadDependencies(key, progress, maxRetries, cancellationToken));
        }

        public PendingAddressablesOperation<bool> BeginDownloadDependencies(
            object key,
            IProgress<float> progress = null,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                return PendingAddressablesOperation<bool>.CreateFailed(new ObjectDisposedException(nameof(AddressablesAssetLoader)));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PendingAddressablesOperation<bool>.CreateCanceled();
            }

            if (!(_backend is IAddressablesExtendedBackend extended))
            {
                return PendingAddressablesOperation<bool>.CreateFailed(
                    new NotSupportedException($"Configured backend '{_backend.GetType().Name}' does not implement IAddressablesExtendedBackend."));
            }

            if (!_backend.ValidateKey(key, out string keyDescription, out string validationError))
            {
                return PendingAddressablesOperation<bool>.CreateFailed(new AddressablesLoadException(keyDescription, validationError));
            }

            var pending = new PendingAddressablesOperation<bool>();
            _inFlightOps.Add(pending);
            pending.AttachCancellation(cancellationToken, () => _inFlightOps.Remove(pending));

            StartDownloadAttempt(extended, key, keyDescription, progress, Math.Max(0, maxRetries), 0, pending);
            return pending;
        }

        private void StartDownloadAttempt(
            IAddressablesExtendedBackend extended,
            object key,
            string keyDescription,
            IProgress<float> progress,
            int maxRetries,
            int attemptIndex,
            PendingAddressablesOperation<bool> pending)
        {
            if (pending.IsSettled || _isDisposed)
            {
                return;
            }

            IDownloadDependenciesOperation op;
            try
            {
                op = extended.DownloadDependenciesAsync(key);
            }
            catch (Exception ex)
            {
                if (attemptIndex < maxRetries)
                {
                    StartDownloadAttempt(extended, key, keyDescription, progress, maxRetries, attemptIndex + 1, pending);
                    return;
                }

                pending.TryCompleteFailure(new AddressablesLoadException(
                    keyDescription,
                    $"Failed to start dependency download for '{keyDescription}'.",
                    ex));
                return;
            }

            DownloadProgressTracker tracker = null;
            if (progress != null)
            {
                tracker = new DownloadProgressTracker(op, progress);
                _activeDownloads.Add(tracker);
            }

            op.OnCompleted(completedOp =>
            {
                if (tracker != null)
                {
                    _activeDownloads.Remove(tracker);
                }

                bool succeeded = completedOp.Succeeded;
                Exception err = completedOp.OperationException;
                completedOp.Release();

                if (pending.IsSettled || _isDisposed)
                {
                    return;
                }

                if (succeeded)
                {
                    progress?.Report(1f);
                    pending.TryCompleteSuccess(true);
                    return;
                }

                if (attemptIndex < maxRetries)
                {
                    _logger.Warning(
                        LogModule,
                        $"Download attempt {attemptIndex + 1} failed for '{keyDescription}'. Retrying ({attemptIndex + 1}/{maxRetries}).");
                    StartDownloadAttempt(extended, key, keyDescription, progress, maxRetries, attemptIndex + 1, pending);
                    return;
                }

                pending.TryCompleteFailure(new AddressablesLoadException(
                    keyDescription,
                    $"Failed to download dependencies for '{keyDescription}' after {attemptIndex + 1} attempt(s).",
                    err));
            });
        }

        private sealed class DownloadProgressTracker
        {
            public readonly IDownloadDependenciesOperation Operation;
            public readonly IProgress<float> Progress;

            public DownloadProgressTracker(IDownloadDependenciesOperation operation, IProgress<float> progress)
            {
                Operation = operation;
                Progress = progress;
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _activeDownloads.Clear();
            ReleaseAll();
        }

        private static Task<TResult> ToTask<TResult>(PendingAddressablesOperation<TResult> pending)
        {
            var tcs = new TaskCompletionSource<TResult>();
            pending.Subscribe(
                result => tcs.TrySetResult(result),
                error => tcs.TrySetException(error),
                () => tcs.TrySetCanceled());
            return tcs.Task;
        }
    }
}
