#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="AddressablesPrefabPool{T}"/>.
    /// Shares the exact same prefab loading &amp; lifetime state machine as the Task API.
    /// </summary>
    public static class PoolUniTaskExtensions
    {
        public static UniTask EnsurePrefabLoadedUniTaskAsync<T>(
            this AddressablesPrefabPool<T> pool,
            CancellationToken cancellationToken = default) where T : class
        {
            if (pool == null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            var utcs = new UniTaskCompletionSource();
            pool.BeginEnsurePrefabLoaded(
                cancellationToken,
                onLoaded: () => utcs.TrySetResult(),
                onFailed: ex => utcs.TrySetException(ex),
                onCanceled: () => utcs.TrySetCanceled(cancellationToken));
            return utcs.Task;
        }

        public static async UniTask PrewarmUniTaskAsync<T>(
            this AddressablesPrefabPool<T> pool,
            int count,
            CancellationToken cancellationToken = default) where T : class
        {
            await pool.EnsurePrefabLoadedUniTaskAsync(cancellationToken);
            pool.PrewarmLoaded(count);
        }

        public static async UniTask<T> RentUniTaskAsync<T>(
            this AddressablesPrefabPool<T> pool,
            Transform parent = null,
            CancellationToken cancellationToken = default) where T : class
        {
            await pool.EnsurePrefabLoadedUniTaskAsync(cancellationToken);
            return pool.Rent(parent);
        }

        public static async UniTask<T> RentUniTaskAsync<T>(
            this AddressablesPrefabPool<T> pool,
            Vector3 position,
            Quaternion rotation,
            Transform parent = null,
            CancellationToken cancellationToken = default) where T : class
        {
            await pool.EnsurePrefabLoadedUniTaskAsync(cancellationToken);
            return pool.Rent(position, rotation, parent);
        }
    }
}
#endif
