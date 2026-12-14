using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;
using ZeffStudio.Framework.SceneFlow;

namespace ZeffStudio.Framework.Tests
{
    public sealed class SceneFlowTests
    {
        private sealed class FakeSceneLoadHandle : ISceneLoadHandle
        {
            private readonly List<Action<ISceneLoadHandle>> _callbacks = new List<Action<ISceneLoadHandle>>();
            public float Progress { get; set; }
            public bool IsDone { get; private set; }
            public bool Succeeded { get; private set; }
            public Scene LoadedScene { get; private set; }
            public Exception Exception { get; private set; }
            public int ReleaseCount { get; private set; }

            public void OnCompleted(Action<ISceneLoadHandle> callback)
            {
                if (IsDone) callback?.Invoke(this);
                else if (callback != null) _callbacks.Add(callback);
            }

            public void CompleteSuccess(Scene scene)
            {
                IsDone = true;
                Succeeded = true;
                Progress = 1f;
                LoadedScene = scene;
                Flush();
            }

            public void Release() => ReleaseCount++;

            private void Flush()
            {
                var snap = new List<Action<ISceneLoadHandle>>(_callbacks);
                _callbacks.Clear();
                for (int i = 0; i < snap.Count; i++) snap[i](this);
            }
        }

        private sealed class FakeSceneUnloadHandle : ISceneUnloadHandle
        {
            public bool IsDone => true;
            public bool Succeeded => true;
            public Exception Exception => null;
            public void OnCompleted(Action<ISceneUnloadHandle> callback) => callback?.Invoke(this);
        }

        private sealed class FakeSceneBackend : ISceneBackend
        {
            public readonly List<string> Events = new List<string>();
            public readonly List<FakeSceneLoadHandle> Handles = new List<FakeSceneLoadHandle>();
            public Scene ActiveScene { get; set; } = new Scene(1);

            public ISceneLoadHandle LoadSceneAsync(SceneLoadRequest request)
            {
                Events.Add($"load:{request.KeyDescription}:{request.LoadMode}");
                var handle = new FakeSceneLoadHandle();
                Handles.Add(handle);
                return handle;
            }

            public ISceneUnloadHandle UnloadSceneAsync(ISceneLoadHandle loadedHandle, Scene scene, SceneLoadBackend backend)
            {
                Events.Add($"unload:{scene.GetHashCode()}:{backend}");
                loadedHandle?.Release();
                return new FakeSceneUnloadHandle();
            }

            public bool SetActiveScene(Scene scene)
            {
                ActiveScene = scene;
                Events.Add($"active:{scene.GetHashCode()}");
                return true;
            }

            public Scene GetActiveScene() => ActiveScene;
        }

        private sealed class FakeProgress : IProgress<float>
        {
            public readonly List<float> Values = new List<float>();
            public void Report(float value) => Values.Add(value);
        }

        private sealed class FakeTransition : ISceneTransition
        {
            public readonly List<string> Events = new List<string>();
            public Task BeginTransitionAsync(CancellationToken ct)
            {
                Events.Add("begin");
                return Task.CompletedTask;
            }
            public void ReportProgress(float p) => Events.Add($"progress:{p:0.0}");
            public Task EndTransitionAsync(CancellationToken ct)
            {
                Events.Add("end");
                return Task.CompletedTask;
            }
        }

        [Test]
        public async Task SceneFlow_DisposesPoolsBeforeUnloadAndReportsProgress()
        {
            var addressables = new AddressablesAssetLoader(new FakeAddressablesBackend(), new FrameworkLogger(FrameworkLogLevel.None));
            var pools = new PoolRegistry(addressables, null, new FrameworkLogger(FrameworkLogLevel.None));
            var backend = new FakeSceneBackend();
            var sceneFlow = new SceneFlowService(pools, backend, new FrameworkLogger(FrameworkLogLevel.None));

            var scene1 = new Scene(1);
            var pool = new ObjectPool<object>(() => new object());
            pools.Register(pool, scene1);
            var beforeUnloadEvents = new List<int>();
            sceneFlow.BeforeSceneUnload += s =>
            {
                beforeUnloadEvents.Add(s.GetHashCode());
                backend.Events.Add($"beforeUnload:{s.GetHashCode()}");
            };

            var progress = new FakeProgress();
            var transition = new FakeTransition();
            Task<SceneLease> loadTask = sceneFlow.LoadSceneAsync(
                SceneLoadRequest.FromAddressables("scene/gameplay", LoadSceneMode.Single),
                progress,
                transition);

            // Scene 1 pool must already be disposed before Single transition proceeds.
            Assert.IsTrue(pool.IsDisposed);
            Assert.AreEqual(1, beforeUnloadEvents.Count);
            Assert.AreEqual(1, beforeUnloadEvents[0]);

            FakeSceneLoadHandle handle = backend.Handles[0];
            handle.Progress = 0.5f;
            sceneFlow.Tick(0.016f);
            Assert.IsTrue(progress.Values.Contains(0.5f));

            handle.CompleteSuccess(new Scene(2));
            SceneLease lease = await loadTask;
            Assert.IsTrue(lease.IsValid);
            Assert.AreEqual(2, backend.ActiveScene.GetHashCode());
            Assert.AreEqual("begin", transition.Events[0]);
            Assert.AreEqual("end", transition.Events[transition.Events.Count - 1]);

            sceneFlow.Dispose();
            Assert.AreEqual(1, handle.ReleaseCount);
            pools.Dispose();
            addressables.Dispose();
        }

        [Test]
        public void SceneFlow_CancelMidLoadAdditive_UnloadsLateScene()
        {
            var backend = new FakeSceneBackend();
            var sceneFlow = new SceneFlowService(null, backend, new FrameworkLogger(FrameworkLogLevel.None));

            using var cts = new CancellationTokenSource();
            PendingSceneOperation<SceneLease> pending = sceneFlow.BeginLoadScene(
                SceneLoadRequest.FromAddressables("scene/additive_ui", LoadSceneMode.Additive),
                cancellationToken: cts.Token);

            bool canceled = false;
            pending.Subscribe(_ => { }, _ => { }, () => canceled = true);

            cts.Cancel();
            Assert.IsTrue(canceled);

            FakeSceneLoadHandle handle = backend.Handles[0];
            handle.CompleteSuccess(new Scene(42));
            Assert.IsTrue(backend.Events.Contains("unload:42:Addressables"));
            Assert.AreEqual(1, handle.ReleaseCount);

            sceneFlow.Dispose();
        }
    }
}
