using System;
using System.Threading;

namespace ZeffStudio.Framework.SceneFlow
{
    /// <summary>
    /// Zero-Task-allocation callback operation used internally by both the <c>Task</c> API
    /// and the optional <c>ZeffStudio.Framework.UniTask</c> extension layer.
    /// </summary>
    public sealed class PendingSceneOperation<TResult>
    {
        private enum State
        {
            Pending = 0,
            Succeeded = 1,
            Failed = 2,
            Canceled = 3
        }

        private State _state;
        private TResult _result;
        private Exception _error;
        private Action<TResult> _onSucceeded;
        private Action<Exception> _onFailed;
        private Action _onCanceled;
        private CancellationTokenRegistration _cancelRegistration;

        public bool IsSettled => _state != State.Pending;

        public static PendingSceneOperation<TResult> CreateFailed(Exception error)
        {
            var op = new PendingSceneOperation<TResult>
            {
                _state = State.Failed,
                _error = error
            };
            return op;
        }

        public static PendingSceneOperation<TResult> CreateCanceled()
        {
            return new PendingSceneOperation<TResult> { _state = State.Canceled };
        }

        public static PendingSceneOperation<TResult> CreateSucceeded(TResult result)
        {
            return new PendingSceneOperation<TResult>
            {
                _state = State.Succeeded,
                _result = result
            };
        }

        public void Subscribe(Action<TResult> onSucceeded, Action<Exception> onFailed, Action onCanceled)
        {
            switch (_state)
            {
                case State.Succeeded:
                    onSucceeded?.Invoke(_result);
                    return;
                case State.Failed:
                    onFailed?.Invoke(_error);
                    return;
                case State.Canceled:
                    onCanceled?.Invoke();
                    return;
                default:
                    _onSucceeded += onSucceeded;
                    _onFailed += onFailed;
                    _onCanceled += onCanceled;
                    return;
            }
        }

        internal void AttachCancellation(CancellationToken cancellationToken, Action onCanceledCleanup)
        {
            if (!cancellationToken.CanBeCanceled)
            {
                return;
            }

            _cancelRegistration = cancellationToken.Register(() =>
            {
                if (TryCancel())
                {
                    onCanceledCleanup?.Invoke();
                }
            });
        }

        internal bool TryCompleteSuccess(TResult result)
        {
            if (_state != State.Pending)
            {
                return false;
            }

            _state = State.Succeeded;
            _result = result;
            _cancelRegistration.Dispose();

            Action<TResult> handler = _onSucceeded;
            ClearHandlers();
            handler?.Invoke(result);
            return true;
        }

        internal bool TryCompleteFailure(Exception error)
        {
            if (_state != State.Pending)
            {
                return false;
            }

            _state = State.Failed;
            _error = error;
            _cancelRegistration.Dispose();

            Action<Exception> handler = _onFailed;
            ClearHandlers();
            handler?.Invoke(error);
            return true;
        }

        internal bool TryCancel()
        {
            if (_state != State.Pending)
            {
                return false;
            }

            _state = State.Canceled;
            _cancelRegistration.Dispose();

            Action handler = _onCanceled;
            ClearHandlers();
            handler?.Invoke();
            return true;
        }

        private void ClearHandlers()
        {
            _onSucceeded = null;
            _onFailed = null;
            _onCanceled = null;
        }
    }
}
