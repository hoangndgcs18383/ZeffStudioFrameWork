using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace ZeffStudio.Framework.SceneFlow
{
    /// <summary>
    /// Explicit ownership token for a scene loaded via <see cref="SceneFlowService"/>.
    /// Additive scenes can be unloaded deterministically via <see cref="UnloadAsync"/> or <see cref="Dispose"/>.
    /// </summary>
    public sealed class SceneLease : IDisposable
    {
        private Func<SceneLease, CancellationToken, PendingSceneOperation<bool>> _unloadFunc;
        private ISceneLoadHandle _loadHandle;
        private bool _isReleased;

        public int LeaseId { get; }
        public string KeyDescription { get; }
        public Scene Scene { get; }
        public SceneLoadBackend Backend { get; }
        public LoadSceneMode LoadMode { get; }
        public bool IsReleased => _isReleased;
        public bool IsValid => !_isReleased && Scene.IsValid();

        internal ISceneLoadHandle LoadHandle => _loadHandle;

        internal SceneLease(
            int leaseId,
            string keyDescription,
            Scene scene,
            SceneLoadBackend backend,
            LoadSceneMode loadMode,
            ISceneLoadHandle loadHandle,
            Func<SceneLease, CancellationToken, PendingSceneOperation<bool>> unloadFunc)
        {
            LeaseId = leaseId;
            KeyDescription = keyDescription ?? "<unknown>";
            Scene = scene;
            Backend = backend;
            LoadMode = loadMode;
            _loadHandle = loadHandle;
            _unloadFunc = unloadFunc;
        }

        public PendingSceneOperation<bool> BeginUnload(CancellationToken cancellationToken = default)
        {
            if (_isReleased || _unloadFunc == null)
            {
                return PendingSceneOperation<bool>.CreateSucceeded(false);
            }

            return _unloadFunc(this, cancellationToken);
        }

        public Task<bool> UnloadAsync(CancellationToken cancellationToken = default)
        {
            PendingSceneOperation<bool> pending = BeginUnload(cancellationToken);
            var tcs = new TaskCompletionSource<bool>();
            pending.Subscribe(
                ok => tcs.TrySetResult(ok),
                err => tcs.TrySetException(err),
                () => tcs.TrySetCanceled(cancellationToken));
            return tcs.Task;
        }

        /// <summary>
        /// Initiates unloading if this lease has not already been released (idempotent).
        /// </summary>
        public void Dispose()
        {
            if (_isReleased)
            {
                return;
            }

            BeginUnload(CancellationToken.None);
        }

        internal void MarkReleased()
        {
            _isReleased = true;
            _unloadFunc = null;
            _loadHandle = null;
        }
    }
}
