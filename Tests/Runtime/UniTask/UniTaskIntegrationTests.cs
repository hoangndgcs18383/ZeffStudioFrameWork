#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;
using ZeffStudio.Framework.UniTaskIntegration;

namespace ZeffStudio.Framework.Tests.UniTaskIntegration
{
    public sealed class UniTaskIntegrationTests
    {
        [Test]
        public async Task UniTaskExtensions_AddressablesPoolAndAudio_WorkWithFlagEnabled()
        {
            Assert.IsTrue(AsyncBackendInfo.IsUniTaskEnabled);

            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));

            // 1. Addressables LoadAssetUniTaskAsync + Cancel mid-load
            using var cts = new CancellationTokenSource();
            UniTask<AssetLease<AudioClip>> canceledLoad = loader.LoadAssetUniTaskAsync<AudioClip>("sfx/canceled", cts.Token);
            FakeAddressablesOperation<AudioClip> canceledOp = backend.LastOperation<AudioClip>();
            cts.Cancel();
            canceledOp.CompleteSuccess(TestAssetFactory.CreateAudioClip("Late"));
            Assert.AreEqual(1, canceledOp.ReleaseCallCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("sfx/canceled"));

            // 2. Addressables LoadAssetUniTaskAsync success + release
            UniTask<AssetLease<AudioClip>> loadUniTask = loader.LoadAssetUniTaskAsync<AudioClip>("sfx/hit");
            backend.LastOperation<AudioClip>().CompleteSuccess(TestAssetFactory.CreateAudioClip("Hit"));
            AssetLease<AudioClip> lease = await loadUniTask;
            Assert.IsTrue(lease.IsValid);
            lease.Release();
            Assert.AreEqual(0, backend.GetActiveRefCount("sfx/hit"));

            // 3. AddressablesPrefabPool RentUniTaskAsync + Dispose
            var adapter = new FakePrefabInstanceAdapter();
            var pool = new AddressablesPrefabPool<FakePoolItem>(loader, "prefabs/coin", adapter);
            UniTask<FakePoolItem> rentTask = pool.RentUniTaskAsync();
            backend.LastOperation<GameObject>().CompleteSuccess(new GameObject("CoinPrefab"));
            FakePoolItem coin = await rentTask;
            Assert.AreEqual(1, pool.ActiveCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("prefabs/coin"));
            pool.Dispose();
            Assert.IsTrue(coin.IsDestroyed);
            Assert.AreEqual(0, backend.GetActiveRefCount("prefabs/coin"));

            // 4. Audio MusicPlayer & SfxPlayer UniTask extensions
            var volume = new AudioVolumeController();
            var music = new MusicPlayer(loader, volume, new FakeAudioSourceAdapter(), new FakeAudioSourceAdapter(), 0f);
            UniTask musicTask = music.PlayUniTaskAsync("bgm/menu");
            backend.LastOperation<AudioClip>().CompleteSuccess(TestAssetFactory.CreateAudioClip("MenuBgm"));
            await musicTask;
            Assert.AreEqual("MenuBgm", music.CurrentClipName);
            music.Dispose();
            Assert.AreEqual(0, backend.GetActiveRefCount("bgm/menu"));

            var sfxSource = new FakeAudioSourceAdapter();
            var sfx = new SfxPlayer(loader, volume, new ObjectPool<IAudioSourceAdapter>(() => sfxSource));
            UniTask<AudioPlaybackHandle> sfxTask = sfx.PlayUniTaskAsync("sfx/click");
            backend.LastOperation<AudioClip>().CompleteSuccess(TestAssetFactory.CreateAudioClip("Click"));
            AudioPlaybackHandle handle = await sfxTask;
            Assert.IsTrue(handle.IsValid);
            handle.Stop();
            Assert.AreEqual(0, backend.GetActiveRefCount("sfx/click"));
            sfx.Dispose();
            loader.Dispose();
        }
    }
}
#endif
