#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Data;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="DataRegistry"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class DataUniTaskExtensions
    {
        public static UniTask<IReadOnlyDataTable<TKey, TRow>> LoadScriptableTableUniTaskAsync<TTable, TKey, TRow>(
            this DataRegistry registry,
            object addressableKey,
            CancellationToken cancellationToken = default)
            where TTable : ScriptableDataTable<TKey, TRow>
            where TRow : IDataRow<TKey>
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            return ToUniTask(
                registry.LoadScriptableTableAsync<TTable, TKey, TRow>(addressableKey, cancellationToken),
                cancellationToken);
        }

        public static UniTask<IReadOnlyDataTable<TKey, TRow>> LoadAssetRowsByLabelUniTaskAsync<TKey, TRow>(
            this DataRegistry registry,
            string label,
            IEqualityComparer<TKey> comparer = null,
            CancellationToken cancellationToken = default)
            where TRow : UnityEngine.Object, IDataRow<TKey>
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            return ToUniTask(
                registry.LoadAssetRowsByLabelAsync<TKey, TRow>(label, comparer, cancellationToken),
                cancellationToken);
        }

        public static UniTask<IReadOnlyDataTable<TKey, TRow>> LoadJsonTableUniTaskAsync<TKey, TRow>(
            this DataRegistry registry,
            object addressableKey,
            Func<string, IEnumerable<TRow>> customParser = null,
            string tableName = null,
            IEqualityComparer<TKey> comparer = null,
            CancellationToken cancellationToken = default)
            where TRow : IDataRow<TKey>
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            return ToUniTask(
                registry.LoadJsonTableAsync<TKey, TRow>(addressableKey, customParser, tableName, comparer, cancellationToken),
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
