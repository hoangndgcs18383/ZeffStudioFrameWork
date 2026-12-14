#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.UI;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="UIManager"/>.
    /// Uses callback-based Addressables acquisition to avoid Task allocation during asset loading.
    /// </summary>
    public static class UIUniTaskExtensions
    {
        public static UniTask<UIViewHandle> ShowUniTaskAsync(
            this UIManager uiManager,
            object key,
            UILayer layer = UILayer.Screen,
            object payload = null,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            return ShowUniTaskAsync<IUIView>(uiManager, key, layer, payload, lifetime, cancellationToken);
        }

        public static UniTask<UIViewHandle> ShowUniTaskAsync<TView>(
            this UIManager uiManager,
            object key,
            UILayer layer = UILayer.Screen,
            object payload = null,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default) where TView : class, IUIView
        {
            if (uiManager == null)
            {
                throw new ArgumentNullException(nameof(uiManager));
            }

            var utcs = new UniTaskCompletionSource<UIViewHandle>();
            uiManager.BeginAcquireViewInstance(
                key,
                layer,
                lifetime,
                cancellationToken,
                (cacheKey, view, lease, _) =>
                {
                    if (!(view is TView))
                    {
                        lease.Release();
                        utcs.TrySetException(new InvalidOperationException(
                            $"Prefab '{cacheKey}' view '{view.GetType().Name}' does not implement {typeof(TView).Name}."));
                        return;
                    }

                    Task<UIViewHandle> activateTask =
                        uiManager.ActivateOpenedViewAsync(cacheKey, layer, payload, lifetime, view, lease, cancellationToken);
                    BridgeTaskToUniTask(activateTask, utcs, cancellationToken);
                },
                ex => utcs.TrySetException(ex),
                () => utcs.TrySetCanceled(cancellationToken));

            return utcs.Task;
        }

        private static void BridgeTaskToUniTask<T>(
            Task<T> task,
            UniTaskCompletionSource<T> utcs,
            CancellationToken cancellationToken)
        {
            if (task.IsCompleted)
            {
                Complete(task, utcs, cancellationToken);
                return;
            }

            task.GetAwaiter().OnCompleted(() => Complete(task, utcs, cancellationToken));
        }

        private static void Complete<T>(
            Task<T> task,
            UniTaskCompletionSource<T> utcs,
            CancellationToken cancellationToken)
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
