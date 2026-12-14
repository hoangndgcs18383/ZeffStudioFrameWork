using System;
using System.Threading;

namespace ZeffStudio.Framework.Addressables
{
    internal interface IPendingOperationControl
    {
        void AbandonFromLoader();
    }

    /// <summary>
    /// Callback-driven pending operation shared between the standard <c>Task</c> API and the
    /// optional <c>UniTask</c> extension assembly (avoiding Task allocation when UniTask is used).
    /// Guarantees that any handle completing after cancellation or loader disposal is released immediately.
    /// </summary>
    public sealed class PendingAddressablesOperation<TResult> : IPendingOperationControl
    {
        private enum State
        {
            Pending = 0,
            Succeeded = 1,
            Failed = 2,
            Canceled = 3
        }

        private State _state = State.Pending;
        private TResult _result;
        private Exception _error;

        private Action<TResult> _onSucceeded;
        private Action<Exception> _onFailed;
        private Action _onCanceled;

        private CancellationTokenRegistration _cancellationRegistration;
        private Action _onSettledCleanup;

        public bool IsSettled => _state != State.Pending;

        internal PendingAddressablesOperation()
        {
        }

        internal static PendingAddressablesOperation<TResult> CreateCanceled()
        {
            var op = new PendingAddressablesOperation<TResult>();
            op._state = State.Canceled;
            return op;
        }

        internal static PendingAddressablesOperation<TResult> CreateFailed(Exception error)
        {
            var op = new PendingAddressablesOperation<TResult>();
            op._state = State.Failed;
            op._error = error;
            return op;
        }

        internal void AttachCancellation(CancellationToken cancellationToken, Action onSettledCleanup)
        {
            _onSettledCleanup = onSettledCleanup;
            if (cancellationToken.CanBeCanceled)
            {
                _cancellationRegistration = cancellationToken.Register(OnExternalCancellationRequested);
            }
        }

        /// <summary>
        /// Subscribes completion callbacks. If the operation already settled synchronously,
        /// the matching callback is invoked immediately.
        /// </summary>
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
                    _onSucceeded = onSucceeded;
                    _onFailed = onFailed;
                    _onCanceled = onCanceled;
                    return;
            }
        }

        internal bool TryCompleteSuccess(TResult result)
        {
            if (_state != State.Pending)
            {
                return false;
            }

            _state = State.Succeeded;
            _result = result;
            CleanupAfterSettle();

            Action<TResult> callback = _onSucceeded;
            ClearCallbacks();
            callback?.Invoke(result);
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
            CleanupAfterSettle();

            Action<Exception> callback = _onFailed;
            ClearCallbacks();
            callback?.Invoke(error);
            return true;
        }

        internal bool TryCompleteCanceled()
        {
            if (_state != State.Pending)
            {
                return false;
            }

            _state = State.Canceled;
            CleanupAfterSettle();

            Action callback = _onCanceled;
            ClearCallbacks();
            callback?.Invoke();
            return true;
        }

        void IPendingOperationControl.AbandonFromLoader()
        {
            TryCompleteCanceled();
        }

        private void OnExternalCancellationRequested()
        {
            TryCompleteCanceled();
        }

        private void CleanupAfterSettle()
        {
            _cancellationRegistration.Dispose();
            Action cleanup = _onSettledCleanup;
            _onSettledCleanup = null;
            cleanup?.Invoke();
        }

        private void ClearCallbacks()
        {
            _onSucceeded = null;
            _onFailed = null;
            _onCanceled = null;
        }
    }
}
