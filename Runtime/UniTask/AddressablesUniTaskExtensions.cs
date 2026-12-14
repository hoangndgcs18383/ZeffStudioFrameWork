#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Addressables;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// Zero-Task-allocation UniTask extensions for <see cref="AddressablesAssetLoader"/>.
    /// Enabled only when the <c>ZEFF_UNITASK</c> scripting define is active and
    /// <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class AddressablesUniTaskExtensions
    {
        public static UniTask<AssetLease<T>> LoadAssetUniTaskAsync<T>(
            this AddressablesAssetLoader loader,
            object key,
            CancellationToken cancellationToken = default) where T : UnityEngine.Object
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<AssetLease<T>> pending = loader.BeginLoadAsset<T>(key, cancellationToken);
            return ToUniTask(pending, cancellationToken);
        }

        public static UniTask<AssetLoadResult<T>> TryLoadAssetUniTaskAsync<T>(
            this AddressablesAssetLoader loader,
            object key,
            CancellationToken cancellationToken = default) where T : UnityEngine.Object
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<AssetLease<T>> pending = loader.BeginLoadAsset<T>(key, cancellationToken);
            var utcs = new UniTaskCompletionSource<AssetLoadResult<T>>();
            pending.Subscribe(
                lease => utcs.TrySetResult(AssetLoadResult<T>.Success(lease)),
                error => utcs.TrySetResult(AssetLoadResult<T>.Failure(error)),
                () => utcs.TrySetResult(AssetLoadResult<T>.Canceled()));
            return utcs.Task;
        }

        public static UniTask<InstanceLease> InstantiateUniTaskAsync(
            this AddressablesAssetLoader loader,
            object key,
            Transform parent = null,
            bool instantiateInWorldSpace = false,
            CancellationToken cancellationToken = default)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<InstanceLease> pending =
                loader.BeginInstantiate(key, parent, instantiateInWorldSpace, cancellationToken);
            return ToUniTask(pending, cancellationToken);
        }

        public static UniTask<InstanceLease> InstantiateUniTaskAsync(
            this AddressablesAssetLoader loader,
            object key,
            Vector3 position,
            Quaternion rotation,
            Transform parent = null,
            CancellationToken cancellationToken = default)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<InstanceLease> pending =
                loader.BeginInstantiate(key, position, rotation, parent, cancellationToken);
            return ToUniTask(pending, cancellationToken);
        }

        public static UniTask<InstanceLoadResult> TryInstantiateUniTaskAsync(
            this AddressablesAssetLoader loader,
            object key,
            Transform parent = null,
            bool instantiateInWorldSpace = false,
            CancellationToken cancellationToken = default)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<InstanceLease> pending =
                loader.BeginInstantiate(key, parent, instantiateInWorldSpace, cancellationToken);
            var utcs = new UniTaskCompletionSource<InstanceLoadResult>();
            pending.Subscribe(
                lease => utcs.TrySetResult(InstanceLoadResult.Success(lease)),
                error => utcs.TrySetResult(InstanceLoadResult.Failure(error)),
                () => utcs.TrySetResult(InstanceLoadResult.Canceled()));
            return utcs.Task;
        }

        public static UniTask<AssetGroupLease<T>> LoadAssetsByLabelUniTaskAsync<T>(
            this AddressablesAssetLoader loader,
            object labelOrKey,
            CancellationToken cancellationToken = default) where T : UnityEngine.Object
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<AssetGroupLease<T>> pending =
                loader.BeginLoadAssetsByLabel<T>(labelOrKey, cancellationToken);
            return ToUniTask(pending, cancellationToken);
        }

        public static UniTask<long> GetDownloadSizeUniTaskAsync(
            this AddressablesAssetLoader loader,
            object key,
            CancellationToken cancellationToken = default)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<long> pending = loader.BeginGetDownloadSize(key, cancellationToken);
            return ToUniTask(pending, cancellationToken);
        }

        public static UniTask<bool> DownloadDependenciesUniTaskAsync(
            this AddressablesAssetLoader loader,
            object key,
            IProgress<float> progress = null,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            PendingAddressablesOperation<bool> pending =
                loader.BeginDownloadDependencies(key, progress, maxRetries, cancellationToken);
            return ToUniTask(pending, cancellationToken);
        }

        private static UniTask<TResult> ToUniTask<TResult>(
            PendingAddressablesOperation<TResult> pending,
            CancellationToken cancellationToken)
        {
            var utcs = new UniTaskCompletionSource<TResult>();
            pending.Subscribe(
                result => utcs.TrySetResult(result),
                error => utcs.TrySetException(error),
                () => utcs.TrySetCanceled(cancellationToken));
            return utcs.Task;
        }
    }
}
#endif
