using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Tests
{
    public static class TestAssetFactory
    {
        public static AudioClip CreateAudioClip(string name)
        {
            return AudioClip.Create(name, 1, 1, 44100, false);
        }
    }

    /// <summary>
    /// Deterministic test double for <see cref="IAddressablesOperation{T}"/>.
    /// Allows tests to trigger completion, failure, and verify exact release counts.
    /// </summary>
    public sealed class FakeAddressablesOperation<T> : IAddressablesOperation<T>
    {
        private readonly List<Action<IAddressablesOperation<T>>> _callbacks = new List<Action<IAddressablesOperation<T>>>();
        private readonly Action _onReleased;

        public object Key { get; }
        public bool IsDone { get; private set; }
        public bool IsValid { get; private set; } = true;
        public bool Succeeded { get; private set; }
        public T Result { get; private set; }
        public Exception OperationException { get; private set; }
        public int ReleaseCallCount { get; private set; }

        public FakeAddressablesOperation(object key, Action onReleased = null)
        {
            Key = key;
            _onReleased = onReleased;
        }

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

            _callbacks.Add(callback);
        }

        public void CompleteSuccess(T result)
        {
            if (IsDone)
            {
                return;
            }

            IsDone = true;
            Succeeded = true;
            Result = result;
            FlushCallbacks();
        }

        public void CompleteFailure(Exception error = null)
        {
            if (IsDone)
            {
                return;
            }

            IsDone = true;
            Succeeded = false;
            OperationException = error ?? new InvalidOperationException($"Simulated load failure for '{Key}'.");
            FlushCallbacks();
        }

        public void Release()
        {
            ReleaseCallCount++;
            IsValid = false;
            _onReleased?.Invoke();
        }

        private void FlushCallbacks()
        {
            var snapshot = new List<Action<IAddressablesOperation<T>>>(_callbacks);
            _callbacks.Clear();
            for (int i = 0; i < snapshot.Count; i++)
            {
                snapshot[i](this);
            }
        }
    }

    public sealed class FakeDownloadDependenciesOperation : IDownloadDependenciesOperation
    {
        private readonly List<Action<IDownloadDependenciesOperation>> _callbacks = new List<Action<IDownloadDependenciesOperation>>();
        private readonly Action _onReleased;

        public object Key { get; }
        public float PercentComplete { get; set; }
        public bool IsDone { get; private set; }
        public bool IsValid { get; private set; } = true;
        public bool Succeeded { get; private set; }
        public Exception OperationException { get; private set; }
        public int ReleaseCallCount { get; private set; }

        public FakeDownloadDependenciesOperation(object key, Action onReleased = null)
        {
            Key = key;
            _onReleased = onReleased;
        }

        public void OnCompleted(Action<IDownloadDependenciesOperation> callback)
        {
            if (callback == null) return;
            if (IsDone) callback(this);
            else _callbacks.Add(callback);
        }

        public void CompleteSuccess()
        {
            if (IsDone) return;
            IsDone = true;
            Succeeded = true;
            PercentComplete = 1f;
            Flush();
        }

        public void CompleteFailure(Exception error = null)
        {
            if (IsDone) return;
            IsDone = true;
            Succeeded = false;
            OperationException = error ?? new InvalidOperationException($"Simulated download error for '{Key}'.");
            Flush();
        }

        public void Release()
        {
            ReleaseCallCount++;
            IsValid = false;
            _onReleased?.Invoke();
        }

        private void Flush()
        {
            var snap = new List<Action<IDownloadDependenciesOperation>>(_callbacks);
            _callbacks.Clear();
            for (int i = 0; i < snap.Count; i++) snap[i](this);
        }
    }

    /// <summary>
    /// Deterministic <see cref="IAddressablesBackend"/> that tracks reference counts per key
    /// and lets tests control async timing explicitly.
    /// </summary>
    public sealed class FakeAddressablesBackend : IAddressablesBackend, IAddressablesExtendedBackend
    {
        private readonly Dictionary<object, int> _refCounts = new Dictionary<object, int>();
        public readonly List<object> CreatedOperations = new List<object>();
        public readonly List<FakeDownloadDependenciesOperation> DownloadOperations = new List<FakeDownloadDependenciesOperation>();
        public Action<object> OnKeyReleasedEvent;
        public Func<object, object> SyncResultProvider;

        public int GetActiveRefCount(object key)
        {
            return _refCounts.TryGetValue(key, out int count) ? count : 0;
        }

        public bool ValidateKey(object key, out string keyDescription, out string validationError)
        {
            if (key == null)
            {
                keyDescription = "<null>";
                validationError = "Key cannot be null.";
                return false;
            }

            if (key is string str && string.IsNullOrWhiteSpace(str))
            {
                keyDescription = str;
                validationError = "Key cannot be empty.";
                return false;
            }

            keyDescription = key.ToString();
            validationError = null;
            return true;
        }

        public IAddressablesOperation<T> LoadAssetAsync<T>(object key) where T : UnityEngine.Object
        {
            IncrementRef(key);
            var op = new FakeAddressablesOperation<T>(key, () => DecrementRef(key));
            CreatedOperations.Add(op);

            if (SyncResultProvider != null)
            {
                object provided = SyncResultProvider(key);
                if (provided is Exception ex)
                {
                    op.CompleteFailure(ex);
                }
                else
                {
                    op.CompleteSuccess(provided as T);
                }
            }

            return op;
        }

        public IAddressablesOperation<IList<T>> LoadAssetsAsync<T>(object key) where T : UnityEngine.Object
        {
            IncrementRef(key);
            var op = new FakeAddressablesOperation<IList<T>>(key, () => DecrementRef(key));
            CreatedOperations.Add(op);
            return op;
        }

        public IAddressablesOperation<long> GetDownloadSizeAsync(object key)
        {
            var op = new FakeAddressablesOperation<long>(key);
            CreatedOperations.Add(op);
            return op;
        }

        public IDownloadDependenciesOperation DownloadDependenciesAsync(object key)
        {
            var op = new FakeDownloadDependenciesOperation(key);
            DownloadOperations.Add(op);
            return op;
        }

        public IAddressablesOperation<GameObject> InstantiateAsync(object key, Transform parent, bool instantiateInWorldSpace)
        {
            return LoadAssetAsync<GameObject>(key);
        }

        public IAddressablesOperation<GameObject> InstantiateAsync(object key, Vector3 position, Quaternion rotation, Transform parent)
        {
            return LoadAssetAsync<GameObject>(key);
        }

        public FakeAddressablesOperation<T> LastOperation<T>()
        {
            for (int i = CreatedOperations.Count - 1; i >= 0; i--)
            {
                if (CreatedOperations[i] is FakeAddressablesOperation<T> typed)
                {
                    return typed;
                }
            }

            return null;
        }

        private void IncrementRef(object key)
        {
            _refCounts.TryGetValue(key, out int current);
            _refCounts[key] = current + 1;
        }

        private void DecrementRef(object key)
        {
            if (_refCounts.TryGetValue(key, out int current) && current > 0)
            {
                _refCounts[key] = current - 1;
            }

            OnKeyReleasedEvent?.Invoke(key);
        }
    }

    public sealed class RecordingLogSink : IFrameworkLogSink
    {
        public readonly List<(FrameworkLogLevel Level, string Module, string Message)> Entries
            = new List<(FrameworkLogLevel, string, string)>();

        public void Log(FrameworkLogLevel level, string module, string message, UnityEngine.Object context)
        {
            Entries.Add((level, module, message));
        }
    }

    public sealed class FakeAudioMixerSink : IAudioMixerSink
    {
        public readonly Dictionary<string, float> Values = new Dictionary<string, float>();

        public bool SetFloat(string parameterName, float valueDb)
        {
            Values[parameterName] = valueDb;
            return true;
        }
    }

    public sealed class FakeAudioSourceAdapter : IAudioSourceAdapter
    {
        public bool IsAlive { get; set; } = true;
        public bool IsPlaying { get; set; }
        public bool IsPaused { get; private set; }
        public AudioClip Clip { get; set; }
        public float Volume { get; set; } = 1f;
        public float Pitch { get; set; } = 1f;
        public bool Loop { get; set; }
        public float SpatialBlend { get; set; }
        public float MinDistance { get; set; } = 1f;
        public float MaxDistance { get; set; } = 500f;
        public AudioMixerGroup OutputAudioMixerGroup { get; set; }
        public Vector3 Position { get; set; }

        public int PlayCalls { get; private set; }
        public int StopCalls { get; private set; }

        public void Play()
        {
            PlayCalls++;
            IsPaused = false;
            IsPlaying = true;
        }

        public void Pause()
        {
            IsPaused = true;
            IsPlaying = false;
        }

        public void UnPause()
        {
            IsPaused = false;
            IsPlaying = Clip != null;
        }

        public void Stop()
        {
            StopCalls++;
            IsPaused = false;
            IsPlaying = false;
        }

        public void SimulatePlaybackFinished()
        {
            IsPlaying = false;
        }
    }

    public sealed class FakePoolItem : IPoolable
    {
        public int Id { get; }
        public int RentCount { get; private set; }
        public int ReturnCount { get; private set; }
        public bool IsActive { get; set; }
        public bool IsDestroyed { get; set; }
        public int DirtyCounter { get; set; }

        public FakePoolItem(int id)
        {
            Id = id;
        }

        public void OnRentFromPool()
        {
            RentCount++;
            DirtyCounter = 0;
        }

        public void OnReturnToPool()
        {
            ReturnCount++;
            DirtyCounter = 0;
        }
    }

    public sealed class FakePrefabInstanceAdapter : IPrefabInstanceAdapter<FakePoolItem>
    {
        private int _nextId;
        public readonly List<string> LifecycleEvents = new List<string>();
        public List<string> SharedTimeline;
        public bool FailValidation;

        public bool ValidatePrefab(GameObject prefab, out string error)
        {
            if (FailValidation || prefab == null)
            {
                error = "Simulated prefab validation failure.";
                return false;
            }

            error = null;
            return true;
        }

        public FakePoolItem InstantiateInactive(GameObject prefab, Transform container)
        {
            var item = new FakePoolItem(++_nextId) { IsActive = false };
            Record($"Instantiate:{item.Id}");
            return item;
        }

        public void ActivateForRent(FakePoolItem instance, Transform parent, bool applyPose, Vector3 position, Quaternion rotation)
        {
            instance.IsActive = true;
            Record($"Activate:{instance.Id}");
        }

        public void DeactivateForReturn(FakePoolItem instance, Transform container, bool resetLocalTransform, GameObject prefab)
        {
            instance.IsActive = false;
            Record($"Deactivate:{instance.Id}");
        }

        public void DestroyInstance(FakePoolItem instance)
        {
            instance.IsDestroyed = true;
            Record($"Destroy:{instance.Id}");
        }

        public bool IsAlive(FakePoolItem instance) => instance != null && !instance.IsDestroyed;

        private void Record(string evt)
        {
            LifecycleEvents.Add(evt);
            SharedTimeline?.Add(evt);
        }
    }
}
