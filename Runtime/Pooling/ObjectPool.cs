using System;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Pooling
{
    /// <summary>
    /// Concrete generic object pool with explicit active/idle tracking, double-return protection,
    /// and deterministic disposal of both active (rented) and idle instances.
    /// </summary>
    public sealed class ObjectPool<T> : IManagedPool where T : class
    {
        private const string LogModule = "Pooling";

        private readonly Func<T> _createFunc;
        private readonly Action<T> _onRent;
        private readonly Action<T> _onReturn;
        private readonly Action<T> _onDestroy;
        private readonly Func<T, bool> _isAlive;
        private readonly FrameworkLogger _logger;

        private readonly Stack<T> _idleStack = new Stack<T>();
        private readonly HashSet<T> _idleLookup = new HashSet<T>();
        private readonly HashSet<T> _activeLookup = new HashSet<T>();

        private readonly int _maxSize;
        private readonly PoolDuplicateReturnPolicy _duplicateReturnPolicy;
        private readonly PoolCloseActivePolicy _closeActivePolicy;

        private int _totalCreatedCount;
        private bool _isDisposed;

        public string PoolName { get; }
        public int ActiveCount => _activeLookup.Count;
        public int IdleCount => _idleStack.Count;
        public int TotalCreatedCount => _totalCreatedCount;
        public int MaxSize => _maxSize;
        public bool IsDisposed => _isDisposed;

        public ObjectPool(
            Func<T> createFunc,
            Action<T> onRent = null,
            Action<T> onReturn = null,
            Action<T> onDestroy = null,
            Func<T, bool> isAlive = null,
            PoolOptions? options = null,
            FrameworkLogger logger = null)
        {
            _createFunc = createFunc ?? throw new ArgumentNullException(nameof(createFunc));
            _onRent = onRent;
            _onReturn = onReturn;
            _onDestroy = onDestroy;
            _isAlive = isAlive;
            _logger = logger ?? new FrameworkLogger();

            PoolOptions resolved = options ?? PoolOptions.Default;
            PoolName = string.IsNullOrEmpty(resolved.PoolName) ? $"Pool<{typeof(T).Name}>" : resolved.PoolName;
            _maxSize = resolved.MaxSize < 0 ? 0 : resolved.MaxSize;
            _duplicateReturnPolicy = resolved.DuplicateReturnPolicy;
            _closeActivePolicy = resolved.CloseActivePolicy;
        }

        /// <summary>
        /// Pre-creates idle instances up to <paramref name="count"/> (clamped by MaxSize if set).
        /// </summary>
        public void Prewarm(int count)
        {
            ThrowIfDisposed();
            if (count <= 0)
            {
                return;
            }

            int targetIdle = _maxSize > 0 ? Math.Min(count, _maxSize) : count;
            while (_idleStack.Count < targetIdle)
            {
                T item = CreateNewInstance();
                _idleStack.Push(item);
                _idleLookup.Add(item);
            }
        }

        /// <summary>
        /// Rents an instance from the pool (reusing an idle one if available, otherwise creating a new one).
        /// Calls <see cref="IPoolable.OnRentFromPool"/> (if implemented) and the configured onRent callback.
        /// </summary>
        public T Rent()
        {
            ThrowIfDisposed();

            T item = null;
            while (_idleStack.Count > 0)
            {
                T candidate = _idleStack.Pop();
                _idleLookup.Remove(candidate);

                if (candidate == null || (_isAlive != null && !_isAlive(candidate)))
                {
                    // Skip objects destroyed externally (e.g. Unity scene unload).
                    continue;
                }

                item = candidate;
                break;
            }

            if (item == null)
            {
                item = CreateNewInstance();
            }

            _activeLookup.Add(item);
            _onRent?.Invoke(item);
            if (item is IPoolable poolable)
            {
                poolable.OnRentFromPool();
            }

            return item;
        }

        /// <summary>
        /// Returns a rented instance to the pool.
        /// Double-return and foreign-object return are detected via active/idle lookup sets
        /// and handled according to <see cref="PoolDuplicateReturnPolicy"/> (never corrupting the pool).
        /// </summary>
        public void Return(T item)
        {
            TryReturn(item);
        }

        /// <summary>
        /// Attempts to return <paramref name="item"/> to the pool. Returns true when accepted;
        /// returns false (or throws in strict policy mode) on null, double-return, foreign object, or disposed pool.
        /// </summary>
        public bool TryReturn(T item)
        {
            if (item == null)
            {
                _logger.Warning(LogModule, $"[{PoolName}] Ignored Return(null).");
                return false;
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"[{PoolName}] Ignored Return after pool was already disposed.");
                return false;
            }

            if (_idleLookup.Contains(item))
            {
                HandleInvalidReturn(
                    $"[{PoolName}] Duplicate Return detected for '{item}'. Object is already idle in the pool.");
                return false;
            }

            if (!_activeLookup.Remove(item))
            {
                HandleInvalidReturn(
                    $"[{PoolName}] Foreign object '{item}' returned to pool that did not rent it.");
                return false;
            }

            bool alive = _isAlive == null || _isAlive(item);
            if (!alive)
            {
                _logger.Verbose(LogModule, $"[{PoolName}] Returned object '{item}' was already destroyed externally.");
                return true;
            }

            if (item is IPoolable poolable)
            {
                poolable.OnReturnToPool();
            }

            _onReturn?.Invoke(item);

            if (_maxSize > 0 && _idleStack.Count >= _maxSize)
            {
                _onDestroy?.Invoke(item);
                return true;
            }

            _idleStack.Push(item);
            _idleLookup.Add(item);
            return true;
        }

        /// <summary>
        /// Destroys all currently idle instances without touching active rented instances.
        /// </summary>
        public void ClearIdle()
        {
            while (_idleStack.Count > 0)
            {
                T idle = _idleStack.Pop();
                _idleLookup.Remove(idle);
                if (idle != null && (_isAlive == null || _isAlive(idle)))
                {
                    _onDestroy?.Invoke(idle);
                }
            }

            _idleLookup.Clear();
        }

        /// <summary>
        /// Closes the pool: handles all currently active (rented) instances first according to
        /// <see cref="PoolCloseActivePolicy"/>, then destroys all idle instances.
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;

            if (_activeLookup.Count > 0)
            {
                var activeSnapshot = new List<T>(_activeLookup);
                _activeLookup.Clear();

                for (int i = 0; i < activeSnapshot.Count; i++)
                {
                    T active = activeSnapshot[i];
                    if (active == null || (_isAlive != null && !_isAlive(active)))
                    {
                        continue;
                    }

                    if (_closeActivePolicy == PoolCloseActivePolicy.ForceReturnAndDestroy)
                    {
                        if (active is IPoolable poolable)
                        {
                            poolable.OnReturnToPool();
                        }

                        _onReturn?.Invoke(active);
                    }

                    _onDestroy?.Invoke(active);
                }
            }

            ClearIdle();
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
                holdsAddressablesResource: false,
                isDisposed: _isDisposed);
        }

        private T CreateNewInstance()
        {
            T item = _createFunc();
            if (item == null)
            {
                throw new InvalidOperationException($"[{PoolName}] Pool factory returned null for type {typeof(T).Name}.");
            }

            _totalCreatedCount++;
            return item;
        }

        private void HandleInvalidReturn(string message)
        {
            if (_duplicateReturnPolicy == PoolDuplicateReturnPolicy.ThrowException)
            {
                throw new InvalidOperationException(message);
            }

            _logger.Warning(LogModule, message);
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(PoolName);
            }
        }
    }
}
