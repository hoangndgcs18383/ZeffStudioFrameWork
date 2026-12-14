using System;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Observables;

namespace ZeffStudio.Framework.InputRouting
{
    /// <summary>
    /// Lease-based input channel router coordinating prioritized contexts and stacked block locks.
    /// Effective channels equal <c>ActiveContextAllowedChannels &amp; ~CombinedBlockedChannels</c>,
    /// ensuring overlapping popups, cutscenes, and UI transitions never leave input permanently stuck.
    /// </summary>
    public sealed class InputContextService : IDisposable
    {
        private const string LogModule = "Input";

        private readonly FrameworkLogger _logger;
        private readonly BindableProperty<InputChannelMask> _enabledChannels;
        private readonly List<InputBlockLease> _blockLeases = new List<InputBlockLease>();
        private readonly List<ContextEntry> _contextLeases = new List<ContextEntry>();
        private readonly List<SinkEntry> _sinks = new List<SinkEntry>();
        private readonly List<SinkEntry> _pendingSinkAdds = new List<SinkEntry>();

        private InputChannelMask _baseChannels;
        private int _nextLeaseId;
        private long _nextSequence;
        private int _sinkNotifyDepth;
        private bool _needsSinkCompaction;
        private bool _isDisposed;

        public InputChannelMask BaseChannels
        {
            get => _baseChannels;
            set
            {
                if (_isDisposed || _baseChannels == value)
                {
                    return;
                }

                _baseChannels = value;
                Recalculate();
            }
        }

        public IReadOnlyBindable<InputChannelMask> EnabledChannels => _enabledChannels;
        public InputChannelMask CurrentChannels => _enabledChannels.Value;
        public int ActiveBlockLeaseCount => _blockLeases.Count;
        public int ActiveContextLeaseCount => _contextLeases.Count;
        public bool IsGameplayEnabled => IsChannelEnabled(InputChannelMask.Gameplay);
        public bool IsUIEnabled => IsChannelEnabled(InputChannelMask.UI);
        public bool IsDisposed => _isDisposed;

        public InputContextService(
            InputChannelMask baseChannels = InputChannelMask.All,
            FrameworkLogger logger = null)
        {
            _logger = logger ?? new FrameworkLogger();
            _baseChannels = baseChannels;
            _enabledChannels = new BindableProperty<InputChannelMask>(baseChannels, logger: _logger);
        }

        public bool IsChannelEnabled(InputChannelMask channel)
        {
            return channel != InputChannelMask.None && (CurrentChannels & channel) == channel;
        }

        public InputBlockLease AcquireBlock(InputChannelMask blockedChannels, string reason = null)
        {
            if (_isDisposed)
            {
                _logger.Warning(LogModule, "AcquireBlock called on disposed InputContextService; returning released lease.");
                return new InputBlockLease(0, blockedChannels, reason, null);
            }

            InputBlockLease lease = null;
            int id = ++_nextLeaseId;
            lease = new InputBlockLease(id, blockedChannels, reason, () => ReleaseBlock(lease));
            _blockLeases.Add(lease);
            Recalculate();
            return lease;
        }

        public InputBlockLease BlockAll(string reason = null) => AcquireBlock(InputChannelMask.All, reason);

        public InputBlockLease BlockGameplay(string reason = null) => AcquireBlock(InputChannelMask.Gameplay, reason);

        public InputContextLease PushContext(InputChannelMask allowedChannels, int priority = 0, string reason = null)
        {
            if (_isDisposed)
            {
                _logger.Warning(LogModule, "PushContext called on disposed InputContextService; returning released lease.");
                return new InputContextLease(0, allowedChannels, priority, reason, null);
            }

            ContextEntry entry = null;
            int id = ++_nextLeaseId;
            var lease = new InputContextLease(id, allowedChannels, priority, reason, () => ReleaseContext(entry));
            entry = new ContextEntry(lease, ++_nextSequence);
            _contextLeases.Add(entry);
            Recalculate();
            return lease;
        }

        public IDisposable RegisterSink(IInputChannelSink sink, bool invokeImmediately = true)
        {
            if (sink == null)
            {
                throw new ArgumentNullException(nameof(sink));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, "Ignored RegisterSink because InputContextService is disposed.");
                return SinkSubscription.Empty;
            }

            var entry = new SinkEntry(sink);
            if (_sinkNotifyDepth > 0)
            {
                _pendingSinkAdds.Add(entry);
            }
            else
            {
                _sinks.Add(entry);
            }

            var sub = new SinkSubscription(() => DeactivateSink(entry));

            if (invokeImmediately && entry.IsActive)
            {
                try
                {
                    sink.ApplyEnabledChannels(CurrentChannels);
                }
                catch (Exception ex)
                {
                    _logger.Error(LogModule, $"Unhandled exception in immediate IInputChannelSink: {ex.Message}");
                }
            }

            return sub;
        }

        public void Reset()
        {
            if (_isDisposed)
            {
                return;
            }

            _blockLeases.Clear();
            _contextLeases.Clear();
            Recalculate();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _blockLeases.Clear();
            _contextLeases.Clear();

            if (_enabledChannels.SetValue(InputChannelMask.None))
            {
                NotifySinks(InputChannelMask.None);
            }

            for (int i = 0; i < _sinks.Count; i++)
            {
                _sinks[i].IsActive = false;
            }
            for (int i = 0; i < _pendingSinkAdds.Count; i++)
            {
                _pendingSinkAdds[i].IsActive = false;
            }

            if (_sinkNotifyDepth == 0)
            {
                _sinks.Clear();
                _pendingSinkAdds.Clear();
                _needsSinkCompaction = false;
            }
            else
            {
                _needsSinkCompaction = true;
            }

            _enabledChannels.Dispose();
        }

        private void ReleaseBlock(InputBlockLease lease)
        {
            if (lease != null && _blockLeases.Remove(lease) && !_isDisposed)
            {
                Recalculate();
            }
        }

        private void ReleaseContext(ContextEntry entry)
        {
            if (entry != null && _contextLeases.Remove(entry) && !_isDisposed)
            {
                Recalculate();
            }
        }

        private void Recalculate()
        {
            InputChannelMask allowed;
            if (_isDisposed)
            {
                allowed = InputChannelMask.None;
            }
            else if (_contextLeases.Count > 0)
            {
                ContextEntry winner = _contextLeases[0];
                for (int i = 1; i < _contextLeases.Count; i++)
                {
                    ContextEntry candidate = _contextLeases[i];
                    if (candidate.Lease.Priority > winner.Lease.Priority
                        || (candidate.Lease.Priority == winner.Lease.Priority && candidate.Sequence > winner.Sequence))
                    {
                        winner = candidate;
                    }
                }

                allowed = winner.Lease.AllowedChannels;
            }
            else
            {
                allowed = _baseChannels;
            }

            InputChannelMask blocked = InputChannelMask.None;
            for (int i = 0; i < _blockLeases.Count; i++)
            {
                blocked |= _blockLeases[i].BlockedChannels;
            }

            InputChannelMask effective = allowed & ~blocked;
            if (_enabledChannels.SetValue(effective))
            {
                NotifySinks(effective);
            }
        }

        private void NotifySinks(InputChannelMask effective)
        {
            if (_sinks.Count == 0)
            {
                return;
            }

            _sinkNotifyDepth++;
            try
            {
                int snapshotCount = _sinks.Count;
                for (int i = 0; i < snapshotCount; i++)
                {
                    SinkEntry entry = _sinks[i];
                    if (!entry.IsActive)
                    {
                        continue;
                    }

                    try
                    {
                        entry.Sink.ApplyEnabledChannels(effective);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(LogModule, $"Unhandled exception in IInputChannelSink: {ex.Message}");
                    }
                }
            }
            finally
            {
                _sinkNotifyDepth--;
                if (_sinkNotifyDepth == 0)
                {
                    FlushSinkMutations();
                }
            }
        }

        private void DeactivateSink(SinkEntry entry)
        {
            if (!entry.IsActive)
            {
                return;
            }

            entry.IsActive = false;
            if (_sinkNotifyDepth > 0)
            {
                _needsSinkCompaction = true;
                return;
            }

            _sinks.Remove(entry);
            _pendingSinkAdds.Remove(entry);
        }

        private void FlushSinkMutations()
        {
            if (_needsSinkCompaction)
            {
                for (int i = _sinks.Count - 1; i >= 0; i--)
                {
                    if (!_sinks[i].IsActive)
                    {
                        _sinks.RemoveAt(i);
                    }
                }

                _needsSinkCompaction = false;
            }

            for (int i = 0; i < _pendingSinkAdds.Count; i++)
            {
                SinkEntry entry = _pendingSinkAdds[i];
                if (entry.IsActive)
                {
                    _sinks.Add(entry);
                }
            }

            _pendingSinkAdds.Clear();
        }

        private sealed class ContextEntry
        {
            public readonly InputContextLease Lease;
            public readonly long Sequence;

            public ContextEntry(InputContextLease lease, long sequence)
            {
                Lease = lease;
                Sequence = sequence;
            }
        }

        private sealed class SinkEntry
        {
            public readonly IInputChannelSink Sink;
            public bool IsActive = true;

            public SinkEntry(IInputChannelSink sink)
            {
                Sink = sink;
            }
        }

        private sealed class SinkSubscription : IDisposable
        {
            public static readonly SinkSubscription Empty = new SinkSubscription(null);

            private Action _unsubscribe;
            private bool _isDisposed;

            public SinkSubscription(Action unsubscribe)
            {
                _unsubscribe = unsubscribe;
                _isDisposed = unsubscribe == null;
            }

            public void Dispose()
            {
                if (_isDisposed)
                {
                    return;
                }

                _isDisposed = true;
                Action action = _unsubscribe;
                _unsubscribe = null;
                action?.Invoke();
            }
        }
    }
}
