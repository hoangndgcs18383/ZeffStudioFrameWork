using System;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Messaging
{
    /// <summary>
    /// Idempotent handle representing a single listener registration in <see cref="EventBus"/>.
    /// Safe to pass directly into <see cref="LeaseBag"/> so subscriptions automatically clean up in OnDestroy.
    /// </summary>
    public sealed class EventSubscription : IDisposable
    {
        public static readonly EventSubscription Empty = new EventSubscription(null);

        private Action _unsubscribeAction;
        private bool _isDisposed;

        public bool IsDisposed => _isDisposed;

        internal EventSubscription(Action unsubscribeAction)
        {
            _unsubscribeAction = unsubscribeAction;
            _isDisposed = unsubscribeAction == null;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            Action action = _unsubscribeAction;
            _unsubscribeAction = null;
            action?.Invoke();
        }
    }

    /// <summary>
    /// Instance-scoped typed event bus replacing global <c>static event</c> declarations.
    /// Supports value-type (<c>struct</c>) events without boxing on publish, descending priority
    /// ordering, and re-entrant subscribe/unsubscribe mutations during dispatch.
    /// </summary>
    public sealed class EventBus : IDisposable
    {
        private const string LogModule = "Messaging";

        private readonly Dictionary<Type, IEventChannel> _channels = new Dictionary<Type, IEventChannel>();
        private readonly FrameworkLogger _logger;
        private bool _isDisposed;

        public bool IsDisposed => _isDisposed;

        public int TotalSubscriberCount
        {
            get
            {
                int total = 0;
                foreach (IEventChannel channel in _channels.Values)
                {
                    total += channel.ActiveCount;
                }

                return total;
            }
        }

        public EventBus(FrameworkLogger logger = null)
        {
            _logger = logger ?? new FrameworkLogger();
        }

        /// <summary>
        /// Subscribes <paramref name="handler"/> to events of type <typeparamref name="T"/>.
        /// Higher <paramref name="priority"/> values execute first; equal priorities keep registration order.
        /// </summary>
        public EventSubscription Subscribe<T>(Action<T> handler, int priority = 0)
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"Ignored Subscribe<{typeof(T).Name}> because EventBus is already disposed.");
                return EventSubscription.Empty;
            }

            EventChannel<T> channel = GetOrCreateChannel<T>();
            return channel.Add(handler, priority);
        }

        /// <summary>
        /// Unsubscribes all active registrations matching <paramref name="handler"/> for <typeparamref name="T"/>.
        /// Prefer disposing the returned <see cref="EventSubscription"/> when using <see cref="LeaseBag"/>.
        /// </summary>
        public bool Unsubscribe<T>(Action<T> handler)
        {
            if (handler == null || _isDisposed)
            {
                return false;
            }

            if (_channels.TryGetValue(typeof(T), out IEventChannel raw) && raw is EventChannel<T> channel)
            {
                return channel.Remove(handler);
            }

            return false;
        }

        /// <summary>
        /// Publishes <paramref name="message"/> synchronously to all active listeners of <typeparamref name="T"/>.
        /// If one listener throws, the exception is logged and remaining listeners still receive the event.
        /// </summary>
        public void Publish<T>(T message)
        {
            if (_isDisposed)
            {
                return;
            }

            if (_channels.TryGetValue(typeof(T), out IEventChannel raw) && raw is EventChannel<T> channel)
            {
                channel.Publish(message, _logger);
            }
        }

        public bool HasSubscribers<T>()
        {
            return !_isDisposed
                && _channels.TryGetValue(typeof(T), out IEventChannel raw)
                && raw.ActiveCount > 0;
        }

        public int GetSubscriberCount<T>()
        {
            if (_isDisposed || !_channels.TryGetValue(typeof(T), out IEventChannel raw))
            {
                return 0;
            }

            return raw.ActiveCount;
        }

        public void Clear<T>()
        {
            if (_channels.TryGetValue(typeof(T), out IEventChannel raw))
            {
                raw.Clear();
                _channels.Remove(typeof(T));
            }
        }

        public void ClearAll()
        {
            foreach (IEventChannel channel in _channels.Values)
            {
                channel.Clear();
            }

            _channels.Clear();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            ClearAll();
        }

        private EventChannel<T> GetOrCreateChannel<T>()
        {
            Type key = typeof(T);
            if (_channels.TryGetValue(key, out IEventChannel existing))
            {
                return (EventChannel<T>)existing;
            }

            var created = new EventChannel<T>();
            _channels.Add(key, created);
            return created;
        }

        private interface IEventChannel
        {
            int ActiveCount { get; }
            void Clear();
        }

        private sealed class EventChannel<T> : IEventChannel
        {
            private readonly List<Entry> _entries = new List<Entry>();
            private readonly List<Entry> _pendingAdds = new List<Entry>();
            private int _dispatchDepth;
            private int _activeCount;
            private bool _needsCompaction;
            private long _nextSequence;

            public int ActiveCount => _activeCount;

            public EventSubscription Add(Action<T> handler, int priority)
            {
                var entry = new Entry(handler, priority, ++_nextSequence);
                _activeCount++;

                if (_dispatchDepth > 0)
                {
                    _pendingAdds.Add(entry);
                }
                else
                {
                    InsertSorted(_entries, entry);
                }

                return new EventSubscription(() => Deactivate(entry));
            }

            public bool Remove(Action<T> handler)
            {
                bool removed = false;

                for (int i = 0; i < _entries.Count; i++)
                {
                    Entry entry = _entries[i];
                    if (entry.IsActive && entry.Handler == handler)
                    {
                        Deactivate(entry);
                        removed = true;
                    }
                }

                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    Entry entry = _pendingAdds[i];
                    if (entry.IsActive && entry.Handler == handler)
                    {
                        Deactivate(entry);
                        removed = true;
                    }
                }

                return removed;
            }

            public void Publish(T message, FrameworkLogger logger)
            {
                if (_entries.Count == 0)
                {
                    return;
                }

                _dispatchDepth++;
                try
                {
                    // Capture count so listeners added during dispatch take effect on the next Publish.
                    int snapshotCount = _entries.Count;
                    for (int i = 0; i < snapshotCount; i++)
                    {
                        Entry entry = _entries[i];
                        if (!entry.IsActive)
                        {
                            continue;
                        }

                        try
                        {
                            entry.Handler(message);
                        }
                        catch (Exception ex)
                        {
                            logger.Error(
                                LogModule,
                                $"Unhandled exception in subscriber for '{typeof(T).Name}': {ex.Message}");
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

            public void Clear()
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    _entries[i].IsActive = false;
                }

                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    _pendingAdds[i].IsActive = false;
                }

                _activeCount = 0;
                if (_dispatchDepth == 0)
                {
                    _entries.Clear();
                    _pendingAdds.Clear();
                    _needsCompaction = false;
                }
                else
                {
                    _needsCompaction = true;
                }
            }

            private void Deactivate(Entry entry)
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
                }
                else
                {
                    _entries.Remove(entry);
                    _pendingAdds.Remove(entry);
                }
            }

            private void FlushPendingMutations()
            {
                if (_needsCompaction)
                {
                    for (int i = _entries.Count - 1; i >= 0; i--)
                    {
                        if (!_entries[i].IsActive)
                        {
                            _entries.RemoveAt(i);
                        }
                    }

                    _needsCompaction = false;
                }

                if (_pendingAdds.Count > 0)
                {
                    for (int i = 0; i < _pendingAdds.Count; i++)
                    {
                        Entry pending = _pendingAdds[i];
                        if (pending.IsActive)
                        {
                            InsertSorted(_entries, pending);
                        }
                    }

                    _pendingAdds.Clear();
                }
            }

            private static void InsertSorted(List<Entry> list, Entry entry)
            {
                int index = list.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    Entry current = list[i];
                    if (entry.Priority > current.Priority
                        || (entry.Priority == current.Priority && entry.Sequence < current.Sequence))
                    {
                        index = i;
                        break;
                    }
                }

                list.Insert(index, entry);
            }

            private sealed class Entry
            {
                public readonly Action<T> Handler;
                public readonly int Priority;
                public readonly long Sequence;
                public bool IsActive;

                public Entry(Action<T> handler, int priority, long sequence)
                {
                    Handler = handler;
                    Priority = priority;
                    Sequence = sequence;
                    IsActive = true;
                }
            }
        }
    }
}
