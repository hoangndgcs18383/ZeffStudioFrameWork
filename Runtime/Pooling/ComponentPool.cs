using System;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Pooling
{
    /// <summary>
    /// Unity <see cref="Component"/> pool backed by a direct prefab reference.
    /// <para>
    /// State reset behavior:
    /// - On Rent: re-parents to requested parent (or detaches to scene root if null), applies
    ///   optional position/rotation, calls <c>SetActive(true)</c>, then calls <see cref="IPoolable.OnRentFromPool"/>.
    /// - On Return: calls <see cref="IPoolable.OnReturnToPool"/> while still active, calls <c>SetActive(false)</c>,
    ///   re-parents under the pool container, and optionally resets local transform to prefab defaults.
    /// </para>
    /// </summary>
    public sealed class ComponentPool<T> : IManagedPool where T : Component
    {
        private readonly T _prefab;
        private readonly Transform _container;
        private readonly bool _ownsContainer;
        private readonly Vector3 _defaultLocalScale;
        private readonly bool _resetLocalTransformOnReturn;
        private readonly ObjectPool<T> _innerPool;

        private Transform _pendingRentParent;
        private bool _pendingApplyPose;
        private Vector3 _pendingPosition;
        private Quaternion _pendingRotation;

        public string PoolName => _innerPool.PoolName;
        public int ActiveCount => _innerPool.ActiveCount;
        public int IdleCount => _innerPool.IdleCount;
        public int TotalCreatedCount => _innerPool.TotalCreatedCount;
        public int MaxSize => _innerPool.MaxSize;
        public bool IsDisposed => _innerPool.IsDisposed;
        public Transform Container => _container;

        public ComponentPool(
            T prefab,
            Transform containerParent = null,
            PoolOptions? options = null,
            FrameworkLogger logger = null)
        {
            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            _prefab = prefab;
            _defaultLocalScale = prefab.transform.localScale;

            PoolOptions resolved = options ?? PoolOptions.Default;
            if (string.IsNullOrEmpty(resolved.PoolName))
            {
                resolved.PoolName = $"[Pool] {prefab.name}";
            }

            _resetLocalTransformOnReturn = resolved.ResetLocalTransformOnReturn;

            var containerGo = new GameObject(resolved.PoolName);
            if (containerParent != null)
            {
                containerGo.transform.SetParent(containerParent, false);
            }

            _container = containerGo.transform;
            _ownsContainer = true;

            _innerPool = new ObjectPool<T>(
                createFunc: CreateInstance,
                onRent: HandleOnRent,
                onReturn: HandleOnReturn,
                onDestroy: DestroyInstance,
                isAlive: static c => c != null,
                options: resolved,
                logger: logger);
        }

        public void Prewarm(int count)
        {
            _innerPool.Prewarm(count);
        }

        /// <summary>
        /// Prewarms idle instances across multiple frames to prevent frame-time spikes on scene entry.
        /// </summary>
        public async System.Threading.Tasks.Task PrewarmSpreadAsync(
            int totalCount,
            int instancesPerFrame = 2,
            Func<System.Threading.CancellationToken, System.Threading.Tasks.Task> yieldNextFrame = null,
            System.Threading.CancellationToken cancellationToken = default)
        {
            if (totalCount <= 0)
            {
                return;
            }

            int batchSize = Math.Max(1, instancesPerFrame);
            int target = MaxSize > 0 ? Math.Min(totalCount, MaxSize) : totalCount;
            while (IdleCount < target && !IsDisposed)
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
                        await System.Threading.Tasks.Task.Yield();
                    }
                }
            }
        }

        public T Rent(Transform parent = null)
        {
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
            _innerPool.Return(instance);
        }

        public bool TryReturn(T instance)
        {
            return _innerPool.TryReturn(instance);
        }

        public void ClearIdle()
        {
            _innerPool.ClearIdle();
        }

        public PoolDebugSnapshot GetDebugSnapshot()
        {
            return _innerPool.GetDebugSnapshot();
        }

        public void Dispose()
        {
            _innerPool.Dispose();

            if (_ownsContainer && _container != null)
            {
                UnityEngine.Object.Destroy(_container.gameObject);
            }
        }

        private T CreateInstance()
        {
            // Keep newly instantiated objects inactive until Rent() activates them.
            bool prefabWasActive = _prefab.gameObject.activeSelf;
            T instance = UnityEngine.Object.Instantiate(_prefab, _container);
            if (prefabWasActive)
            {
                instance.gameObject.SetActive(false);
            }

            return instance;
        }

        private void HandleOnRent(T instance)
        {
            if (instance == null)
            {
                return;
            }

            Transform tr = instance.transform;
            tr.SetParent(_pendingRentParent, false);
            if (_pendingApplyPose)
            {
                tr.SetPositionAndRotation(_pendingPosition, _pendingRotation);
            }

            if (!instance.gameObject.activeSelf)
            {
                instance.gameObject.SetActive(true);
            }
        }

        private void HandleOnReturn(T instance)
        {
            if (instance == null)
            {
                return;
            }

            instance.gameObject.SetActive(false);

            Transform tr = instance.transform;
            if (_container != null)
            {
                tr.SetParent(_container, false);
            }

            if (_resetLocalTransformOnReturn)
            {
                tr.localPosition = Vector3.zero;
                tr.localRotation = Quaternion.identity;
                tr.localScale = _defaultLocalScale;
            }
        }

        private static void DestroyInstance(T instance)
        {
            if (instance != null)
            {
                UnityEngine.Object.Destroy(instance.gameObject);
            }
        }
    }
}
