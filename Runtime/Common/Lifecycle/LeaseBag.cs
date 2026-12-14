using System;
using System.Collections.Generic;

namespace ZeffStudio.Framework.Common
{
    /// <summary>
    /// Collects <see cref="IDisposable"/> handles/leases owned by a caller (for example a screen,
    /// controller, or scene object) and disposes them in reverse registration order (LIFO).
    /// </summary>
    public sealed class LeaseBag : IDisposable
    {
        private readonly List<IDisposable> _items = new List<IDisposable>();
        private bool _isDisposed;

        public int Count => _items.Count;
        public bool IsDisposed => _isDisposed;

        /// <summary>
        /// Registers a disposable resource into the bag and returns it for fluent assignment.
        /// If the bag is already disposed, the resource is disposed immediately to prevent leaks.
        /// </summary>
        public T Add<T>(T disposable) where T : IDisposable
        {
            if (disposable == null)
            {
                return default;
            }

            if (_isDisposed)
            {
                disposable.Dispose();
                return disposable;
            }

            _items.Add(disposable);
            return disposable;
        }

        /// <summary>
        /// Disposes all currently tracked items in reverse order and clears the bag,
        /// allowing the bag to be reused for a new lifetime if needed.
        /// </summary>
        public void ReleaseAll()
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                IDisposable item = _items[i];
                if (item == null)
                {
                    continue;
                }

                try
                {
                    item.Dispose();
                }
                catch (Exception)
                {
                    // Continue releasing remaining resources so one failing dispose cannot leak others.
                }
            }

            _items.Clear();
        }

        /// <summary>
        /// Permanently disposes the bag and all tracked resources.
        /// Any item added afterward is disposed immediately.
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            ReleaseAll();
        }
    }
}
