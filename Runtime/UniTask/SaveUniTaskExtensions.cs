#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.Save;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// Zero-Task-allocation UniTask extensions for <see cref="SaveService"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class SaveUniTaskExtensions
    {
        public static UniTask<bool> SaveUniTaskAsync<T>(
            this SaveService saveService,
            string slotKey,
            T data,
            int schemaVersion = 1,
            bool prettyPrint = false,
            CancellationToken cancellationToken = default)
        {
            if (saveService == null)
            {
                throw new ArgumentNullException(nameof(saveService));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                var canceled = new UniTaskCompletionSource<bool>();
                canceled.TrySetCanceled(cancellationToken);
                return canceled.Task;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            var immediate = new UniTaskCompletionSource<bool>();
            immediate.TrySetResult(saveService.Save(slotKey, data, schemaVersion, prettyPrint));
            return immediate.Task;
#else
            var utcs = new UniTaskCompletionSource<bool>();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    utcs.TrySetCanceled(cancellationToken);
                    return;
                }

                try
                {
                    utcs.TrySetResult(saveService.Save(slotKey, data, schemaVersion, prettyPrint));
                }
                catch (Exception ex)
                {
                    utcs.TrySetException(ex);
                }
            });
            return utcs.Task;
#endif
        }

        public static UniTask<SaveLoadResult<T>> LoadUniTaskAsync<T>(
            this SaveService saveService,
            string slotKey,
            int targetSchemaVersion = 1,
            Func<T> defaultFactory = null,
            bool persistIfMigrated = false,
            CancellationToken cancellationToken = default)
        {
            if (saveService == null)
            {
                throw new ArgumentNullException(nameof(saveService));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                var canceled = new UniTaskCompletionSource<SaveLoadResult<T>>();
                canceled.TrySetCanceled(cancellationToken);
                return canceled.Task;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            var immediate = new UniTaskCompletionSource<SaveLoadResult<T>>();
            immediate.TrySetResult(saveService.Load(slotKey, targetSchemaVersion, defaultFactory, persistIfMigrated));
            return immediate.Task;
#else
            var utcs = new UniTaskCompletionSource<SaveLoadResult<T>>();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    utcs.TrySetCanceled(cancellationToken);
                    return;
                }

                try
                {
                    utcs.TrySetResult(saveService.Load(slotKey, targetSchemaVersion, defaultFactory, persistIfMigrated));
                }
                catch (Exception ex)
                {
                    utcs.TrySetException(ex);
                }
            });
            return utcs.Task;
#endif
        }
    }
}
#endif
