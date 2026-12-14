#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.StateMachine;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="AsyncStateMachine{TContext}"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class StateMachineUniTaskExtensions
    {
        public static UniTask<bool> ChangeStateUniTaskAsync<TContext>(
            this AsyncStateMachine<TContext> machine,
            IAsyncState<TContext> nextState,
            StateTransitionPolicy policy = StateTransitionPolicy.RejectIfTransitioning,
            CancellationToken cancellationToken = default)
        {
            if (machine == null)
            {
                throw new ArgumentNullException(nameof(machine));
            }

            Task<bool> task = machine.ChangeStateAsync(nextState, policy, cancellationToken);
            var utcs = new UniTaskCompletionSource<bool>();
            if (task.IsCompleted)
            {
                Resolve(task, utcs, cancellationToken);
                return utcs.Task;
            }

            task.GetAwaiter().OnCompleted(() => Resolve(task, utcs, cancellationToken));
            return utcs.Task;
        }

        private static void Resolve(Task<bool> task, UniTaskCompletionSource<bool> utcs, CancellationToken ct)
        {
            if (task.IsCanceled)
            {
                utcs.TrySetCanceled(ct);
            }
            else if (task.IsFaulted)
            {
                Exception ex = task.Exception?.InnerExceptions.Count == 1
                    ? task.Exception.InnerException
                    : task.Exception;
                utcs.TrySetException(ex);
            }
            else
            {
                utcs.TrySetResult(task.Result);
            }
        }
    }
}
#endif
