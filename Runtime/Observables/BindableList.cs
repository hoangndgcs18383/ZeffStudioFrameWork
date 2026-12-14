using System;
using System.Collections;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Observables
{
    public enum BindableListChangeKind
    {
        Added = 0,
        Removed = 1,
        Replaced = 2,
        Cleared = 3
    }

    public readonly struct BindableListChange<T>
    {
        public readonly BindableListChangeKind Kind;
        public readonly int Index;
        public readonly T OldItem;
        public readonly T NewItem;
        public readonly int Count;

        public BindableListChange(
            BindableListChangeKind kind,
            int index,
            T oldItem,
            T newItem,
            int count)
        {
            Kind = kind;
            Index = index;
            OldItem = oldItem;
            NewItem = newItem;
            Count = count;
        }
    }

    public interface IReadOnlyBindableList<T> : IReadOnlyList<T>
    {
        IDisposable Bind(Action<BindableListChange<T>> onChanged);
    }

    /// <summary>
    /// Observable collection emitting granular <see cref="BindableListChange{T}"/> notifications
    /// for UI list synchronization (inventories, quests, notifications) with re-entrancy protection.
    /// </summary>
    public sealed class BindableList<T> : IReadOnlyBindableList<T>, IDisposable
    {
        private const string LogModule = "Observables";

        private readonly List<T> _items;
        private readonly IEqualityComparer<T> _comparer;
        private readonly FrameworkLogger _logger;
        private readonly List<ListenerEntry> _listeners = new List<ListenerEntry>();
        private readonly List<ListenerEntry> _pendingAdds = new List<ListenerEntry>();

        private int _dispatchDepth;
        private int _activeCount;
        private bool _needsCompaction;
        private bool _isDisposed;

        public int Count => _items.Count;
        public int ListenerCount => _activeCount;
        public bool IsDisposed => _isDisposed;

        public T this[int index]
        {
            get => _items[index];
            set
            {
                if (_isDisposed)
                {
                    return;
                }

                T previous = _items[index];
                if (_comparer.Equals(previous, value))
                {
                    return;
                }

                _items[index] = value;
                Dispatch(new BindableListChange<T>(BindableListChangeKind.Replaced, index, previous, value, _items.Count));
            }
        }

        public BindableList(
            IEnumerable<T> initialItems = null,
            IEqualityComparer<T> comparer = null,
            FrameworkLogger logger = null)
        {
            _items = initialItems != null ? new List<T>(initialItems) : new List<T>();
            _comparer = comparer ?? EqualityComparer<T>.Default;
            _logger = logger ?? new FrameworkLogger();
        }

        public IDisposable Bind(Action<BindableListChange<T>> onChanged)
        {
            if (onChanged == null)
            {
                throw new ArgumentNullException(nameof(onChanged));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"Ignored BindableList<{typeof(T).Name}>.Bind because list is disposed.");
                return BindableSubscription.Empty;
            }

            var entry = new ListenerEntry(onChanged);
            _activeCount++;
            if (_dispatchDepth > 0)
            {
                _pendingAdds.Add(entry);
            }
            else
            {
                _listeners.Add(entry);
            }

            return new BindableSubscription(() => Deactivate(entry));
        }

        public void Add(T item)
        {
            if (_isDisposed)
            {
                return;
            }

            int index = _items.Count;
            _items.Add(item);
            Dispatch(new BindableListChange<T>(BindableListChangeKind.Added, index, default, item, _items.Count));
        }

        public void Insert(int index, T item)
        {
            if (_isDisposed)
            {
                return;
            }

            _items.Insert(index, item);
            Dispatch(new BindableListChange<T>(BindableListChangeKind.Added, index, default, item, _items.Count));
        }

        public bool Remove(T item)
        {
            if (_isDisposed)
            {
                return false;
            }

            int index = IndexOf(item);
            if (index < 0)
            {
                return false;
            }

            RemoveAt(index);
            return true;
        }

        public void RemoveAt(int index)
        {
            if (_isDisposed)
            {
                return;
            }

            T removed = _items[index];
            _items.RemoveAt(index);
            Dispatch(new BindableListChange<T>(BindableListChangeKind.Removed, index, removed, default, _items.Count));
        }

        public int IndexOf(T item)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_comparer.Equals(_items[i], item))
                {
                    return i;
                }
            }

            return -1;
        }

        public void Clear()
        {
            if (_isDisposed || _items.Count == 0)
            {
                return;
            }

            _items.Clear();
            Dispatch(new BindableListChange<T>(BindableListChangeKind.Cleared, -1, default, default, 0));
        }

        public void ClearListeners()
        {
            for (int i = 0; i < _listeners.Count; i++)
            {
                _listeners[i].IsActive = false;
            }

            for (int i = 0; i < _pendingAdds.Count; i++)
            {
                _pendingAdds[i].IsActive = false;
            }

            _activeCount = 0;
            if (_dispatchDepth == 0)
            {
                _listeners.Clear();
                _pendingAdds.Clear();
                _needsCompaction = false;
            }
            else
            {
                _needsCompaction = true;
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            ClearListeners();
            _items.Clear();
        }

        public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private void Dispatch(in BindableListChange<T> change)
        {
            if (_listeners.Count == 0)
            {
                return;
            }

            _dispatchDepth++;
            try
            {
                int snapshotCount = _listeners.Count;
                for (int i = 0; i < snapshotCount; i++)
                {
                    ListenerEntry entry = _listeners[i];
                    if (!entry.IsActive)
                    {
                        continue;
                    }

                    try
                    {
                        entry.Callback(change);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(
                            LogModule,
                            $"Unhandled exception in BindableList<{typeof(T).Name}> listener: {ex.Message}");
                    }
                }
            }
            finally
            {
                _dispatchDepth--;
                if (_dispatchDepth == 0)
                {
                    FlushPendingMutations();
                }
            }
        }

        private void Deactivate(ListenerEntry entry)
        {
            if (!entry.IsActive)
            {
                return;
            }

            entry.IsActive = false;
            _activeCount = _activeCount > 0 ? _activeCount - 1 : 0;

            if (_dispatchDepth > 0)
            {
                _needsCompaction = true;
                return;
            }

            _listeners.Remove(entry);
            _pendingAdds.Remove(entry);
        }

        private void FlushPendingMutations()
        {
            if (_needsCompaction)
            {
                for (int i = _listeners.Count - 1; i >= 0; i--)
                {
                    if (!_listeners[i].IsActive)
                    {
                        _listeners.RemoveAt(i);
                    }
                }

                _needsCompaction = false;
            }

            for (int i = 0; i < _pendingAdds.Count; i++)
            {
                ListenerEntry entry = _pendingAdds[i];
                if (entry.IsActive)
                {
                    _listeners.Add(entry);
                }
            }

            _pendingAdds.Clear();
        }

        private sealed class ListenerEntry
        {
            public readonly Action<BindableListChange<T>> Callback;
            public bool IsActive = true;

            public ListenerEntry(Action<BindableListChange<T>> callback)
            {
                Callback = callback;
            }
        }
    }
}
