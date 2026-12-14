#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;
using ZeffStudio.Framework.StateMachine;
using ZeffStudio.Framework.UniTaskIntegration;

namespace ZeffStudio.Framework.Tests.UniTaskIntegration
{
    public sealed class UniTaskBatch2Tests
    {
        [Test]
        public async Task UniTaskExtensions_Batch2Features_WorkWithFlagEnabled()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));

            // 1. Label load + download size + download deps
            UniTask<AssetGroupLease<AudioClip>> groupTask = loader.LoadAssetsByLabelUniTaskAsync<AudioClip>("ui_pack");
            backend.LastOperation<IList<AudioClip>>().CompleteSuccess(new List<AudioClip> { TestAssetFactory.CreateAudioClip("Click") });
            AssetGroupLease<AudioClip> group = await groupTask;
            Assert.AreEqual(1, group.Assets.Count);
            group.Release();
            Assert.AreEqual(0, backend.GetActiveRefCount("ui_pack"));

            UniTask<long> sizeTask = loader.GetDownloadSizeUniTaskAsync("ui_pack");
            backend.LastOperation<long>().CompleteSuccess(512L);
            Assert.AreEqual(512L, await sizeTask);

            UniTask<bool> dlTask = loader.DownloadDependenciesUniTaskAsync("ui_pack");
            backend.DownloadOperations[0].CompleteSuccess();
            Assert.IsTrue(await dlTask);

            // 2. Spread prewarm UniTask
            var pool = new AddressablesPrefabPool<FakePoolItem>(loader, "prefabs/spark", new FakePrefabInstanceAdapter());
            UniTask prewarmTask = pool.PrewarmSpreadUniTaskAsync(4, instancesPerFrame: 2);
            backend.LastOperation<GameObject>().CompleteSuccess(new GameObject("Spark"));
            await prewarmTask;
            Assert.AreEqual(4, pool.IdleCount);
            pool.Dispose();

            // 3. AsyncStateMachine UniTask
            var log = new List<string>();
            using var fsm = new AsyncStateMachine<List<string>>(log, new FrameworkLogger(FrameworkLogLevel.None));
            Assert.IsTrue(await fsm.ChangeStateUniTaskAsync(new TimeAndStateMachineTests.RecordingState("Boot")));
            Assert.IsTrue(log.Contains("enter:Boot"));

            loader.Dispose();
        }
    }
}
#endif
