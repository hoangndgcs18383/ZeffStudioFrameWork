using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Pooling
{
    /// <summary>
    /// Instantiation adapter used by <see cref="AddressablesPrefabPool{T}"/>.
    /// Production code uses <see cref="UnityPrefabInstanceAdapter{T}"/>; tests may supply
    /// a lightweight test double to verify teardown order without Unity's native Object.Instantiate.
    /// </summary>
    public interface IPrefabInstanceAdapter<T> where T : class
    {
        bool ValidatePrefab(GameObject prefab, out string error);
        T InstantiateInactive(GameObject prefab, Transform container);
        void ActivateForRent(T instance, Transform parent, bool applyPose, Vector3 position, Quaternion rotation);
        void DeactivateForReturn(T instance, Transform container, bool resetLocalTransform, GameObject prefab);
        void DestroyInstance(T instance);
        bool IsAlive(T instance);
    }

    public sealed class UnityComponentPrefabAdapter<T> : IPrefabInstanceAdapter<T> where T : Component
    {
        public static readonly UnityComponentPrefabAdapter<T> Instance = new UnityComponentPrefabAdapter<T>();

        public bool ValidatePrefab(GameObject prefab, out string error)
        {
            if (prefab == null)
            {
                error = "Loaded Addressables prefab is null.";
                return false;
            }

            if (!prefab.TryGetComponent<T>(out _))
            {
                error = $"Loaded Addressables prefab '{prefab.name}' does not contain required component {typeof(T).Name}.";
                return false;
            }

            error = null;
            return true;
        }

        public T InstantiateInactive(GameObject prefab, Transform container)
        {
            GameObject go = UnityEngine.Object.Instantiate(prefab, container);
            go.SetActive(false);
            return go.GetComponent<T>();
        }

        public void ActivateForRent(T instance, Transform parent, bool applyPose, Vector3 position, Quaternion rotation)
        {
            Transform tr = instance.transform;
            tr.SetParent(parent, false);
            if (applyPose)
            {
                tr.SetPositionAndRotation(position, rotation);
            }

            if (!instance.gameObject.activeSelf)
            {
                instance.gameObject.SetActive(true);
            }
        }

        public void DeactivateForReturn(T instance, Transform container, bool resetLocalTransform, GameObject prefab)
        {
            if (instance == null)
            {
                return;
            }

            instance.gameObject.SetActive(false);
            Transform tr = instance.transform;
            if (container != null)
            {
                tr.SetParent(container, false);
            }

            if (resetLocalTransform)
            {
                tr.localPosition = Vector3.zero;
                tr.localRotation = Quaternion.identity;
                tr.localScale = prefab != null ? prefab.transform.localScale : Vector3.one;
            }
        }

        public void DestroyInstance(T instance)
        {
            if (instance != null)
            {
                UnityEngine.Object.Destroy(instance.gameObject);
            }
        }

        public bool IsAlive(T instance) => instance != null;
    }

    /// <summary>
    /// Prefab pool whose source prefab is loaded via <see cref="AddressablesAssetLoader"/>.
    /// <para>
    /// Resource ownership guarantee:
    /// 1. The pool loads the prefab asset once and retains its <see cref="AssetLease{GameObject}"/>
    ///    for the entire lifetime of all pooled and rented instances.
    /// 2. On <see cref="Dispose"/>, the pool MUST handle all active (currently rented) instances and
    ///    all idle instances FIRST, destroying every instance before finally releasing the
    ///    Addressables <see cref="AssetLease{GameObject}"/>.
    /// </para>
    /// </summary>
    public sealed class AddressablesPrefabPool<T> : IManagedPool where T : class
    {
        private const string LogModule = "Pooling";

        private readonly AddressablesAssetLoader _assetLoader;
        private readonly object _addressablesKey;
        private readonly IPrefabInstanceAdapter<T> _adapter;
        private readonly Transform _containerParent;
        private readonly PoolOptions _options;
        private readonly FrameworkLogger _logger;
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();

        private Transform _container;
        private bool _ownsContainer;
        private AssetLease<GameObject> _prefabLease;
        private ObjectPool<T> _innerPool;
        private PendingAddressablesOperation<AssetLease<GameObject>> _inFlightPrefabLoad;
        private readonly List<LoadWaiter> _loadWaiters = new List<LoadWaiter>();

        private Transform _pendingRentParent;
        private bool _pendingApplyPose;
        private Vector3 _pendingPosition;
        private Quaternion _pendingRotation;

        private bool _isDisposed;

        public string PoolName { get; }
        public bool IsPrefabLoaded => !_isDisposed && _prefabLease != null && _prefabLease.IsValid;
        public int ActiveCount => _innerPool?.ActiveCount ?? 0;
        public int IdleCount => _innerPool?.IdleCount ?? 0;
        public int TotalCreatedCount => _innerPool?.TotalCreatedCount ?? 0;
        public int MaxSize => _options.MaxSize;
        public bool IsDisposed => _isDisposed;

        public AddressablesPrefabPool(
            AddressablesAssetLoader assetLoader,
            object addressablesKey,
            IPrefabInstanceAdapter<T> adapter,
            Transform containerParent = null,
            PoolOptions? options = null,
            FrameworkLogger logger = null)
        {
            _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
            _addressablesKey = addressablesKey ?? throw new ArgumentNullException(nameof(addressablesKey));
            _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
            _containerParent = containerParent;
            _options = options ?? PoolOptions.Default;
            _logger = logger ?? new FrameworkLogger();

            PoolName = string.IsNullOrEmpty(_options.PoolName)
                ? $"[AddressablesPool] {addressablesKey}"
                : _options.PoolName;
        }

        // ------------------------------------------------------------------
        // Standard C# Task API
        // ------------------------------------------------------------------

        public Task EnsurePrefabLoadedAsync(CancellationToken cancellationToken = default)
        {
            var tcs = new TaskCompletionSource<bool>();
            BeginEnsurePrefabLoaded(
                cancellationToken,
                onLoaded: () => tcs.TrySetResult(true),
                onFailed: ex => tcs.TrySetException(ex),
                onCanceled: () => tcs.TrySetCanceled());
            return tcs.Task;
        }

        public async Task PrewarmAsync(int count, CancellationToken cancellationToken = default)
        {
            await EnsurePrefabLoadedAsync(cancellationToken).ConfigureAwait(false);
            ThrowIfDisposed();
            _innerPool.Prewarm(count);
        }

        /// <summary>
        /// Loads the Addressables prefab once, then prewarms idle instances across frames to avoid spikes.
        /// </summary>
        public async Task PrewarmSpreadAsync(
            int totalCount,
            int instancesPerFrame = 2,
            Func<CancellationToken, Task> yieldNextFrame = null,
            CancellationToken cancellationToken = default)
        {
            if (totalCount <= 0)
            {
                return;
            }

            await EnsurePrefabLoadedAsync(cancellationToken).ConfigureAwait(false);
            ThrowIfDisposed();

            int batchSize = Math.Max(1, instancesPerFrame);
            int target = MaxSize > 0 ? Math.Min(totalCount, MaxSize) : totalCount;
            while (IdleCount < target && !_isDisposed)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int nextTarget = Math.Min(target, IdleCount + batchSize);
                _innerPool.Prewarm(nextTarget);
                if (IdleCount < target)
                {
                    if (yieldNextFrame != null)
                    {
                        await yieldNextFrame(cancellationToken);
                    }
                    else
                    {
                        await Task.Yield();
                    }
                }
            }
        }

        public async Task<T> RentAsync(Transform parent = null, CancellationToken cancellationToken = default)
        {
            await EnsurePrefabLoadedAsync(cancellationToken).ConfigureAwait(false);
            return Rent(parent);
        }

        public async Task<T> RentAsync(
            Vector3 position,
            Quaternion rotation,
            Transform parent = null,
            CancellationToken cancellationToken = default)
        {
            await EnsurePrefabLoadedAsync(cancellationToken).ConfigureAwait(false);
            return Rent(position, rotation, parent);
        }

        // ------------------------------------------------------------------
        // Synchronous API (after EnsurePrefabLoadedAsync / PrewarmAsync)
        // ------------------------------------------------------------------

        /// <summary>
        /// Prewarms idle instances synchronously. Requires the prefab to be loaded first.
        /// </summary>
        public void PrewarmLoaded(int count)
        {
            ThrowIfDisposed();
            EnsureLoadedForSyncCall();
            _innerPool.Prewarm(count);
        }

        /// <summary>
        /// Rents an instance synchronously. Requires <see cref="IsPrefabLoaded"/> to be true
        /// (call <see cref="PrewarmAsync"/> or <see cref="EnsurePrefabLoadedAsync"/> beforehand).
        /// </summary>
        public T Rent(Transform parent = null)
        {
            ThrowIfDisposed();
            EnsureLoadedForSyncCall();
            _pendingRentParent = parent;
            _pendingApplyPose = false;
            try
            {
                return _innerPool.Rent();
            }
            finally
            {
                _pendingRentParent = null;
                _pendingApplyPose = false;
            }
        }

        public T Rent(Vector3 position, Quaternion rotation, Transform parent = null)
        {
            ThrowIfDisposed();
            EnsureLoadedForSyncCall();
            _pendingRentParent = parent;
            _pendingApplyPose = true;
            _pendingPosition = position;
            _pendingRotation = rotation;
            try
            {
                return _innerPool.Rent();
            }
            finally
            {
                _pendingRentParent = null;
                _pendingApplyPose = false;
            }
        }

        public void Return(T instance)
        {
            TryReturn(instance);
        }

        public bool TryReturn(T instance)
        {
            if (_isDisposed || _innerPool == null)
            {
                _logger.Warning(LogModule, $"[{PoolName}] Ignored Return because pool is disposed or not initialized.");
                return false;
            }

            return _innerPool.TryReturn(instance);
        }

        /// <summary>
        /// Callback-based prefab load entry point shared between Task API and optional UniTask extensions.
        /// Coalesces concurrent load requests onto a single underlying Addressables asset load.
        /// </summary>
        public void BeginEnsurePrefabLoaded(
            CancellationToken cancellationToken,
            Action onLoaded,
            Action<Exception> onFailed,
            Action onCanceled)
        {
            if (_isDisposed)
            {
                onFailed?.Invoke(new ObjectDisposedException(PoolName));
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                onCanceled?.Invoke();
                return;
            }

            if (IsPrefabLoaded)
            {
                onLoaded?.Invoke();
                return;
            }

            var waiter = new LoadWaiter(onLoaded, onFailed, onCanceled);
            if (cancellationToken.CanBeCanceled)
            {
                waiter.AttachCancellation(cancellationToken, () => _loadWaiters.Remove(waiter));
            }

            _loadWaiters.Add(waiter);

            if (_inFlightPrefabLoad != null)
            {
                return;
            }

            // Tie the actual prefab load to the pool's lifetime token (not an individual waiter's token)
            // so canceling one caller does not abort another concurrent caller waiting on the same pool.
            PendingAddressablesOperation<AssetLease<GameObject>> pending =
                _assetLoader.BeginLoadAsset<GameObject>(_addressablesKey, _lifetimeCts.Token);
            _inFlightPrefabLoad = pending;

            pending.Subscribe(
                onSucceeded: OnPrefabLoadSucceeded,
                onFailed: OnPrefabLoadFailed,
                onCanceled: OnPrefabLoadCanceled);
        }

        /// <summary>
        /// Closes the pool in strict resource-safety order:
        /// 1. Cancel any in-flight prefab load.
        /// 2. Dispose inner pool (handles all active rented instances AND idle instances, destroying every instance).
        /// 3. Destroy container GameObject (if owned).
        /// 4. Release the Addressables <see cref="AssetLease{GameObject}"/> ONLY after all instances are destroyed.
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;

            // Step 1: Cancel in-flight prefab load & notify any pending waiters.
            if (!_lifetimeCts.IsCancellationRequested)
            {
                _lifetimeCts.Cancel();
            }

            _lifetimeCts.Dispose();
            CancelAllWaiters();
            _inFlightPrefabLoad = null;

            // Step 2: Handle all active (rented) instances and idle instances BEFORE releasing prefab asset.
            if (_innerPool != null)
            {
                _innerPool.Dispose();
                _innerPool = null;
            }

            // Step 3: Destroy pool hierarchy container if created.
            if (_ownsContainer && _container != null)
            {
                UnityEngine.Object.Destroy(_container.gameObject);
                _container = null;
                _ownsContainer = false;
            }

            // Step 4: Only now release the Addressables prefab resource.
            if (_prefabLease != null)
            {
                _prefabLease.Release();
                _prefabLease = null;
            }
        }

        public PoolDebugSnapshot GetDebugSnapshot()
        {
            return new PoolDebugSnapshot(
                PoolName,
                typeof(T).Name,
                ActiveCount,
                IdleCount,
                TotalCreatedCount,
                MaxSize,
                holdsAddressablesResource: _prefabLease != null && !_prefabLease.IsReleased,
                isDisposed: _isDisposed);
        }

        private void OnPrefabLoadSucceeded(AssetLease<GameObject> lease)
        {
            _inFlightPrefabLoad = null;

            if (_isDisposed)
            {
                lease.Release();
                CancelAllWaiters();
                return;
            }

            if (!_adapter.ValidatePrefab(lease.Asset, out string validationError))
            {
                lease.Release();
                var error = new InvalidOperationException($"[{PoolName}] {validationError}");
                _logger.Error(LogModule, error.Message);
                FailAllWaiters(error);
                return;
            }

            _prefabLease = lease;
            InitializeInnerPool(lease.Asset);
            SucceedAllWaiters();
        }

        private void OnPrefabLoadFailed(Exception error)
        {
            _inFlightPrefabLoad = null;
            FailAllWaiters(error);
        }

        private void OnPrefabLoadCanceled()
        {
            _inFlightPrefabLoad = null;
            CancelAllWaiters();
        }

        private void InitializeInnerPool(GameObject prefab)
        {
            if (_containerParent != null || typeof(Component).IsAssignableFrom(typeof(T)))
            {
                // Create a readable hierarchy container when running with Unity components.
                if (typeof(Component).IsAssignableFrom(typeof(T)))
                {
                    var containerGo = new GameObject(PoolName);
                    if (_containerParent != null)
                    {
                        containerGo.transform.SetParent(_containerParent, false);
                    }

                    _container = containerGo.transform;
                    _ownsContainer = true;
                }
            }

            PoolOptions poolOptions = _options;
            poolOptions.PoolName = PoolName;

            _innerPool = new ObjectPool<T>(
                createFunc: () => _adapter.InstantiateInactive(prefab, _container),
                onRent: instance => _adapter.ActivateForRent(
                    instance,
                    _pendingRentParent,
                    _pendingApplyPose,
                    _pendingPosition,
                    _pendingRotation),
                onReturn: instance => _adapter.DeactivateForReturn(
                    instance,
                    _container,
                    _options.ResetLocalTransformOnReturn,
                    prefab),
                onDestroy: _adapter.DestroyInstance,
                isAlive: _adapter.IsAlive,
                options: poolOptions,
                logger: _logger);
        }

        private void SucceedAllWaiters()
        {
            List<LoadWaiter> snapshot = DrainWaiters();
            for (int i = 0; i < snapshot.Count; i++)
            {
                snapshot[i].CompleteSuccess();
            }
        }

        private void FailAllWaiters(Exception error)
        {
            List<LoadWaiter> snapshot = DrainWaiters();
            for (int i = 0; i < snapshot.Count; i++)
            {
                snapshot[i].CompleteFailure(error);
            }
        }

        private void CancelAllWaiters()
        {
            List<LoadWaiter> snapshot = DrainWaiters();
            for (int i = 0; i < snapshot.Count; i++)
            {
                snapshot[i].CompleteCanceled();
            }
        }

        private List<LoadWaiter> DrainWaiters()
        {
            var snapshot = new List<LoadWaiter>(_loadWaiters);
            _loadWaiters.Clear();
            return snapshot;
        }

        private void EnsureLoadedForSyncCall()
        {
            if (!IsPrefabLoaded || _innerPool == null)
            {
                throw new InvalidOperationException(
                    $"[{PoolName}] Prefab is not loaded yet. Call PrewarmAsync()/EnsurePrefabLoadedAsync() or use RentAsync() first.");
            }
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(PoolName);
            }
        }

        private sealed class LoadWaiter
        {
            private Action _onLoaded;
            private Action<Exception> _onFailed;
            private Action _onCanceled;
            private CancellationTokenRegistration _ctr;
            private bool _settled;

            public LoadWaiter(Action onLoaded, Action<Exception> onFailed, Action onCanceled)
            {
                _onLoaded = onLoaded;
                _onFailed = onFailed;
                _onCanceled = onCanceled;
            }

            public void AttachCancellation(CancellationToken token, Action removeFromList)
            {
                _ctr = token.Register(() =>
                {
                    removeFromList?.Invoke();
                    CompleteCanceled();
                });
            }

            public void CompleteSuccess()
            {
                if (_settled)
                {
                    return;
                }

                _settled = true;
                _ctr.Dispose();
                Action cb = _onLoaded;
                Clear();
                cb?.Invoke();
            }

            public void CompleteFailure(Exception error)
            {
                if (_settled)
                {
                    return;
                }

                _settled = true;
                _ctr.Dispose();
                Action<Exception> cb = _onFailed;
                Clear();
                cb?.Invoke(error);
            }

            public void CompleteCanceled()
            {
                if (_settled)
                {
                    return;
                }

                _settled = true;
                _ctr.Dispose();
                Action cb = _onCanceled;
                Clear();
                cb?.Invoke();
            }

            private void Clear()
            {
                _onLoaded = null;
                _onFailed = null;
                _onCanceled = null;
            }
        }
    }

    /// <summary>
    /// Convenience factory for creating Unity Component-based <see cref="AddressablesPrefabPool{T}"/>
    /// without passing the default adapter explicitly.
    /// </summary>
    public static class AddressablesPrefabPoolFactory
    {
        public static AddressablesPrefabPool<T> Create<T>(
            AddressablesAssetLoader assetLoader,
            object addressablesKey,
            Transform containerParent = null,
            PoolOptions? options = null,
            FrameworkLogger logger = null) where T : Component
        {
            return new AddressablesPrefabPool<T>(
                assetLoader,
                addressablesKey,
                UnityComponentPrefabAdapter<T>.Instance,
                containerParent,
                options,
                logger);
        }
    }
}
