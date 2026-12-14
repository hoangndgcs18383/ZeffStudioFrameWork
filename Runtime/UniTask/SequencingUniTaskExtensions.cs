#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.Sequencing;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="AsyncSequenceBuilder"/>, <see cref="IAsyncStep"/>, and <see cref="AsyncCommandQueue"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class SequencingUniTaskExtensions
    {
        public static AsyncSequenceBuilder ThenUniTask(
            this AsyncSequenceBuilder builder,
            string name,
            Func<CancellationToken, UniTask> action,
            Func<CancellationToken, UniTask> compensate = null)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            return builder.Then(
                name,
                ct => RunUniTask(action, ct),
                compensate != null ? (Func<CancellationToken, Task>)(ct => RunUniTask(compensate, ct)) : null);
        }

        public static UniTask ExecuteUniTaskAsync(
            this AsyncSequenceBuilder builder,
            CancellationToken cancellationToken = default,
            IProgress<float> progress = null)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return ToUniTask(builder.ExecuteAsync(cancellationToken, progress), cancellationToken);
        }

        public static UniTask<SequenceExecutionResult> TryExecuteUniTaskAsync(
            this AsyncSequenceBuilder builder,
            SequenceFailurePolicy policy = SequenceFailurePolicy.Abort,
            bool compensateOnFailure = true,
            IProgress<float> progress = null,
            CancellationToken cancellationToken = default)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return ToUniTask(
                builder.TryExecuteAsync(policy, compensateOnFailure, progress, cancellationToken),
                cancellationToken);
        }

        public static UniTask ExecuteUniTaskAsync(
            this IAsyncStep step,
            CancellationToken cancellationToken = default)
        {
            if (step == null)
            {
                throw new ArgumentNullException(nameof(step));
            }

            return ToUniTask(step.ExecuteAsync(cancellationToken), cancellationToken);
        }

        public static UniTask EnqueueUniTaskAsync(
            this AsyncCommandQueue queue,
            IAsyncStep step,
            CancellationToken cancellationToken = default)
        {
            if (queue == null)
            {
                throw new ArgumentNullException(nameof(queue));
            }

            return ToUniTask(queue.EnqueueAsync(step, cancellationToken), cancellationToken);
        }

        public static UniTask EnqueueDelayUniTaskAsync(
            this AsyncCommandQueue queue,
            float seconds,
            bool useUnscaledTime = false,
            CancellationToken cancellationToken = default)
        {
            if (queue == null)
            {
                throw new ArgumentNullException(nameof(queue));
            }

            return ToUniTask(queue.EnqueueDelayAsync(seconds, useUnscaledTime, cancellationToken), cancellationToken);
        }

        public static UniTask EnqueueUniTaskAsync(
            this AsyncCommandQueue queue,
            string name,
            Func<CancellationToken, UniTask> action,
            CancellationToken cancellationToken = default)
        {
            if (queue == null)
            {
                throw new ArgumentNullException(nameof(queue));
            }

            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            return ToUniTask(queue.EnqueueAsync(name, ct => RunUniTask(action, ct), cancellationToken), cancellationToken);
        }

        public static UniTask<TResult> EnqueueUniTaskAsync<TResult>(
            this AsyncCommandQueue queue,
            string name,
            Func<CancellationToken, UniTask<TResult>> func,
            CancellationToken cancellationToken = default)
        {
            if (queue == null)
            {
                throw new ArgumentNullException(nameof(queue));
            }

            if (func == null)
            {
                throw new ArgumentNullException(nameof(func));
            }

            return ToUniTask(queue.EnqueueAsync(name, ct => RunUniTask(func, ct), cancellationToken), cancellationToken);
        }

        private static async Task RunUniTask(Func<CancellationToken, UniTask> fn, CancellationToken ct)
        {
            await fn(ct);
        }

        private static async Task<TResult> RunUniTask<TResult>(Func<CancellationToken, UniTask<TResult>> fn, CancellationToken ct)
        {
            return await fn(ct);
        }

        private static UniTask ToUniTask(Task task, CancellationToken cancellationToken)
        {
            var utcs = new UniTaskCompletionSource();
            if (task.IsCompleted)
            {
                Resolve(task, utcs, cancellationToken);
                return utcs.Task;
            }

            task.GetAwaiter().OnCompleted(() => Resolve(task, utcs, cancellationToken));
            return utcs.Task;
        }

        private static UniTask<T> ToUniTask<T>(Task<T> task, CancellationToken cancellationToken)
        {
            var utcs = new UniTaskCompletionSource<T>();
            if (task.IsCompleted)
            {
                Resolve(task, utcs, cancellationToken);
                return utcs.Task;
            }

            task.GetAwaiter().OnCompleted(() => Resolve(task, utcs, cancellationToken));
            return utcs.Task;
        }

        private static void Resolve(Task task, UniTaskCompletionSource utcs, CancellationToken cancellationToken)
        {
            if (task.IsCanceled)
            {
                utcs.TrySetCanceled(cancellationToken);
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
                utcs.TrySetResult();
            }
        }

        private static void Resolve<T>(Task<T> task, UniTaskCompletionSource<T> utcs, CancellationToken cancellationToken)
        {
            if (task.IsCanceled)
            {
                utcs.TrySetCanceled(cancellationToken);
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
