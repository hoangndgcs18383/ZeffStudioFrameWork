using System;
using System.Collections.Generic;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Timing
{
    /// <summary>
    /// Abstraction over <see cref="UnityEngine.Time.timeScale"/> for deterministic testing.
    /// </summary>
    public interface ITimeScaleSink
    {
        float TimeScale { get; set; }
    }

    internal sealed class UnityTimeScaleSink : ITimeScaleSink
    {
        public static readonly UnityTimeScaleSink Instance = new UnityTimeScaleSink();

        public float TimeScale
        {
            get => UnityEngine.Time.timeScale;
            set => UnityEngine.Time.timeScale = value;
        }
    }

    /// <summary>
    /// Idempotent lease holding the game paused (<c>timeScale = 0</c>).
    /// Safe to store inside a <see cref="LeaseBag"/> so closing a popup or destroying a controller
    /// always releases its pause lock cleanly.
    /// </summary>
    public sealed class PauseLease : IDisposable
    {
        private Action _release;
        private bool _isReleased;

        public string Reason { get; }
        public bool IsReleased => _isReleased;

        internal PauseLease(string reason, Action release)
        {
            Reason = reason ?? string.Empty;
            _release = release;
            _isReleased = release == null;
        }

        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            Action release = _release;
            _release = null;
            release?.Invoke();
        }

        public void Dispose() => Release();
    }

    /// <summary>
    /// Idempotent lease applying a temporary timeScale multiplier/override (e.g. hitstop or slow-mo).
    /// Highest priority active override wins; active <see cref="PauseLease"/>s always force 0.
    /// </summary>
    public sealed class TimeScaleOverrideLease : IDisposable
    {
        private Action _release;
        private bool _isReleased;

        public float Scale { get; }
        public int Priority { get; }
        public string Reason { get; }
        public bool IsReleased => _isReleased;

        internal TimeScaleOverrideLease(float scale, int priority, string reason, Action release)
        {
            Scale = Mathf.Max(0f, scale);
            Priority = priority;
            Reason = reason ?? string.Empty;
            _release = release;
            _isReleased = release == null;
        }

        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            Action release = _release;
            _release = null;
            release?.Invoke();
        }

        public void Dispose() => Release();
    }

    /// <summary>
    /// Coordinates lease-based pausing and prioritized timeScale overrides so systems never
    /// clobber each other's <c>Time.timeScale</c> writes.
    /// </summary>
    public sealed class TimeScaleController : IDisposable
    {
        private readonly ITimeScaleSink _sink;
        private readonly List<PauseLease> _pauseLeases = new List<PauseLease>();
        private readonly List<OverrideEntry> _overrides = new List<OverrideEntry>();

        private float _baseTimeScale = 1f;
        private long _nextSequence;
        private bool _isPaused;
        private bool _isDisposed;

        public event Action<bool> PauseChanged;

        public float BaseTimeScale
        {
            get => _baseTimeScale;
            set
            {
                _baseTimeScale = Mathf.Max(0f, value);
                ApplyEffectiveTimeScale();
            }
        }

        public int ActivePauseCount => _pauseLeases.Count;
        public int ActiveOverrideCount => _overrides.Count;
        public bool IsPaused => _isPaused;
        public float EffectiveTimeScale => _sink.TimeScale;

        public TimeScaleController(ITimeScaleSink sink = null)
        {
            _sink = sink ?? UnityTimeScaleSink.Instance;
            ApplyEffectiveTimeScale();
        }

        public PauseLease AcquirePauseLease(string reason = null)
        {
            if (_isDisposed)
            {
                return new PauseLease(reason, null);
            }

            PauseLease lease = null;
            lease = new PauseLease(reason, () => ReleasePauseLease(lease));
            _pauseLeases.Add(lease);
            ApplyEffectiveTimeScale();
            return lease;
        }

        public TimeScaleOverrideLease AcquireTimeScaleOverride(float scale, int priority = 0, string reason = null)
        {
            if (_isDisposed)
            {
                return new TimeScaleOverrideLease(scale, priority, reason, null);
            }

            OverrideEntry entry = null;
            var lease = new TimeScaleOverrideLease(scale, priority, reason, () => ReleaseOverride(entry));
            entry = new OverrideEntry(lease, ++_nextSequence);
            _overrides.Add(entry);
            ApplyEffectiveTimeScale();
            return lease;
        }

        public void Reset()
        {
            _pauseLeases.Clear();
            _overrides.Clear();
            _baseTimeScale = 1f;
            ApplyEffectiveTimeScale();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            Reset();
        }

        private void ReleasePauseLease(PauseLease lease)
        {
            if (_pauseLeases.Remove(lease))
            {
                ApplyEffectiveTimeScale();
            }
        }

        private void ReleaseOverride(OverrideEntry entry)
        {
            if (entry != null && _overrides.Remove(entry))
            {
                ApplyEffectiveTimeScale();
            }
        }

        private void ApplyEffectiveTimeScale()
        {
            bool shouldPause = _pauseLeases.Count > 0;
            float targetScale;

            if (shouldPause)
            {
                targetScale = 0f;
            }
            else if (_overrides.Count > 0)
            {
                OverrideEntry winner = _overrides[0];
                for (int i = 1; i < _overrides.Count; i++)
                {
                    OverrideEntry candidate = _overrides[i];
                    if (candidate.Lease.Priority > winner.Lease.Priority
                        || (candidate.Lease.Priority == winner.Lease.Priority && candidate.Sequence > winner.Sequence))
                    {
                        winner = candidate;
                    }
                }

                targetScale = winner.Lease.Scale;
            }
            else
            {
                targetScale = _baseTimeScale;
            }

            _sink.TimeScale = targetScale;

            if (_isPaused != shouldPause)
            {
                _isPaused = shouldPause;
                PauseChanged?.Invoke(_isPaused);
            }
        }

        private sealed class OverrideEntry
        {
            public readonly TimeScaleOverrideLease Lease;
            public readonly long Sequence;

            public OverrideEntry(TimeScaleOverrideLease lease, long sequence)
            {
                Lease = lease;
                Sequence = sequence;
            }
        }
    }

    /// <summary>
    /// Generational handle referencing one scheduled timer in <see cref="TimerService"/>.
    /// </summary>
    public readonly struct TimerHandle
    {
        private readonly TimerService _owner;
        public int TimerId { get; }

        public static TimerHandle Invalid => default;
        public bool IsValid => _owner != null && TimerId != 0 && _owner.IsActive(TimerId);
        public bool IsPaused => _owner != null && _owner.IsPaused(TimerId);
        public float RemainingSeconds => _owner != null ? _owner.GetRemainingSeconds(TimerId) : 0f;

        internal TimerHandle(TimerService owner, int timerId)
        {
            _owner = owner;
            TimerId = timerId;
        }

        public void Pause() => _owner?.Pause(TimerId);
        public void Resume() => _owner?.Resume(TimerId);
        public bool Cancel() => _owner != null && _owner.Cancel(TimerId);
    }

    /// <summary>
    /// Allocation-light timer service supporting scaled/unscaled delays, repeating intervals,
    /// pause/resume, and safe mutation during timer callbacks.
    /// </summary>
    public sealed class TimerService : IDisposable
    {
        private const string LogModule = "Time.Timer";

        private readonly List<TimerEntry> _timers = new List<TimerEntry>();
        private readonly List<TimerEntry> _pendingAdds = new List<TimerEntry>();
        private readonly FrameworkLogger _logger;
        private int _nextTimerId;
        private int _tickDepth;
        private bool _isDisposed;

        public int ActiveTimerCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _timers.Count; i++)
                {
                    if (!_timers[i].Canceled) count++;
                }

                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    if (!_pendingAdds[i].Canceled) count++;
                }

                return count;
            }
        }

        public bool IsDisposed => _isDisposed;

        public TimerService(FrameworkLogger logger = null)
        {
            _logger = logger ?? new FrameworkLogger();
        }

        public TimerHandle Schedule(float delaySeconds, Action callback, bool useUnscaledTime = false)
        {
            return ScheduleRepeating(delaySeconds, callback, repeatCount: 1, useUnscaledTime);
        }

        /// <summary>
        /// Schedules a repeating timer. Pass <paramref name="repeatCount"/> &lt;= 0 to repeat until canceled.
        /// </summary>
        public TimerHandle ScheduleRepeating(
            float intervalSeconds,
            Action callback,
            int repeatCount = -1,
            bool useUnscaledTime = false)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            if (_isDisposed)
            {
                return TimerHandle.Invalid;
            }

            float clampedInterval = Mathf.Max(0f, intervalSeconds);
            var entry = new TimerEntry(++_nextTimerId, clampedInterval, callback, repeatCount, useUnscaledTime);

            if (_tickDepth > 0)
            {
                _pendingAdds.Add(entry);
            }
            else
            {
                _timers.Add(entry);
            }

            return new TimerHandle(this, entry.Id);
        }

        public void Tick(float unscaledDeltaTime, float scaledDeltaTime)
        {
            if (_isDisposed || _timers.Count == 0)
            {
                return;
            }

            _tickDepth++;
            try
            {
                int count = _timers.Count;
                for (int i = 0; i < count; i++)
                {
                    TimerEntry entry = _timers[i];
                    if (entry.Canceled || entry.Paused)
                    {
                        continue;
                    }

                    float dt = entry.UseUnscaledTime ? unscaledDeltaTime : scaledDeltaTime;
                    if (dt < 0f)
                    {
                        dt = 0f;
                    }

                    entry.Remaining -= dt;
                    if (entry.Remaining > 0f)
                    {
                        continue;
                    }

                    if (entry.RemainingExecutions > 0)
                    {
                        entry.RemainingExecutions--;
                        if (entry.RemainingExecutions == 0)
                        {
                            entry.Canceled = true;
                        }
                        else
                        {
                            entry.Remaining = entry.Interval;
                        }
                    }
                    else
                    {
                        entry.Remaining = entry.Interval;
                    }

                    try
                    {
                        entry.Callback();
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(LogModule, $"Timer #{entry.Id} callback threw: {ex.Message}");
                    }
                }
            }
            finally
            {
                _tickDepth--;
                if (_tickDepth == 0)
                {
                    FlushMutations();
                }
            }
        }

        public bool IsActive(int timerId)
        {
            TimerEntry entry = Find(timerId);
            return entry != null && !entry.Canceled;
        }

        public bool IsPaused(int timerId)
        {
            TimerEntry entry = Find(timerId);
            return entry != null && !entry.Canceled && entry.Paused;
        }

        public float GetRemainingSeconds(int timerId)
        {
            TimerEntry entry = Find(timerId);
            return entry != null && !entry.Canceled ? Mathf.Max(0f, entry.Remaining) : 0f;
        }

        public void Pause(int timerId)
        {
            TimerEntry entry = Find(timerId);
            if (entry != null && !entry.Canceled)
            {
                entry.Paused = true;
            }
        }

        public void Resume(int timerId)
        {
            TimerEntry entry = Find(timerId);
            if (entry != null && !entry.Canceled)
            {
                entry.Paused = false;
            }
        }

        public bool Cancel(int timerId)
        {
            TimerEntry entry = Find(timerId);
            if (entry == null || entry.Canceled)
            {
                return false;
            }

            entry.Canceled = true;
            if (_tickDepth == 0)
            {
                _timers.Remove(entry);
                _pendingAdds.Remove(entry);
            }

            return true;
        }

        public void CancelAll()
        {
            for (int i = 0; i < _timers.Count; i++) _timers[i].Canceled = true;
            for (int i = 0; i < _pendingAdds.Count; i++) _pendingAdds[i].Canceled = true;
            if (_tickDepth == 0)
            {
                _timers.Clear();
                _pendingAdds.Clear();
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            CancelAll();
        }

        private TimerEntry Find(int timerId)
        {
            if (timerId == 0) return null;
            for (int i = 0; i < _timers.Count; i++)
            {
                if (_timers[i].Id == timerId) return _timers[i];
            }

            for (int i = 0; i < _pendingAdds.Count; i++)
            {
                if (_pendingAdds[i].Id == timerId) return _pendingAdds[i];
            }

            return null;
        }

        private void FlushMutations()
        {
            for (int i = _timers.Count - 1; i >= 0; i--)
            {
                if (_timers[i].Canceled)
                {
                    _timers.RemoveAt(i);
                }
            }

            if (_pendingAdds.Count > 0)
            {
                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    if (!_pendingAdds[i].Canceled)
                    {
                        _timers.Add(_pendingAdds[i]);
                    }
                }

                _pendingAdds.Clear();
            }
        }

        private sealed class TimerEntry
        {
            public readonly int Id;
            public readonly float Interval;
            public readonly Action Callback;
            public readonly bool UseUnscaledTime;
            public float Remaining;
            public int RemainingExecutions;
            public bool Paused;
            public bool Canceled;

            public TimerEntry(int id, float interval, Action callback, int repeatCount, bool useUnscaledTime)
            {
                Id = id;
                Interval = interval;
                Remaining = interval;
                Callback = callback;
                RemainingExecutions = repeatCount <= 0 ? -1 : repeatCount;
                UseUnscaledTime = useUnscaledTime;
            }
        }
    }

    /// <summary>
    /// Entry point for the Time module combining lease-based <see cref="Scale"/> control
    /// and scaled/unscaled <see cref="Timers"/>.
    /// </summary>
    public sealed class TimeService : IDisposable
    {
        private bool _isDisposed;

        public TimeScaleController Scale { get; }
        public TimerService Timers { get; }
        public bool IsDisposed => _isDisposed;

        public TimeService(ITimeScaleSink sink = null, FrameworkLogger logger = null)
        {
            Scale = new TimeScaleController(sink);
            Timers = new TimerService(logger);
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            float scaledDelta = unscaledDeltaTime * Scale.EffectiveTimeScale;
            Timers.Tick(unscaledDeltaTime, scaledDelta);
        }

        public void Tick(float unscaledDeltaTime, float scaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            Timers.Tick(unscaledDeltaTime, scaledDeltaTime);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            Timers.Dispose();
            Scale.Dispose();
        }
    }
}
