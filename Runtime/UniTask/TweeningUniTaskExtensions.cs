#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Tweening;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="TweenHandle"/> and <see cref="TweenService"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class TweeningUniTaskExtensions
    {
        public static UniTask AwaitUniTaskAsync(
            this TweenHandle handle,
            CancellationToken cancellationToken = default)
        {
            return ToUniTask(handle.AwaitAsync(cancellationToken), cancellationToken);
        }

        public static UniTask FadeCanvasGroupUniTaskAsync(
            this TweenService service,
            CanvasGroup canvasGroup,
            float targetAlpha,
            float durationSeconds,
            Ease ease = Ease.OutQuad,
            bool useUnscaledTime = true,
            CancellationToken cancellationToken = default)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            return ToUniTask(
                service.FadeCanvasGroupAsync(canvasGroup, targetAlpha, durationSeconds, ease, useUnscaledTime, cancellationToken),
                cancellationToken);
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
    }
}
#endif
