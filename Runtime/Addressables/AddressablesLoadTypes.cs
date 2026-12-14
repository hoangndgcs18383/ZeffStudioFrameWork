using System;

namespace ZeffStudio.Framework.Addressables
{
    /// <summary>
    /// Exception thrown when an Addressables load or instantiate operation fails.
    /// </summary>
    public sealed class AddressablesLoadException : Exception
    {
        public string KeyDescription { get; }

        public AddressablesLoadException(string keyDescription, string message, Exception innerException = null)
            : base(message, innerException)
        {
            KeyDescription = keyDescription ?? "<null>";
        }
    }

    /// <summary>
    /// Non-throwing outcome returned by <c>TryLoadAssetAsync</c> / <c>TryLoadAssetUniTaskAsync</c>.
    /// When <see cref="Succeeded"/> is true, the caller owns <see cref="Lease"/> and must release it.
    /// </summary>
    public readonly struct AssetLoadResult<T> where T : UnityEngine.Object
    {
        public bool Succeeded { get; }
        public bool IsCanceled { get; }
        public AssetLease<T> Lease { get; }
        public Exception Error { get; }

        public AssetLoadResult(bool succeeded, bool isCanceled, AssetLease<T> lease, Exception error)
        {
            Succeeded = succeeded;
            IsCanceled = isCanceled;
            Lease = lease;
            Error = error;
        }

        public static AssetLoadResult<T> Success(AssetLease<T> lease)
            => new AssetLoadResult<T>(true, false, lease, null);

        public static AssetLoadResult<T> Canceled()
            => new AssetLoadResult<T>(false, true, null, null);

        public static AssetLoadResult<T> Failure(Exception error)
            => new AssetLoadResult<T>(false, false, null, error);
    }

    /// <summary>
    /// Non-throwing outcome returned by <c>TryInstantiateAsync</c> / <c>TryInstantiateUniTaskAsync</c>.
    /// When <see cref="Succeeded"/> is true, the caller owns <see cref="Lease"/> and must release it.
    /// </summary>
    public readonly struct InstanceLoadResult
    {
        public bool Succeeded { get; }
        public bool IsCanceled { get; }
        public InstanceLease Lease { get; }
        public Exception Error { get; }

        public InstanceLoadResult(bool succeeded, bool isCanceled, InstanceLease lease, Exception error)
        {
            Succeeded = succeeded;
            IsCanceled = isCanceled;
            Lease = lease;
            Error = error;
        }

        public static InstanceLoadResult Success(InstanceLease lease)
            => new InstanceLoadResult(true, false, lease, null);

        public static InstanceLoadResult Canceled()
            => new InstanceLoadResult(false, true, null, null);

        public static InstanceLoadResult Failure(Exception error)
            => new InstanceLoadResult(false, false, null, error);
    }
}
