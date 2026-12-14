using System;
using System.Threading;
using System.Threading.Tasks;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.StateMachine
{
    public enum StateTransitionPolicy
    {
        /// <summary>Rejects a new transition request while another transition is currently executing.</summary>
        RejectIfTransitioning = 0,
        /// <summary>Cancels the in-flight transition's token and proceeds with the newer state.</summary>
        CancelAndReplace = 1
    }

    public interface IAsyncState<in TContext>
    {
        Task EnterAsync(TContext context, CancellationToken cancellationToken);
        void Tick(TContext context, float deltaTime);
        Task ExitAsync(TContext context, CancellationToken cancellationToken);
    }

    public abstract class AsyncStateBase<TContext> : IAsyncState<TContext>
    {
        public virtual Task EnterAsync(TContext context, CancellationToken cancellationToken) => Task.CompletedTask;
        public virtual void Tick(TContext context, float deltaTime) { }
        public virtual Task ExitAsync(TContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>
    /// Generic async finite state machine with per-state lifetime cancellation, re-entrant
    /// transition guards, and <see cref="StateTransitionPolicy"/> support.
    /// </summary>
    public sealed class AsyncStateMachine<TContext> : IDisposable
    {
        private const string LogModule = "StateMachine";

        private readonly FrameworkLogger _logger;
        private CancellationTokenSource _activeStateCts;
        private CancellationTokenSource _transitionCts;
        private int _transitionVersion;
        private bool _isTransitioning;
        private bool _isDisposed;

        public TContext Context { get; }
        public IAsyncState<TContext> CurrentState { get; private set; }
        public IAsyncState<TContext> PreviousState { get; private set; }
        public CancellationToken ActiveStateToken => _activeStateCts != null ? _activeStateCts.Token : CancellationToken.None;
        public bool IsTransitioning => _isTransitioning;
        public bool IsDisposed => _isDisposed;

        public event Action<IAsyncState<TContext>, IAsyncState<TContext>> StateChanged;

        public AsyncStateMachine(TContext context, FrameworkLogger logger = null)
        {
            Context = context;
            _logger = logger ?? new FrameworkLogger();
        }

        public async Task<bool> ChangeStateAsync(
            IAsyncState<TContext> nextState,
            StateTransitionPolicy policy = StateTransitionPolicy.RejectIfTransitioning,
            CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(AsyncStateMachine<TContext>));
            }

            if (nextState == null)
            {
                throw new ArgumentNullException(nameof(nextState));
            }

            if (_isTransitioning)
            {
                if (policy == StateTransitionPolicy.RejectIfTransitioning)
                {
                    _logger.Warning(
                        LogModule,
                        $"Rejected transition to '{nextState.GetType().Name}' because another transition is active.");
                    return false;
                }

                CancelTokenSource(ref _transitionCts);
            }

            cancellationToken.ThrowIfCancellationRequested();

            int myVersion = ++_transitionVersion;
            _isTransitioning = true;

            CancellationTokenSource localTransitionCts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : new CancellationTokenSource();
            _transitionCts = localTransitionCts;
            CancellationToken transitionToken = localTransitionCts.Token;

            IAsyncState<TContext> previous = CurrentState;

            try
            {
                CancelTokenSource(ref _activeStateCts);

                if (previous != null)
                {
                    await previous.ExitAsync(Context, transitionToken);
                    if (_isDisposed || myVersion != _transitionVersion)
                    {
                        return false;
                    }
                }

                transitionToken.ThrowIfCancellationRequested();

                var newStateCts = new CancellationTokenSource();
                _activeStateCts = newStateCts;
                CurrentState = nextState;
                PreviousState = previous;

                try
                {
                    await nextState.EnterAsync(Context, transitionToken);
                }
                catch
                {
                    if (myVersion == _transitionVersion && ReferenceEquals(CurrentState, nextState))
                    {
                        CancelTokenSource(ref _activeStateCts);
                        CurrentState = null;
                    }

                    throw;
                }

                if (_isDisposed || myVersion != _transitionVersion)
                {
                    return false;
                }

                StateChanged?.Invoke(previous, nextState);
                return true;
            }
            finally
            {
                if (myVersion == _transitionVersion)
                {
                    _isTransitioning = false;
                }

                if (ReferenceEquals(_transitionCts, localTransitionCts))
                {
                    _transitionCts = null;
                }

                localTransitionCts.Dispose();
            }
        }

        public async Task ExitCurrentAsync(CancellationToken cancellationToken = default)
        {
            if (_isDisposed || CurrentState == null)
            {
                return;
            }

            int myVersion = ++_transitionVersion;
            CancelTokenSource(ref _transitionCts);
            CancelTokenSource(ref _activeStateCts);

            IAsyncState<TContext> previous = CurrentState;
            CurrentState = null;
            PreviousState = previous;
            _isTransitioning = true;
            try
            {
                await previous.ExitAsync(Context, cancellationToken);
                if (myVersion == _transitionVersion && !_isDisposed)
                {
                    StateChanged?.Invoke(previous, null);
                }
            }
            finally
            {
                if (myVersion == _transitionVersion)
                {
                    _isTransitioning = false;
                }
            }
        }

        public void Tick(float deltaTime)
        {
            if (_isDisposed || _isTransitioning || CurrentState == null)
            {
                return;
            }

            CurrentState.Tick(Context, deltaTime);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _transitionVersion++;
            _isTransitioning = false;
            CancelTokenSource(ref _transitionCts);
            CancelTokenSource(ref _activeStateCts);
            CurrentState = null;
            PreviousState = null;
        }

        private static void CancelTokenSource(ref CancellationTokenSource cts)
        {
            if (cts == null)
            {
                return;
            }

            CancellationTokenSource local = cts;
            cts = null;
            if (!local.IsCancellationRequested)
            {
                local.Cancel();
            }

            local.Dispose();
        }
    }
}
