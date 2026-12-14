using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Pooling
{
    /// <summary>
    /// Non-static registry owned by <c>FrameworkServices</c> that tracks managed pools,
    /// supports scene-scoped cleanup on scene unload, and exposes snapshots for Editor debugging.
    /// </summary>
    public sealed class PoolRegistry : IDisposable
    {
        private readonly AddressablesAssetLoader _assetLoader;
        private readonly FrameworkLogger _logger;
        private readonly Transform _defaultContainerRoot;
        private readonly List<PoolEntry> _entries = new List<PoolEntry>();
        private bool _isDisposed;

        public int PoolCount => _entries.Count;
        public bool IsDisposed => _isDisposed;

        public PoolRegistry(
            AddressablesAssetLoader assetLoader,
            Transform defaultContainerRoot = null,
            FrameworkLogger logger = null)
        {
            _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
            _defaultContainerRoot = defaultContainerRoot;
            _logger = logger ?? new FrameworkLogger();
        }

        public ComponentPool<T> CreateComponentPool<T>(
            T prefab,
            PoolOptions? options = null,
            Scene ownerScene = default,
            Transform containerParent = null) where T : Component
        {
            ThrowIfDisposed();
            var pool = new ComponentPool<T>(
                prefab,
                containerParent != null ? containerParent : _defaultContainerRoot,
                options,
                _logger);
            Register(pool, ownerScene);
            return pool;
        }

        public AddressablesPrefabPool<T> CreateAddressablesPrefabPool<T>(
            object addressablesKey,
            PoolOptions? options = null,
            Scene ownerScene = default,
            Transform containerParent = null) where T : Component
        {
            ThrowIfDisposed();
            AddressablesPrefabPool<T> pool = AddressablesPrefabPoolFactory.Create<T>(
                _assetLoader,
                addressablesKey,
                containerParent != null ? containerParent : _defaultContainerRoot,
                options,
                _logger);
            Register(pool, ownerScene);
            return pool;
        }

        public void Register(IManagedPool pool, Scene ownerScene = default)
        {
            ThrowIfDisposed();
            if (pool == null)
            {
                return;
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].Pool, pool))
                {
                    return;
                }
            }

            _entries.Add(new PoolEntry(pool, ownerScene));
        }

        public bool Unregister(IManagedPool pool)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].Pool, pool))
                {
                    _entries.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Disposes and removes all pools explicitly bound to <paramref name="scene"/>.
        /// Call from <c>SceneManager.sceneUnloaded</c> via <c>FrameworkBootstrap</c>.
        /// </summary>
        public void DisposePoolsForScene(Scene scene)
        {
            if (_isDisposed || !scene.IsValid())
            {
                return;
            }

            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                PoolEntry entry = _entries[i];
                if (entry.OwnerScene.IsValid() && entry.OwnerScene == scene)
                {
                    _entries.RemoveAt(i);
                    entry.Pool.Dispose();
                }
            }
        }

        public void CopyDebugSnapshots(List<PoolDebugSnapshot> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            for (int i = 0; i < _entries.Count; i++)
            {
                IManagedPool pool = _entries[i].Pool;
                if (pool != null)
                {
                    destination.Add(pool.GetDebugSnapshot());
                }
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                _entries[i].Pool?.Dispose();
            }

            _entries.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(PoolRegistry));
            }
        }

        private readonly struct PoolEntry
        {
            public readonly IManagedPool Pool;
            public readonly Scene OwnerScene;

            public PoolEntry(IManagedPool pool, Scene ownerScene)
            {
                Pool = pool;
                OwnerScene = ownerScene;
            }
        }
    }
}
