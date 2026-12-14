using System;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityAddressables = UnityEngine.AddressableAssets.Addressables;

namespace ZeffStudio.Framework.Addressables
{
    /// <summary>
    /// Thin handle wrapper returned by <see cref="IAddressablesBackend"/>.
    /// Exists so unit tests can simulate async completions, failures, and mid-load cancellations
    /// deterministically without depending on Unity's static Addressables runtime.
    /// </summary>
    public interface IAddressablesOperation<T>
    {
        bool IsDone { get; }
        bool IsValid { get; }
        bool Succeeded { get; }
        T Result { get; }
        Exception OperationException { get; }
        void OnCompleted(Action<IAddressablesOperation<T>> callback);
        void Release();
    }

    /// <summary>
    /// Abstraction over Unity's static Addressables entry points for deterministic testing.
    /// Production code uses <see cref="UnityAddressablesBackend"/> by default.
    /// </summary>
    public interface IAddressablesBackend
    {
        bool ValidateKey(object key, out string keyDescription, out string validationError);
        IAddressablesOperation<T> LoadAssetAsync<T>(object key) where T : UnityEngine.Object;
        IAddressablesOperation<GameObject> InstantiateAsync(object key, Transform parent, bool instantiateInWorldSpace);
        IAddressablesOperation<GameObject> InstantiateAsync(object key, Vector3 position, Quaternion rotation, Transform parent);
    }

    public interface IDownloadDependenciesOperation
    {
        float PercentComplete { get; }
        bool IsDone { get; }
        bool IsValid { get; }
        bool Succeeded { get; }
        Exception OperationException { get; }
        void OnCompleted(Action<IDownloadDependenciesOperation> callback);
        void Release();
    }

    /// <summary>
    /// Optional extended backend interface for label batch loading and remote download management.
    /// Kept separate from <see cref="IAddressablesBackend"/> so existing custom backends stay compatible.
    /// </summary>
    public interface IAddressablesExtendedBackend
    {
        IAddressablesOperation<System.Collections.Generic.IList<T>> LoadAssetsAsync<T>(object key) where T : UnityEngine.Object;
        IAddressablesOperation<long> GetDownloadSizeAsync(object key);
        IDownloadDependenciesOperation DownloadDependenciesAsync(object key);
    }

    /// <summary>
    /// Production backend calling Unity Addressables APIs compatible with both 1.21+ and 2.x.
    /// </summary>
    public sealed class UnityAddressablesBackend : IAddressablesBackend, IAddressablesExtendedBackend
    {
        public static readonly UnityAddressablesBackend Instance = new UnityAddressablesBackend();

        public bool ValidateKey(object key, out string keyDescription, out string validationError)
        {
            if (key == null)
            {
                keyDescription = "<null>";
                validationError = "Addressables key cannot be null.";
                return false;
            }

            if (key is string str)
            {
                keyDescription = str;
                if (string.IsNullOrWhiteSpace(str))
                {
                    validationError = "Addressables string key cannot be empty or whitespace.";
                    return false;
                }

                validationError = null;
                return true;
            }

            if (key is AssetReference assetRef)
            {
                keyDescription = string.IsNullOrEmpty(assetRef.AssetGUID)
                    ? "<Unassigned AssetReference>"
                    : $"AssetReference({assetRef.AssetGUID})";

                if (!assetRef.RuntimeKeyIsValid())
                {
                    validationError = $"AssetReference is not assigned or has an invalid RuntimeKey ({keyDescription}).";
                    return false;
                }

                validationError = null;
                return true;
            }

            keyDescription = key.ToString();
            validationError = null;
            return true;
        }

        public IAddressablesOperation<T> LoadAssetAsync<T>(object key) where T : UnityEngine.Object
        {
            // Important: Always go through Addressables.LoadAssetAsync<T>(key) rather than
            // AssetReference.LoadAssetAsync(), because AssetReference caches a single internal
            // handle and breaks when multiple callers load the same reference concurrently.
            AsyncOperationHandle<T> handle = UnityAddressables.LoadAssetAsync<T>(key);
            return new UnityAssetOperation<T>(handle);
        }

        public IAddressablesOperation<GameObject> InstantiateAsync(object key, Transform parent, bool instantiateInWorldSpace)
        {
            AsyncOperationHandle<GameObject> handle = UnityAddressables.InstantiateAsync(key, parent, instantiateInWorldSpace);
            return new UnityInstanceOperation(handle);
        }

        public IAddressablesOperation<GameObject> InstantiateAsync(object key, Vector3 position, Quaternion rotation, Transform parent)
        {
            AsyncOperationHandle<GameObject> handle = UnityAddressables.InstantiateAsync(key, position, rotation, parent);
            return new UnityInstanceOperation(handle);
        }

        public IAddressablesOperation<System.Collections.Generic.IList<T>> LoadAssetsAsync<T>(object key) where T : UnityEngine.Object
        {
            AsyncOperationHandle<System.Collections.Generic.IList<T>> handle =
                UnityAddressables.LoadAssetsAsync<T>(key, callback: null);
            return new UnityAssetOperation<System.Collections.Generic.IList<T>>(handle);
        }

        public IAddressablesOperation<long> GetDownloadSizeAsync(object key)
        {
            AsyncOperationHandle<long> handle = UnityAddressables.GetDownloadSizeAsync(key);
            return new UnityAssetOperation<long>(handle);
        }

        public IDownloadDependenciesOperation DownloadDependenciesAsync(object key)
        {
            AsyncOperationHandle handle = UnityAddressables.DownloadDependenciesAsync(key, autoReleaseHandle: false);
            return new UnityDownloadOperation(handle);
        }

        private sealed class UnityDownloadOperation : IDownloadDependenciesOperation
        {
            private readonly AsyncOperationHandle _handle;
            private bool _released;

            public UnityDownloadOperation(AsyncOperationHandle handle)
            {
                _handle = handle;
            }

            public float PercentComplete => !_handle.IsValid() ? 0f : (_handle.IsDone ? 1f : Mathf.Clamp01(_handle.PercentComplete));
            public bool IsDone => !_handle.IsValid() || _handle.IsDone;
            public bool IsValid => !_released && _handle.IsValid();
            public bool Succeeded => _handle.IsValid() && _handle.Status == AsyncOperationStatus.Succeeded;
            public Exception OperationException => _handle.IsValid() ? _handle.OperationException : null;

            public void OnCompleted(Action<IDownloadDependenciesOperation> callback)
            {
                if (callback == null)
                {
                    return;
                }

                if (IsDone)
                {
                    callback(this);
                    return;
                }

                _handle.Completed += _ => callback(this);
            }

            public void Release()
            {
                if (_released)
                {
                    return;
                }

                _released = true;
                if (_handle.IsValid())
                {
                    UnityAddressables.Release(_handle);
                }
            }
        }

        private sealed class UnityAssetOperation<T> : IAddressablesOperation<T>
        {
            private readonly AsyncOperationHandle<T> _handle;
            private bool _released;

            public UnityAssetOperation(AsyncOperationHandle<T> handle)
            {
                _handle = handle;
            }

            public bool IsDone => !_handle.IsValid() || _handle.IsDone;
            public bool IsValid => !_released && _handle.IsValid();
            public bool Succeeded => _handle.IsValid() && _handle.Status == AsyncOperationStatus.Succeeded;
            public T Result => _handle.IsValid() ? _handle.Result : default;
            public Exception OperationException => _handle.IsValid() ? _handle.OperationException : null;

            public void OnCompleted(Action<IAddressablesOperation<T>> callback)
            {
                if (callback == null)
                {
                    return;
                }

                if (IsDone)
                {
                    callback(this);
                    return;
                }

                _handle.Completed += _ => callback(this);
            }

            public void Release()
            {
                if (_released)
                {
                    return;
                }

                _released = true;
                if (_handle.IsValid())
                {
                    UnityAddressables.Release(_handle);
                }
            }
        }

        private sealed class UnityInstanceOperation : IAddressablesOperation<GameObject>
        {
            private readonly AsyncOperationHandle<GameObject> _handle;
            private bool _released;

            public UnityInstanceOperation(AsyncOperationHandle<GameObject> handle)
            {
                _handle = handle;
            }

            public bool IsDone => !_handle.IsValid() || _handle.IsDone;
            public bool IsValid => !_released && _handle.IsValid();
            public bool Succeeded => _handle.IsValid() && _handle.Status == AsyncOperationStatus.Succeeded;
            public GameObject Result => _handle.IsValid() ? _handle.Result : null;
            public Exception OperationException => _handle.IsValid() ? _handle.OperationException : null;

            public void OnCompleted(Action<IAddressablesOperation<GameObject>> callback)
            {
                if (callback == null)
                {
                    return;
                }

                if (IsDone)
                {
                    callback(this);
                    return;
                }

                _handle.Completed += _ => callback(this);
            }

            public void Release()
            {
                if (_released)
                {
                    return;
                }

                _released = true;
                if (_handle.IsValid())
                {
                    // ReleaseInstance handles destroying the GameObject (if still alive)
                    // and releasing the underlying AsyncOperationHandle safely.
                    UnityAddressables.ReleaseInstance(_handle);
                }
            }
        }
    }
}
