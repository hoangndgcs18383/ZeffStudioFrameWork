#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.Analytics;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="AnalyticsService"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is unset.
    /// </summary>
    public static class AnalyticsUniTaskExtensions
    {
        public static UniTask<int> FlushUniTaskAsync(
            this AnalyticsService analytics,
            CancellationToken cancellationToken = default)
        {
            if (analytics == null)
            {
                throw new ArgumentNullException(nameof(analytics));
            }

            System.Threading.Tasks.Task<int> task = analytics.FlushAsync(cancellationToken);
            var utcs = new UniTaskCompletionSource<int>();
            if (task.IsCompleted)
            {
                Resolve(task, utcs, cancellationToken);
                return utcs.Task;
            }

            task.GetAwaiter().OnCompleted(() => Resolve(task, utcs, cancellationToken));
            return utcs.Task;
        }

        private static void Resolve(System.Threading.Tasks.Task<int> task, UniTaskCompletionSource<int> utcs, CancellationToken cancellationToken)
        {
            if (task.IsCanceled)
            {
                utcs.TrySetCanceled(cancellationToken);
            }
            else if (task.IsFaulted)
            {
                utcs.TrySetException(task.Exception != null ? task.Exception.GetBaseException() : new InvalidOperationException("Analytics flush failed."));
            }
            else
            {
                utcs.TrySetResult(task.Result);
            }
        }
    }
}
#endif
