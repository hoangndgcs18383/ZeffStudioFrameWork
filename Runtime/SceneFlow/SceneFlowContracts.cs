using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityAddressables = UnityEngine.AddressableAssets.Addressables;

namespace ZeffStudio.Framework.SceneFlow
{
    public enum SceneLoadBackend
    {
        SceneManager = 0,
        Addressables = 1
    }

    public readonly struct SceneLoadRequest
    {
        public object Key { get; }
        public string KeyDescription { get; }
        public SceneLoadBackend Backend { get; }
        public LoadSceneMode LoadMode { get; }
        public bool SetActiveOnLoad { get; }

        public SceneLoadRequest(
            object key,
            SceneLoadBackend backend,
            LoadSceneMode loadMode = LoadSceneMode.Single,
            bool setActiveOnLoad = true,
            string keyDescription = null)
        {
            Key = key;
            Backend = backend;
            LoadMode = loadMode;
            SetActiveOnLoad = setActiveOnLoad;
            KeyDescription = keyDescription ?? DescribeKey(key);
        }

        public static SceneLoadRequest FromBuildSettings(
            string sceneName,
            LoadSceneMode loadMode = LoadSceneMode.Single,
            bool setActiveOnLoad = true)
        {
            return new SceneLoadRequest(sceneName, SceneLoadBackend.SceneManager, loadMode, setActiveOnLoad, sceneName);
        }

        public static SceneLoadRequest FromAddressables(
            object key,
            LoadSceneMode loadMode = LoadSceneMode.Single,
            bool setActiveOnLoad = true)
        {
            return new SceneLoadRequest(key, SceneLoadBackend.Addressables, loadMode, setActiveOnLoad);
        }

        private static string DescribeKey(object key)
        {
            if (key == null)
            {
                return "<null>";
            }

            if (key is AssetReference assetRef)
            {
                return string.IsNullOrEmpty(assetRef.AssetGUID)
                    ? "<Unassigned AssetReference>"
                    : $"AssetReference({assetRef.AssetGUID})";
            }

            return key.ToString();
        }
    }

    /// <summary>
    /// Optional visual transition hook (e.g. fade-to-black + loading bar) around scene loads.
    /// </summary>
    public interface ISceneTransition
    {
        Task BeginTransitionAsync(CancellationToken cancellationToken);
        void ReportProgress(float progress01);
        Task EndTransitionAsync(CancellationToken cancellationToken);
    }

    public interface ISceneLoadHandle
    {
        float Progress { get; }
        bool IsDone { get; }
        bool Succeeded { get; }
        Scene LoadedScene { get; }
        Exception Exception { get; }
        void OnCompleted(Action<ISceneLoadHandle> callback);
        void Release();
    }

    public interface ISceneUnloadHandle
    {
        bool IsDone { get; }
        bool Succeeded { get; }
        Exception Exception { get; }
        void OnCompleted(Action<ISceneUnloadHandle> callback);
    }

    /// <summary>
    /// Abstraction over Unity's static <see cref="SceneManager"/> and <c>Addressables.LoadSceneAsync</c>
    /// APIs so scene transition ordering and cancellation cleanup can be tested deterministically.
    /// </summary>
    public interface ISceneBackend
    {
        ISceneLoadHandle LoadSceneAsync(SceneLoadRequest request);
        ISceneUnloadHandle UnloadSceneAsync(ISceneLoadHandle loadedHandle, Scene scene, SceneLoadBackend backend);
        bool SetActiveScene(Scene scene);
        Scene GetActiveScene();
    }

    public sealed class UnitySceneBackend : ISceneBackend
    {
        public static readonly UnitySceneBackend Instance = new UnitySceneBackend();

        public ISceneLoadHandle LoadSceneAsync(SceneLoadRequest request)
        {
            if (request.Backend == SceneLoadBackend.Addressables)
            {
                AsyncOperationHandle<SceneInstance> handle =
                    UnityAddressables.LoadSceneAsync(request.Key, request.LoadMode, activateOnLoad: true);
                return new AddressablesSceneLoadHandle(handle);
            }

            string sceneName = request.Key as string;
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                throw new ArgumentException("SceneManager backend requires a non-empty string scene name.");
            }

            AsyncOperation op = SceneManager.LoadSceneAsync(sceneName, request.LoadMode);
            if (op == null)
            {
                throw new InvalidOperationException($"SceneManager.LoadSceneAsync returned null for scene '{sceneName}'. Ensure it is added to Build Settings.");
            }

            return new BuildSettingsSceneLoadHandle(op, sceneName);
        }

        public ISceneUnloadHandle UnloadSceneAsync(ISceneLoadHandle loadedHandle, Scene scene, SceneLoadBackend backend)
        {
            if (backend == SceneLoadBackend.Addressables && loadedHandle is AddressablesSceneLoadHandle addrHandle)
            {
                return addrHandle.Unload();
            }

            if (!scene.IsValid())
            {
                return ImmediateUnloadHandle.Completed;
            }

            AsyncOperation op = SceneManager.UnloadSceneAsync(scene);
            if (op == null)
            {
                return ImmediateUnloadHandle.Completed;
            }

            return new AsyncOperationUnloadHandle(op);
        }

        public bool SetActiveScene(Scene scene)
        {
            return scene.IsValid() && SceneManager.SetActiveScene(scene);
        }

        public Scene GetActiveScene()
        {
            return SceneManager.GetActiveScene();
        }

        private sealed class BuildSettingsSceneLoadHandle : ISceneLoadHandle
        {
            private readonly AsyncOperation _op;
            private readonly string _sceneName;

            public float Progress => _op.isDone ? 1f : Mathf.Clamp01(_op.progress / 0.9f);
            public bool IsDone => _op.isDone;
            public bool Succeeded => _op.isDone && LoadedScene.IsValid();
            public Scene LoadedScene => SceneManager.GetSceneByName(_sceneName);
            public Exception Exception => Succeeded ? null : new InvalidOperationException($"Failed to load scene '{_sceneName}'.");

            public BuildSettingsSceneLoadHandle(AsyncOperation op, string sceneName)
            {
                _op = op;
                _sceneName = sceneName;
            }

            public void OnCompleted(Action<ISceneLoadHandle> callback)
            {
                if (callback == null)
                {
                    return;
                }

                if (_op.isDone)
                {
                    callback(this);
                    return;
                }

                _op.completed += _ => callback(this);
            }

            public void Release()
            {
                // Build Settings scenes have no separate Addressables handle to release.
            }
        }

        private sealed class AddressablesSceneLoadHandle : ISceneLoadHandle
        {
            private readonly AsyncOperationHandle<SceneInstance> _handle;
            private bool _released;

            public float Progress => !_handle.IsValid() ? 0f : (_handle.IsDone ? 1f : Mathf.Clamp01(_handle.PercentComplete));
            public bool IsDone => !_handle.IsValid() || _handle.IsDone;
            public bool Succeeded => _handle.IsValid() && _handle.Status == AsyncOperationStatus.Succeeded;
            public Scene LoadedScene => Succeeded ? _handle.Result.Scene : default;
            public Exception Exception => _handle.IsValid() ? _handle.OperationException : null;

            public AddressablesSceneLoadHandle(AsyncOperationHandle<SceneInstance> handle)
            {
                _handle = handle;
            }

            public void OnCompleted(Action<ISceneLoadHandle> callback)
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

            public ISceneUnloadHandle Unload()
            {
                if (_released || !_handle.IsValid())
                {
                    return ImmediateUnloadHandle.Completed;
                }

                _released = true;
                AsyncOperationHandle<SceneInstance> unloadHandle = UnityAddressables.UnloadSceneAsync(_handle, autoReleaseHandle: true);
                return new AddressablesUnloadHandle(unloadHandle);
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

        private sealed class AsyncOperationUnloadHandle : ISceneUnloadHandle
        {
            private readonly AsyncOperation _op;
            public bool IsDone => _op.isDone;
            public bool Succeeded => _op.isDone;
            public Exception Exception => null;

            public AsyncOperationUnloadHandle(AsyncOperation op)
            {
                _op = op;
            }

            public void OnCompleted(Action<ISceneUnloadHandle> callback)
            {
                if (callback == null)
                {
                    return;
                }

                if (_op.isDone)
                {
                    callback(this);
                    return;
                }

                _op.completed += _ => callback(this);
            }
        }

        private sealed class AddressablesUnloadHandle : ISceneUnloadHandle
        {
            private readonly AsyncOperationHandle<SceneInstance> _handle;
            public bool IsDone => !_handle.IsValid() || _handle.IsDone;
            public bool Succeeded => !_handle.IsValid() || _handle.Status == AsyncOperationStatus.Succeeded;
            public Exception Exception => _handle.IsValid() ? _handle.OperationException : null;

            public AddressablesUnloadHandle(AsyncOperationHandle<SceneInstance> handle)
            {
                _handle = handle;
            }

            public void OnCompleted(Action<ISceneUnloadHandle> callback)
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
        }

        private sealed class ImmediateUnloadHandle : ISceneUnloadHandle
        {
            public static readonly ImmediateUnloadHandle Completed = new ImmediateUnloadHandle();
            public bool IsDone => true;
            public bool Succeeded => true;
            public Exception Exception => null;

            public void OnCompleted(Action<ISceneUnloadHandle> callback)
            {
                callback?.Invoke(this);
            }
        }
    }
}
