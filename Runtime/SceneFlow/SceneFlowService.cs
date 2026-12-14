using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.SceneFlow
{
    /// <summary>
    /// Coordinates scene loading/unloading for both Unity <see cref="SceneManager"/> and
    /// Addressables scenes, ensuring scene-tagged pools are disposed BEFORE unloading and
    /// late-completing canceled loads never leak handles or additive scenes.
    /// </summary>
    public sealed class SceneFlowService : IDisposable
    {
        private const string LogModule = "SceneFlow";

        private readonly ISceneBackend _backend;
        private readonly PoolRegistry _pools;
        private readonly FrameworkLogger _logger;
        private readonly List<SceneLease> _activeLeases = new List<SceneLease>();
        private readonly List<ProgressTracker> _activeProgress = new List<ProgressTracker>();

        private int _nextLeaseId;
        private bool _isSingleTransitionActive;
        private bool _isDisposed;

        public event Action<Scene> BeforeSceneUnload;
        public event Action<SceneLease> SceneLoaded;
        public event Action<Scene> SceneUnloaded;

        public bool IsTransitioning => _isSingleTransitionActive;
        public int ActiveLeaseCount => _activeLeases.Count;
        public bool IsDisposed => _isDisposed;
        public IReadOnlyList<SceneLease> ActiveLeases => _activeLeases;

        public SceneFlowService(
            PoolRegistry pools = null,
            ISceneBackend backend = null,
            FrameworkLogger logger = null)
        {
            _pools = pools;
            _backend = backend ?? UnitySceneBackend.Instance;
            _logger = logger ?? new FrameworkLogger();
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed || _activeProgress.Count == 0)
            {
                return;
            }

            for (int i = _activeProgress.Count - 1; i >= 0; i--)
            {
                ProgressTracker tracker = _activeProgress[i];
                float value = tracker.Handle.Progress;
                tracker.Progress?.Report(value);
                tracker.Transition?.ReportProgress(value);
                if (tracker.Handle.IsDone)
                {
                    _activeProgress.RemoveAt(i);
                }
            }
        }

        public async Task<SceneLease> LoadSceneAsync(
            SceneLoadRequest request,
            IProgress<float> progress = null,
            ISceneTransition transition = null,
            CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(SceneFlowService));
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (transition != null)
            {
                await transition.BeginTransitionAsync(cancellationToken);
            }

            try
            {
                PendingSceneOperation<SceneLease> pending = BeginLoadScene(request, progress, transition, cancellationToken);
                var tcs = new TaskCompletionSource<SceneLease>();
                pending.Subscribe(
                    lease => tcs.TrySetResult(lease),
                    err => tcs.TrySetException(err),
                    () => tcs.TrySetCanceled(cancellationToken));

                SceneLease result = await tcs.Task;
                progress?.Report(1f);
                transition?.ReportProgress(1f);
                return result;
            }
            finally
            {
                if (transition != null)
                {
                    await transition.EndTransitionAsync(CancellationToken.None);
                }
            }
        }

        /// <summary>
        /// Starts loading a scene using callback completion without allocating a <see cref="Task"/>.
        /// Used directly by both <see cref="LoadSceneAsync"/> and <c>ZeffStudio.Framework.UniTask</c>.
        /// </summary>
        public PendingSceneOperation<SceneLease> BeginLoadScene(
            SceneLoadRequest request,
            IProgress<float> progress = null,
            ISceneTransition transition = null,
            CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                return PendingSceneOperation<SceneLease>.CreateFailed(new ObjectDisposedException(nameof(SceneFlowService)));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PendingSceneOperation<SceneLease>.CreateCanceled();
            }

            if (request.Key == null || (request.Key is string s && string.IsNullOrWhiteSpace(s)))
            {
                return PendingSceneOperation<SceneLease>.CreateFailed(
                    new ArgumentException("SceneLoadRequest key cannot be null or empty.", nameof(request)));
            }

            if (request.LoadMode == LoadSceneMode.Single && _isSingleTransitionActive)
            {
                return PendingSceneOperation<SceneLease>.CreateFailed(
                    new InvalidOperationException($"Cannot start Single scene load '{request.KeyDescription}' while another Single transition is active."));
            }

            bool isSingle = request.LoadMode == LoadSceneMode.Single;
            if (isSingle)
            {
                _isSingleTransitionActive = true;
                PrepareCleanupBeforeSingleLoad();
            }

            ISceneLoadHandle handle;
            try
            {
                handle = _backend.LoadSceneAsync(request);
            }
            catch (Exception ex)
            {
                if (isSingle)
                {
                    _isSingleTransitionActive = false;
                }

                _logger.Error(LogModule, $"Failed to start load for scene '{request.KeyDescription}': {ex.Message}");
                return PendingSceneOperation<SceneLease>.CreateFailed(ex);
            }

            var pending = new PendingSceneOperation<SceneLease>();
            ProgressTracker tracker = null;
            if (progress != null || transition != null)
            {
                tracker = new ProgressTracker(handle, progress, transition);
                _activeProgress.Add(tracker);
            }

            pending.AttachCancellation(cancellationToken, () =>
            {
                if (tracker != null)
                {
                    _activeProgress.Remove(tracker);
                }

                if (isSingle)
                {
                    _isSingleTransitionActive = false;
                }
            });

            handle.OnCompleted(completed =>
            {
                if (tracker != null)
                {
                    _activeProgress.Remove(tracker);
                }

                if (isSingle)
                {
                    _isSingleTransitionActive = false;
                }

                if (pending.IsSettled || _isDisposed)
                {
                    if (completed.Succeeded)
                    {
                        _logger.Verbose(LogModule, $"Unloading late-completed canceled scene '{request.KeyDescription}'.");
                        if (request.LoadMode == LoadSceneMode.Additive)
                        {
                            _backend.UnloadSceneAsync(completed, completed.LoadedScene, request.Backend);
                        }
                        else
                        {
                            completed.Release();
                        }
                    }
                    else
                    {
                        completed.Release();
                    }

                    return;
                }

                if (!completed.Succeeded)
                {
                    Exception err = completed.Exception ?? new InvalidOperationException($"Scene load failed for '{request.KeyDescription}'.");
                    completed.Release();
                    _logger.Error(LogModule, err.Message);
                    pending.TryCompleteFailure(err);
                    return;
                }

                Scene loadedScene = completed.LoadedScene;
                if (request.SetActiveOnLoad && loadedScene.IsValid())
                {
                    _backend.SetActiveScene(loadedScene);
                }

                int leaseId = ++_nextLeaseId;
                var lease = new SceneLease(
                    leaseId,
                    request.KeyDescription,
                    loadedScene,
                    request.Backend,
                    request.LoadMode,
                    completed,
                    BeginUnloadLease);

                _activeLeases.Add(lease);

                if (!pending.TryCompleteSuccess(lease))
                {
                    _activeLeases.Remove(lease);
                    lease.MarkReleased();
                    if (request.LoadMode == LoadSceneMode.Additive)
                    {
                        _backend.UnloadSceneAsync(completed, loadedScene, request.Backend);
                    }
                    else
                    {
                        completed.Release();
                    }

                    return;
                }

                _logger.Verbose(LogModule, $"Loaded scene '{request.KeyDescription}' ({request.Backend}, {request.LoadMode}).");
                SceneLoaded?.Invoke(lease);
            });

            return pending;
        }

        public Task<bool> UnloadSceneAsync(SceneLease lease, CancellationToken cancellationToken = default)
        {
            if (lease == null)
            {
                return Task.FromResult(false);
            }

            return lease.UnloadAsync(cancellationToken);
        }

        public PendingSceneOperation<bool> BeginUnloadLease(SceneLease lease, CancellationToken cancellationToken = default)
        {
            if (lease == null || lease.IsReleased)
            {
                return PendingSceneOperation<bool>.CreateSucceeded(false);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PendingSceneOperation<bool>.CreateCanceled();
            }

            Scene targetScene = lease.Scene;
            ISceneLoadHandle loadHandle = lease.LoadHandle;
            SceneLoadBackend backendType = lease.Backend;

            // Cleanup scene-owned resources strictly BEFORE unloading the scene.
            NotifyAndCleanupScene(targetScene);

            _activeLeases.Remove(lease);
            lease.MarkReleased();

            ISceneUnloadHandle unloadHandle;
            try
            {
                unloadHandle = _backend.UnloadSceneAsync(loadHandle, targetScene, backendType);
            }
            catch (Exception ex)
            {
                _logger.Error(LogModule, $"Failed to start unload for scene '{lease.KeyDescription}': {ex.Message}");
                return PendingSceneOperation<bool>.CreateFailed(ex);
            }

            var pending = new PendingSceneOperation<bool>();
            unloadHandle.OnCompleted(completed =>
            {
                if (!completed.Succeeded)
                {
                    Exception err = completed.Exception ?? new InvalidOperationException($"Failed to unload scene '{lease.KeyDescription}'.");
                    _logger.Error(LogModule, err.Message);
                    pending.TryCompleteFailure(err);
                    return;
                }

                SceneUnloaded?.Invoke(targetScene);
                pending.TryCompleteSuccess(true);
            });

            return pending;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _activeProgress.Clear();
            _isSingleTransitionActive = false;

            for (int i = _activeLeases.Count - 1; i >= 0; i--)
            {
                SceneLease lease = _activeLeases[i];
                ISceneLoadHandle handle = lease.LoadHandle;
                lease.MarkReleased();
                handle?.Release();
            }

            _activeLeases.Clear();
        }

        private void PrepareCleanupBeforeSingleLoad()
        {
            var scenesToClean = new HashSet<Scene>();
            Scene currentActive = _backend.GetActiveScene();
            if (currentActive.IsValid())
            {
                scenesToClean.Add(currentActive);
            }

            for (int i = _activeLeases.Count - 1; i >= 0; i--)
            {
                SceneLease lease = _activeLeases[i];
                if (lease.Scene.IsValid())
                {
                    scenesToClean.Add(lease.Scene);
                }

                ISceneLoadHandle handle = lease.LoadHandle;
                lease.MarkReleased();
                if (lease.Backend == SceneLoadBackend.Addressables)
                {
                    // Single load replaces all previous scenes; clear handle reference cleanly.
                    handle?.Release();
                }
            }

            _activeLeases.Clear();

            foreach (Scene scene in scenesToClean)
            {
                NotifyAndCleanupScene(scene);
            }
        }

        private void NotifyAndCleanupScene(Scene scene)
        {
            if (!scene.IsValid())
            {
                return;
            }

            BeforeSceneUnload?.Invoke(scene);
            _pools?.DisposePoolsForScene(scene);
        }

        private sealed class ProgressTracker
        {
            public readonly ISceneLoadHandle Handle;
            public readonly IProgress<float> Progress;
            public readonly ISceneTransition Transition;

            public ProgressTracker(ISceneLoadHandle handle, IProgress<float> progress, ISceneTransition transition)
            {
                Handle = handle;
                Progress = progress;
                Transition = transition;
            }
        }
    }
}
