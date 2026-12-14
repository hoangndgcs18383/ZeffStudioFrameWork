#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.Localization;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="LocalizationService"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class LocalizationUniTaskExtensions
    {
        public static UniTask<IReadOnlyLocalizationTable> LoadScriptableLocaleUniTaskAsync(
            this LocalizationService service,
            object addressableKey,
            bool asFallback = false,
            CancellationToken cancellationToken = default)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            return ToUniTask(
                service.LoadScriptableLocaleAsync(addressableKey, asFallback, cancellationToken),
                cancellationToken);
        }

        public static UniTask<IReadOnlyLocalizationTable> LoadJsonLocaleUniTaskAsync(
            this LocalizationService service,
            string localeCode,
            object addressableKey,
            Func<string, IEnumerable<LocalizationEntry>> customParser = null,
            bool asFallback = false,
            CancellationToken cancellationToken = default)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            return ToUniTask(
                service.LoadJsonLocaleAsync(localeCode, addressableKey, customParser, asFallback, cancellationToken),
                cancellationToken);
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
