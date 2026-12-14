#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Save;
using ZeffStudio.Framework.SceneFlow;
using ZeffStudio.Framework.UI;
using ZeffStudio.Framework.UniTaskIntegration;

namespace ZeffStudio.Framework.Tests.UniTaskIntegration
{
    public sealed class UniTaskBatch1Tests
    {
        private sealed class DictStorage : ISaveStorage
        {
            private readonly Dictionary<string, string> _data = new Dictionary<string, string>();
            public bool Exists(string k) => _data.ContainsKey(k);
            public bool TryReadPrimary(string k, out string c, out string e) { e = null; return _data.TryGetValue(k, out c); }
            public bool TryReadBackup(string k, out string c, out string e) { e = null; c = null; return false; }
            public void WriteAtomic(string k, string c) => _data[k] = c;
            public bool Delete(string k) => _data.Remove(k);
        }

        private sealed class SimpleSerializer : ISaveSerializer
        {
            public string Serialize<T>(T value, bool prettyPrint = false)
            {
                if (value is SaveEnvelope env) return $"{env.version}|{env.payloadJson}";
                return value?.ToString() ?? string.Empty;
            }

            public bool TryDeserialize<T>(string json, out T value, out string error)
            {
                if (typeof(T) == typeof(SaveEnvelope))
                {
                    int sep = json.IndexOf('|');
                    value = (T)(object)new SaveEnvelope { version = int.Parse(json.Substring(0, sep)), payloadJson = json.Substring(sep + 1) };
                    error = null;
                    return true;
                }

                value = (T)(object)json;
                error = null;
                return true;
            }
        }

        private sealed class DummySceneHandle : ISceneLoadHandle
        {
            private Action<ISceneLoadHandle> _cb;
            public float Progress => 1f;
            public bool IsDone { get; private set; }
            public bool Succeeded { get; private set; }
            public Scene LoadedScene { get; private set; }
            public Exception Exception => null;
            public void OnCompleted(Action<ISceneLoadHandle> callback) { if (IsDone) callback(this); else _cb += callback; }
            public void Complete(Scene scene) { IsDone = true; Succeeded = true; LoadedScene = scene; _cb?.Invoke(this); }
            public void Release() { }
        }

        private sealed class DummyUnloadHandle : ISceneUnloadHandle
        {
            public bool IsDone => true;
            public bool Succeeded => true;
            public Exception Exception => null;
            public void OnCompleted(Action<ISceneUnloadHandle> callback) => callback?.Invoke(this);
        }

        private sealed class DummySceneBackend : ISceneBackend
        {
            public DummySceneHandle LastHandle;
            public ISceneLoadHandle LoadSceneAsync(SceneLoadRequest request) => LastHandle = new DummySceneHandle();
            public ISceneUnloadHandle UnloadSceneAsync(ISceneLoadHandle h, Scene s, SceneLoadBackend b) => new DummyUnloadHandle();
            public bool SetActiveScene(Scene s) => true;
            public Scene GetActiveScene() => default;
        }

        [Test]
        public async Task UniTaskExtensions_SaveSceneFlowAndUI_WorkWithFlagEnabled()
        {
            // 1. SaveUniTaskAsync / LoadUniTaskAsync
            var save = new SaveService(new DictStorage(), new SimpleSerializer(), new FrameworkLogger(FrameworkLogLevel.None));
            bool saved = await save.SaveUniTaskAsync("greeting", "hello", schemaVersion: 1);
            Assert.IsTrue(saved);
            SaveLoadResult<string> loaded = await save.LoadUniTaskAsync<string>("greeting", targetSchemaVersion: 1);
            Assert.IsTrue(loaded.HasData);
            Assert.AreEqual("hello", loaded.Data);

            // 2. LoadSceneUniTaskAsync / UnloadUniTaskAsync
            var sceneBackend = new DummySceneBackend();
            var sceneFlow = new SceneFlowService(null, sceneBackend, new FrameworkLogger(FrameworkLogLevel.None));
            UniTask<SceneLease> sceneTask = sceneFlow.LoadSceneUniTaskAsync(SceneLoadRequest.FromAddressables("scene/test", LoadSceneMode.Additive));
            sceneBackend.LastHandle.Complete(new Scene(7));
            SceneLease sceneLease = await sceneTask;
            Assert.IsTrue(sceneLease.IsValid);
            Assert.IsTrue(await sceneLease.UnloadUniTaskAsync());
            sceneFlow.Dispose();

            // 3. UI ShowUniTaskAsync
            var addrBackend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(addrBackend, new FrameworkLogger(FrameworkLogLevel.None));
            var host = new UITests.FakeUIHostAdapter();
            var ui = new UIManager(loader, null, host, new FrameworkLogger(FrameworkLogLevel.None));
            var go = new GameObject("UniTaskPopup");
            host.Views[go] = new UITests.FakeUIView("UniTaskPopup", UILayer.Popup, go);

            UniTask<UIViewHandle> showTask = ui.ShowUniTaskAsync("ui/unitask_popup", UILayer.Popup);
            addrBackend.LastOperation<GameObject>().CompleteSuccess(go);
            UIViewHandle handle = await showTask;
            Assert.IsTrue(handle.IsValid);
            ui.Dispose();
            Assert.AreEqual(0, addrBackend.GetActiveRefCount("ui/unitask_popup"));
            loader.Dispose();
        }
    }
}
#endif
