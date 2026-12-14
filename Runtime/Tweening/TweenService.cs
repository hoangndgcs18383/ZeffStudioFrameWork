using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Timing;

namespace ZeffStudio.Framework.Tweening
{
    /// <summary>
    /// Generational handle referencing a single tween inside <see cref="TweenService"/>.
    /// Zero-Task-allocation unless <see cref="AwaitAsync"/> is explicitly awaited.
    /// </summary>
    public readonly struct TweenHandle
    {
        private readonly TweenService _owner;
        private readonly int _id;
        private readonly bool _immediateSuccess;

        public int Id => _id;
        public bool IsValid => _owner != null && _owner.IsTweenActive(_id);
        public bool IsPaused => _owner != null && _owner.IsTweenPaused(_id);

        internal TweenHandle(TweenService owner, int id, bool immediateSuccess = false)
        {
            _owner = owner;
            _id = id;
            _immediateSuccess = immediateSuccess;
        }

        public void Pause() => _owner?.Pause(_id);
        public void Resume() => _owner?.Resume(_id);
        public bool Cancel() => _owner != null && _owner.Cancel(_id);
        public bool Complete(bool invokeUpdateAtEnd = true) => _owner != null && _owner.Complete(_id, invokeUpdateAtEnd);

        public Task AwaitAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }

            if (_owner == null)
            {
                return _immediateSuccess ? Task.CompletedTask : Task.CompletedTask;
            }

            return _owner.AwaitTweenAsync(_id, cancellationToken);
        }
    }

    /// <summary>
    /// Procedural UI &amp; gameplay tween runner driven explicitly via <see cref="Tick"/>
    /// (supports both unscaled UI animations and <see cref="TimeService"/>-paused gameplay tweens).
    /// </summary>
    public sealed class TweenService : IDisposable
    {
        private const string LogModule = "Tweening";
        private const int TerminalHistoryCapacity = 64;

        private readonly TimeService _time;
        private readonly FrameworkLogger _logger;
        private readonly List<TweenEntry> _tweens = new List<TweenEntry>();
        private readonly List<TweenEntry> _pendingAdds = new List<TweenEntry>();
        private readonly Dictionary<int, bool> _terminalWasCanceled = new Dictionary<int, bool>();
        private readonly Queue<int> _terminalOrder = new Queue<int>();

        private int _nextTweenId;
        private int _tickDepth;
        private bool _isDisposed;

        public int ActiveTweenCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _tweens.Count; i++)
                {
                    if (_tweens[i].State == EntryState.Active)
                    {
                        count++;
                    }
                }

                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    if (_pendingAdds[i].State == EntryState.Active)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public bool IsDisposed => _isDisposed;

        public TweenService(TimeService time = null, FrameworkLogger logger = null)
        {
            _time = time;
            _logger = logger ?? new FrameworkLogger();
        }

        public TweenHandle TweenNormalized(
            float durationSeconds,
            Action<float> onEvaluated,
            Ease ease = Ease.OutQuad,
            bool useUnscaledTime = true,
            Action onComplete = null)
        {
            if (onEvaluated == null)
            {
                throw new ArgumentNullException(nameof(onEvaluated));
            }

            if (_isDisposed)
            {
                return default;
            }

            if (durationSeconds <= 0f)
            {
                SafeInvokeUpdate(0, onEvaluated, 1f);
                SafeInvokeComplete(0, onComplete);
                return new TweenHandle(null, 0, immediateSuccess: true);
            }

            var entry = new TweenEntry(++_nextTweenId, durationSeconds, ease, useUnscaledTime, onEvaluated, onComplete);
            SafeInvokeUpdate(entry.Id, onEvaluated, EaseEvaluator.Evaluate(ease, 0f));

            if (_tickDepth > 0)
            {
                _pendingAdds.Add(entry);
            }
            else
            {
                _tweens.Add(entry);
            }

            return new TweenHandle(this, entry.Id);
        }

        public TweenHandle TweenFloat(
            float from,
            float to,
            float durationSeconds,
            Action<float> onValue,
            Ease ease = Ease.OutQuad,
            bool useUnscaledTime = true,
            Action onComplete = null)
        {
            if (onValue == null)
            {
                throw new ArgumentNullException(nameof(onValue));
            }

            return TweenNormalized(
                durationSeconds,
                t => onValue(from + (to - from) * t),
                ease,
                useUnscaledTime,
                onComplete);
        }

        public TweenHandle TweenVector3(
            Vector3 from,
            Vector3 to,
            float durationSeconds,
            Action<Vector3> onValue,
            Ease ease = Ease.OutQuad,
            bool useUnscaledTime = true,
            Action onComplete = null)
        {
            if (onValue == null)
            {
                throw new ArgumentNullException(nameof(onValue));
            }

            return TweenNormalized(
                durationSeconds,
                t => onValue(new Vector3(
                    from.x + (to.x - from.x) * t,
                    from.y + (to.y - from.y) * t,
                    from.z + (to.z - from.z) * t)),
                ease,
                useUnscaledTime,
                onComplete);
        }

        public TweenHandle TweenColor(
            Color from,
            Color to,
            float durationSeconds,
            Action<Color> onValue,
            Ease ease = Ease.OutQuad,
            bool useUnscaledTime = true,
            Action onComplete = null)
        {
            if (onValue == null)
            {
                throw new ArgumentNullException(nameof(onValue));
            }

            return TweenNormalized(
                durationSeconds,
                t => onValue(Color.Lerp(from, to, t)),
                ease,
                useUnscaledTime,
                onComplete);
        }

        public TweenHandle FadeCanvasGroup(
            CanvasGroup canvasGroup,
            float targetAlpha,
            float durationSeconds,
            Ease ease = Ease.OutQuad,
            bool useUnscaledTime = true,
            Action onComplete = null)
        {
            if (canvasGroup == null)
            {
                return default;
            }

            float startAlpha = canvasGroup.alpha;
            float clampedTarget = Mathf.Clamp01(targetAlpha);
            return TweenFloat(
                startAlpha,
                clampedTarget,
                durationSeconds,
                a =>
                {
                    if (canvasGroup != null)
                    {
                        canvasGroup.alpha = a;
                    }
                },
                ease,
                useUnscaledTime,
                onComplete);
        }

        public Task FadeCanvasGroupAsync(
            CanvasGroup canvasGroup,
            float targetAlpha,
            float durationSeconds,
            Ease ease = Ease.OutQuad,
            bool useUnscaledTime = true,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }

            if (canvasGroup == null || _isDisposed)
            {
                return Task.CompletedTask;
            }

            TweenHandle handle = FadeCanvasGroup(canvasGroup, targetAlpha, durationSeconds, ease, useUnscaledTime);
            return handle.AwaitAsync(cancellationToken);
        }

        public TweenHandle ScaleTransform(
            Transform target,
            Vector3 fromScale,
            Vector3 toScale,
            float durationSeconds,
            Ease ease = Ease.OutBack,
            bool useUnscaledTime = true,
            Action onComplete = null)
        {
            if (target == null)
            {
                return default;
            }

            return TweenVector3(
                fromScale,
                toScale,
                durationSeconds,
                scale =>
                {
                    if (target != null)
                    {
                        target.localScale = scale;
                    }
                },
                ease,
                useUnscaledTime,
                onComplete);
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed || _tweens.Count == 0)
            {
                return;
            }

            float unscaled = unscaledDeltaTime > 0f ? unscaledDeltaTime : 0f;
            float timeScale = _time != null ? _time.Scale.EffectiveTimeScale : UnityEngine.Time.timeScale;
            float scaled = unscaled * (timeScale > 0f ? timeScale : 0f);

            _tickDepth++;
            try
            {
                int count = _tweens.Count;
                for (int i = 0; i < count; i++)
                {
                    TweenEntry entry = _tweens[i];
                    if (entry.State != EntryState.Active || entry.Paused)
                    {
                        continue;
                    }

                    float dt = entry.UseUnscaledTime ? unscaled : scaled;
                    if (dt <= 0f)
                    {
                        continue;
                    }

                    entry.Elapsed += dt;
                    float progress = Mathf.Clamp01(entry.Elapsed / entry.Duration);
                    float evaluated = EaseEvaluator.Evaluate(entry.Ease, progress);
                    SafeInvokeUpdate(entry.Id, entry.OnEvaluated, evaluated);

                    if (entry.State == EntryState.Active && entry.Elapsed >= entry.Duration)
                    {
                        FinishEntry(entry, canceled: false);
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

        public void CancelAll()
        {
            CancelList(_tweens);
            CancelList(_pendingAdds);

            if (_tickDepth == 0)
            {
                _tweens.Clear();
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
            _terminalWasCanceled.Clear();
            _terminalOrder.Clear();
        }

        internal bool IsTweenActive(int tweenId)
        {
            TweenEntry entry = Find(tweenId);
            return entry != null && entry.State == EntryState.Active;
        }

        internal bool IsTweenPaused(int tweenId)
        {
            TweenEntry entry = Find(tweenId);
            return entry != null && entry.State == EntryState.Active && entry.Paused;
        }

        internal void Pause(int tweenId)
        {
            TweenEntry entry = Find(tweenId);
            if (entry != null && entry.State == EntryState.Active)
            {
                entry.Paused = true;
            }
        }

        internal void Resume(int tweenId)
        {
            TweenEntry entry = Find(tweenId);
            if (entry != null && entry.State == EntryState.Active)
            {
                entry.Paused = false;
            }
        }

        internal bool Cancel(int tweenId)
        {
            TweenEntry entry = Find(tweenId);
            if (entry == null || entry.State != EntryState.Active)
            {
                return false;
            }

            FinishEntry(entry, canceled: true);
            if (_tickDepth == 0)
            {
                _tweens.Remove(entry);
                _pendingAdds.Remove(entry);
            }

            return true;
        }

        internal bool Complete(int tweenId, bool invokeUpdateAtEnd)
        {
            TweenEntry entry = Find(tweenId);
            if (entry == null || entry.State != EntryState.Active)
            {
                return false;
            }

            if (invokeUpdateAtEnd)
            {
                SafeInvokeUpdate(entry.Id, entry.OnEvaluated, EaseEvaluator.Evaluate(entry.Ease, 1f));
            }

            if (entry.State == EntryState.Active)
            {
                FinishEntry(entry, canceled: false);
            }

            if (_tickDepth == 0)
            {
                _tweens.Remove(entry);
                _pendingAdds.Remove(entry);
            }

            return true;
        }

        internal async Task AwaitTweenAsync(int tweenId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            TweenEntry entry = Find(tweenId);
            if (entry == null)
            {
                if (_terminalWasCanceled.TryGetValue(tweenId, out bool wasCanceled) && wasCanceled)
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                return;
            }

            if (entry.State == EntryState.Canceled)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (entry.State == EntryState.Completed)
            {
                return;
            }

            if (entry.CompletionSource == null)
            {
                entry.CompletionSource = new TaskCompletionSource<bool>();
            }

            if (!cancellationToken.CanBeCanceled)
            {
                await entry.CompletionSource.Task;
                return;
            }

            using (cancellationToken.Register(() => CancelWithToken(tweenId, cancellationToken)))
            {
                await entry.CompletionSource.Task;
            }
        }

        private void CancelWithToken(int tweenId, CancellationToken ct)
        {
            TweenEntry entry = Find(tweenId);
            if (entry == null || entry.State != EntryState.Active)
            {
                return;
            }

            entry.State = EntryState.Canceled;
            RecordTerminalState(entry.Id, wasCanceled: true);
            entry.CompletionSource?.TrySetCanceled(ct);

            if (_tickDepth == 0)
            {
                _tweens.Remove(entry);
                _pendingAdds.Remove(entry);
            }
        }

        private void CancelList(List<TweenEntry> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                TweenEntry entry = list[i];
                if (entry.State == EntryState.Active)
                {
                    entry.State = EntryState.Canceled;
                    RecordTerminalState(entry.Id, wasCanceled: true);
                    entry.CompletionSource?.TrySetCanceled();
                }
            }
        }

        private void FinishEntry(TweenEntry entry, bool canceled)
        {
            if (entry.State != EntryState.Active)
            {
                return;
            }

            entry.State = canceled ? EntryState.Canceled : EntryState.Completed;
            RecordTerminalState(entry.Id, canceled);

            if (!canceled)
            {
                SafeInvokeComplete(entry.Id, entry.OnComplete);
                entry.CompletionSource?.TrySetResult(true);
            }
            else
            {
                entry.CompletionSource?.TrySetCanceled();
            }
        }

        private void RecordTerminalState(int tweenId, bool wasCanceled)
        {
            _terminalWasCanceled[tweenId] = wasCanceled;
            _terminalOrder.Enqueue(tweenId);
            while (_terminalOrder.Count > TerminalHistoryCapacity)
            {
                int oldest = _terminalOrder.Dequeue();
                _terminalWasCanceled.Remove(oldest);
            }
        }

        private TweenEntry Find(int tweenId)
        {
            if (tweenId == 0)
            {
                return null;
            }

            for (int i = 0; i < _tweens.Count; i++)
            {
                if (_tweens[i].Id == tweenId)
                {
                    return _tweens[i];
                }
            }

            for (int i = 0; i < _pendingAdds.Count; i++)
            {
                if (_pendingAdds[i].Id == tweenId)
                {
                    return _pendingAdds[i];
                }
            }

            return null;
        }

        private void FlushMutations()
        {
            for (int i = _tweens.Count - 1; i >= 0; i--)
            {
                if (_tweens[i].State != EntryState.Active)
                {
                    _tweens.RemoveAt(i);
                }
            }

            for (int i = 0; i < _pendingAdds.Count; i++)
            {
                TweenEntry entry = _pendingAdds[i];
                if (entry.State == EntryState.Active)
                {
                    _tweens.Add(entry);
                }
            }

            _pendingAdds.Clear();
        }

        private void SafeInvokeUpdate(int tweenId, Action<float> callback, float value)
        {
            try
            {
                callback(value);
            }
            catch (Exception ex)
            {
                _logger.Error(LogModule, $"Tween #{tweenId} update callback threw: {ex.Message}");
            }
        }

        private void SafeInvokeComplete(int tweenId, Action callback)
        {
            if (callback == null)
            {
                return;
            }

            try
            {
                callback();
            }
            catch (Exception ex)
            {
                _logger.Error(LogModule, $"Tween #{tweenId} complete callback threw: {ex.Message}");
            }
        }

        private enum EntryState
        {
            Active = 0,
            Completed = 1,
            Canceled = 2
        }

        private sealed class TweenEntry
        {
            public readonly int Id;
            public readonly float Duration;
            public readonly Ease Ease;
            public readonly bool UseUnscaledTime;
            public readonly Action<float> OnEvaluated;
            public readonly Action OnComplete;

            public float Elapsed;
            public bool Paused;
            public EntryState State = EntryState.Active;
            public TaskCompletionSource<bool> CompletionSource;

            public TweenEntry(
                int id,
                float duration,
                Ease ease,
                bool useUnscaledTime,
                Action<float> onEvaluated,
                Action onComplete)
            {
                Id = id;
                Duration = duration;
                Ease = ease;
                UseUnscaledTime = useUnscaledTime;
                OnEvaluated = onEvaluated;
                OnComplete = onComplete;
            }
        }
    }
}
