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

        public static UniTask<TResult> ShowDialogUniTaskAsync<TResult>(
            this UIManager uiManager,
            object key,
            object payload = null,
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            if (uiManager == null)
            {
                throw new ArgumentNullException(nameof(uiManager));
            }

            var utcs = new UniTaskCompletionSource<TResult>();
            BridgeTaskToUniTask(
                uiManager.ShowDialogAsync<TResult>(key, payload, layer, lifetime, cancellationToken),
                utcs,
                cancellationToken);
            return utcs.Task;
        }

        public static UniTask<TResult> ShowDialogUniTaskAsync<TDialogView, TResult>(
            this UIManager uiManager,
            object key,
            object payload = null,
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
            where TDialogView : class, IUIDialogView<TResult>
        {
            if (uiManager == null)
            {
                throw new ArgumentNullException(nameof(uiManager));
            }

            var utcs = new UniTaskCompletionSource<TResult>();
            BridgeTaskToUniTask(
                uiManager.ShowDialogAsync<TDialogView, TResult>(key, payload, layer, lifetime, cancellationToken),
                utcs,
                cancellationToken);
            return utcs.Task;
        }

        public static UniTask<DialogChoice> ConfirmUniTaskAsync(
            this UIManager uiManager,
            object key,
            ConfirmDialogPayload payload,
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            if (uiManager == null)
            {
                throw new ArgumentNullException(nameof(uiManager));
            }

            var utcs = new UniTaskCompletionSource<DialogChoice>();
            BridgeTaskToUniTask(
                uiManager.ConfirmAsync(key, payload, layer, lifetime, cancellationToken),
                utcs,
                cancellationToken);
            return utcs.Task;
        }

        public static UniTask<DialogChoice> ConfirmUniTaskAsync(
            this UIManager uiManager,
            object key,
            string title,
            string message,
            string confirmText = "Đồng ý",
            string cancelText = "Hủy",
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            if (uiManager == null)
            {
                throw new ArgumentNullException(nameof(uiManager));
            }

            var utcs = new UniTaskCompletionSource<DialogChoice>();
            BridgeTaskToUniTask(
                uiManager.ConfirmAsync(key, title, message, confirmText, cancelText, layer, lifetime, cancellationToken),
                utcs,
                cancellationToken);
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
