using System;
using System.Threading;
using UnityEngine.SceneManagement;

namespace ZeffStudio.Framework.Common
{
    /// <summary>
    /// Produces a <see cref="CancellationToken"/> that automatically cancels when a specific
    /// Unity <see cref="Scene"/> unloads or when an optional parent token cancels.
    /// Must be disposed by the owner when no longer needed so the SceneManager event unsubscribes.
    /// </summary>
    public sealed class SceneCancellationScope : IDisposable
    {
        private readonly Scene _scene;
        private readonly bool _watchScene;
        private readonly CancellationTokenSource _cts;
        private bool _isDisposed;

        public CancellationToken Token => _cts.Token;
        public bool IsCanceled => _cts.IsCancellationRequested;
        public Scene Scene => _scene;

        private SceneCancellationScope(Scene scene, bool watchScene, CancellationToken parentToken)
        {
            _scene = scene;
            _watchScene = watchScene;
            _cts = parentToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(parentToken)
                : new CancellationTokenSource();

            if (_watchScene)
            {
                SceneManager.sceneUnloaded += OnSceneUnloaded;
            }
        }

        /// <summary>
        /// Creates a cancellation scope bound to <paramref name="scene"/> unloading,
        /// optionally linked with another token (such as <c>MonoBehaviour.destroyCancellationToken</c>).
        /// </summary>
        public static SceneCancellationScope CreateForScene(Scene scene, CancellationToken parentToken = default)
        {
            // If the scene handle is invalid (e.g. unit test without loaded scene), still return a functional CTS.
            bool valid = scene.IsValid();
            return new SceneCancellationScope(scene, valid, parentToken);
        }

        /// <summary>
        /// Manually cancels the scope (for example when tearing down a feature before scene unload).
        /// </summary>
        public void Cancel()
        {
            if (_isDisposed || _cts.IsCancellationRequested)
            {
                return;
            }

            _cts.Cancel();
        }

        private void OnSceneUnloaded(Scene unloadedScene)
        {
            if (unloadedScene == _scene)
            {
                Cancel();
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            if (_watchScene)
            {
                SceneManager.sceneUnloaded -= OnSceneUnloaded;
            }

            if (!_cts.IsCancellationRequested)
            {
                _cts.Cancel();
            }

            _cts.Dispose();
        }
    }
}
