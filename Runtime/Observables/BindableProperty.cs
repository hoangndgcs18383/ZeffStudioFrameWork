using System;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Observables
{
    /// <summary>
    /// Read-only view over a reactive value container that holds the latest state
    /// and notifies listeners on changes without boxing value types.
    /// </summary>
    public interface IReadOnlyBindable<out T>
    {
        T Value { get; }
        IDisposable Bind(Action<T> onChanged, bool invokeImmediately = true);
        IDisposable BindTransition(Action<T, T> onTransition);
    }

    /// <summary>
    /// Idempotent unsubscription handle returned by <see cref="BindableProperty{T}"/> and
    /// <see cref="BindableList{T}"/>. Safe to store directly in a <see cref="LeaseBag"/>.
    /// </summary>
    public sealed class BindableSubscription : IDisposable
    {
        public static readonly BindableSubscription Empty = new BindableSubscription(null);

        private Action _unsubscribeAction;
        private bool _isDisposed;

        public bool IsDisposed => _isDisposed;

        internal BindableSubscription(Action unsubscribeAction)
        {
            _unsubscribeAction = unsubscribeAction;
            _isDisposed = unsubscribeAction == null;
        }

        public void Unsubscribe() => Dispose();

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
    /// Reactive observable value container that complements <c>EventBus</c>:
    /// retains current state so newly opened UI views receive an immediate snapshot on <see cref="Bind"/>,
    /// deduplicates identical writes using <see cref="IEqualityComparer{T}"/>, isolates listener exceptions,
    /// and supports re-entrant subscribe/unsubscribe mutations during dispatch.
    /// </summary>
    public sealed class BindableProperty<T> : IReadOnlyBindable<T>, IDisposable
    {
        private const string LogModule = "Observables";

        private readonly IEqualityComparer<T> _comparer;
        private readonly FrameworkLogger _logger;
        private readonly List<ValueEntry> _valueListeners = new List<ValueEntry>();
        private readonly List<ValueEntry> _pendingValueAdds = new List<ValueEntry>();
        private readonly List<TransitionEntry> _transitionListeners = new List<TransitionEntry>();
        private readonly List<TransitionEntry> _pendingTransitionAdds = new List<TransitionEntry>();

        private T _value;
        private int _dispatchDepth;
        private int _activeValueCount;
        private int _activeTransitionCount;
        private bool _needsCompaction;
        private bool _isDisposed;

        public T Value
        {
            get => _value;
            set => SetValue(value, forceNotify: false);
        }

        public int ListenerCount => _activeValueCount + _activeTransitionCount;
        public bool IsDisposed => _isDisposed;

        public BindableProperty(
            T initialValue = default,
            IEqualityComparer<T> comparer = null,
            FrameworkLogger logger = null)
        {
            _value = initialValue;
            _comparer = comparer ?? EqualityComparer<T>.Default;
            _logger = logger ?? new FrameworkLogger();
        }

        public IDisposable Bind(Action<T> onChanged, bool invokeImmediately = true)
        {
            if (onChanged == null)
            {
                throw new ArgumentNullException(nameof(onChanged));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"Ignored Bind<{typeof(T).Name}> because BindableProperty is disposed.");
                return BindableSubscription.Empty;
            }

            var entry = new ValueEntry(onChanged);
            _activeValueCount++;
            if (_dispatchDepth > 0)
            {
                _pendingValueAdds.Add(entry);
            }
            else
            {
                _valueListeners.Add(entry);
            }

            var subscription = new BindableSubscription(() => DeactivateValue(entry));

            if (invokeImmediately && entry.IsActive)
            {
                try
                {
                    onChanged(_value);
                }
                catch (Exception ex)
                {
                    _logger.Error(
                        LogModule,
                        $"Unhandled exception in immediate Bind<{typeof(T).Name}> callback: {ex.Message}");
                }
            }

            return subscription;
        }

        public IDisposable BindTransition(Action<T, T> onTransition)
        {
            if (onTransition == null)
            {
                throw new ArgumentNullException(nameof(onTransition));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"Ignored BindTransition<{typeof(T).Name}> because BindableProperty is disposed.");
                return BindableSubscription.Empty;
            }

            var entry = new TransitionEntry(onTransition);
            _activeTransitionCount++;
            if (_dispatchDepth > 0)
            {
                _pendingTransitionAdds.Add(entry);
            }
            else
            {
                _transitionListeners.Add(entry);
            }

            return new BindableSubscription(() => DeactivateTransition(entry));
        }

        public bool SetValue(T newValue, bool forceNotify = false)
        {
            if (_isDisposed)
            {
                return false;
            }

            T previous = _value;
            if (!forceNotify && _comparer.Equals(previous, newValue))
            {
                return false;
            }

            _value = newValue;
            Dispatch(previous, newValue);
            return true;
        }

        public void SetValueWithoutNotify(T newValue)
        {
            if (_isDisposed)
            {
                return;
            }

            _value = newValue;
        }

        public void Notify()
        {
            if (_isDisposed)
            {
                return;
            }

            Dispatch(_value, _value);
        }

        public void ClearListeners()
        {
            for (int i = 0; i < _valueListeners.Count; i++)
            {
                _valueListeners[i].IsActive = false;
            }

            for (int i = 0; i < _pendingValueAdds.Count; i++)
            {
                _pendingValueAdds[i].IsActive = false;
            }

            for (int i = 0; i < _transitionListeners.Count; i++)
            {
                _transitionListeners[i].IsActive = false;
            }

            for (int i = 0; i < _pendingTransitionAdds.Count; i++)
            {
                _pendingTransitionAdds[i].IsActive = false;
            }

            _activeValueCount = 0;
            _activeTransitionCount = 0;

            if (_dispatchDepth == 0)
            {
                _valueListeners.Clear();
                _pendingValueAdds.Clear();
                _transitionListeners.Clear();
                _pendingTransitionAdds.Clear();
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
        }

        private void Dispatch(T previous, T current)
        {
            if (_valueListeners.Count == 0 && _transitionListeners.Count == 0)
            {
                return;
            }

            _dispatchDepth++;
            try
            {
                int valueCount = _valueListeners.Count;
                for (int i = 0; i < valueCount; i++)
                {
                    ValueEntry entry = _valueListeners[i];
                    if (!entry.IsActive)
                    {
                        continue;
                    }

                    try
                    {
                        entry.Callback(current);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(
                            LogModule,
                            $"Unhandled exception in BindableProperty<{typeof(T).Name}> listener: {ex.Message}");
                    }
                }

                int transitionCount = _transitionListeners.Count;
                for (int i = 0; i < transitionCount; i++)
                {
                    TransitionEntry entry = _transitionListeners[i];
                    if (!entry.IsActive)
                    {
                        continue;
                    }

                    try
                    {
                        entry.Callback(previous, current);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(
                            LogModule,
                            $"Unhandled exception in BindableProperty<{typeof(T).Name}> transition listener: {ex.Message}");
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

        private void DeactivateValue(ValueEntry entry)
        {
            if (!entry.IsActive)
            {
                return;
            }

            entry.IsActive = false;
            _activeValueCount = _activeValueCount > 0 ? _activeValueCount - 1 : 0;

            if (_dispatchDepth > 0)
            {
                _needsCompaction = true;
                return;
            }

            _valueListeners.Remove(entry);
            _pendingValueAdds.Remove(entry);
        }

        private void DeactivateTransition(TransitionEntry entry)
        {
            if (!entry.IsActive)
            {
                return;
            }

            entry.IsActive = false;
            _activeTransitionCount = _activeTransitionCount > 0 ? _activeTransitionCount - 1 : 0;

            if (_dispatchDepth > 0)
            {
                _needsCompaction = true;
                return;
            }

            _transitionListeners.Remove(entry);
            _pendingTransitionAdds.Remove(entry);
        }

        private void FlushPendingMutations()
        {
            if (_needsCompaction)
            {
                for (int i = _valueListeners.Count - 1; i >= 0; i--)
                {
                    if (!_valueListeners[i].IsActive)
                    {
                        _valueListeners.RemoveAt(i);
                    }
                }

                for (int i = _transitionListeners.Count - 1; i >= 0; i--)
                {
                    if (!_transitionListeners[i].IsActive)
                    {
                        _transitionListeners.RemoveAt(i);
                    }
                }

                _needsCompaction = false;
            }

            for (int i = 0; i < _pendingValueAdds.Count; i++)
            {
                ValueEntry entry = _pendingValueAdds[i];
                if (entry.IsActive)
                {
                    _valueListeners.Add(entry);
                }
            }
            _pendingValueAdds.Clear();

            for (int i = 0; i < _pendingTransitionAdds.Count; i++)
            {
                TransitionEntry entry = _pendingTransitionAdds[i];
                if (entry.IsActive)
                {
                    _transitionListeners.Add(entry);
                }
            }
            _pendingTransitionAdds.Clear();
        }

        private sealed class ValueEntry
        {
            public readonly Action<T> Callback;
            public bool IsActive = true;

            public ValueEntry(Action<T> callback)
            {
                Callback = callback;
            }
        }

        private sealed class TransitionEntry
        {
            public readonly Action<T, T> Callback;
            public bool IsActive = true;

            public TransitionEntry(Action<T, T> callback)
            {
                Callback = callback;
            }
        }
    }
}
