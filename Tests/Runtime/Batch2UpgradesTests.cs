using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Tests
{
    public sealed class Batch2UpgradesTests
    {
        private sealed class FakeProgress : IProgress<float>
        {
            public readonly List<float> Values = new List<float>();
            public void Report(float value) => Values.Add(value);
        }

        [Test]
        public async Task Addressables_LoadAssetsByLabelAndDownloadWithRetry()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));

            // Label batch load + single group release
            Task<AssetGroupLease<AudioClip>> groupTask = loader.LoadAssetsByLabelAsync<AudioClip>("sfx_ui");
            var clips = new List<AudioClip> { TestAssetFactory.CreateAudioClip("A"), TestAssetFactory.CreateAudioClip("B") };
            backend.LastOperation<IList<AudioClip>>().CompleteSuccess(clips);
            AssetGroupLease<AudioClip> groupLease = await groupTask;

            Assert.AreEqual(2, groupLease.Assets.Count);
            Assert.AreEqual(1, backend.GetActiveRefCount("sfx_ui"));
            groupLease.Release();
            Assert.AreEqual(0, backend.GetActiveRefCount("sfx_ui"));

            // Download size
            Task<long> sizeTask = loader.GetDownloadSizeAsync("dlc_pack");
            backend.LastOperation<long>().CompleteSuccess(2048L);
            Assert.AreEqual(2048L, await sizeTask);

            // Download with progress + 1 retry
            var progress = new FakeProgress();
            Task<bool> downloadTask = loader.DownloadDependenciesAsync("dlc_pack", progress, maxRetries: 1);
            FakeDownloadDependenciesOperation firstAttempt = backend.DownloadOperations[0];
            firstAttempt.PercentComplete = 0.4f;
            loader.Tick(0.016f);
            Assert.IsTrue(progress.Values.Contains(0.4f));
            firstAttempt.CompleteFailure(new InvalidOperationException("Network blip"));

            Assert.AreEqual(2, backend.DownloadOperations.Count);
            Assert.AreEqual(1, firstAttempt.ReleaseCallCount);

            FakeDownloadDependenciesOperation secondAttempt = backend.DownloadOperations[1];
            secondAttempt.CompleteSuccess();
            Assert.IsTrue(await downloadTask);
            Assert.AreEqual(1, secondAttempt.ReleaseCallCount);
            Assert.IsTrue(progress.Values.Contains(1f));

            loader.Dispose();
        }

        [Test]
        public async Task Pooling_SpreadPrewarmCreatesInBoundedBatches()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var adapter = new FakePrefabInstanceAdapter();
            var pool = new AddressablesPrefabPool<FakePoolItem>(loader, "prefabs/vfx", adapter);

            var batchCounts = new List<int>();
            Task prewarmTask = pool.PrewarmSpreadAsync(
                totalCount: 5,
                instancesPerFrame: 2,
                yieldNextFrame: _ =>
                {
                    batchCounts.Add(pool.IdleCount);
                    return Task.CompletedTask;
                });

            backend.LastOperation<GameObject>().CompleteSuccess(new GameObject("VfxPrefab"));
            await prewarmTask;

            CollectionAssert.AreEqual(new[] { 2, 4 }, batchCounts);
            Assert.AreEqual(5, pool.IdleCount);
            pool.Dispose();
            loader.Dispose();
        }

        [Test]
        public void Audio_SfxVoiceLimitCooldownAndMusicDucking()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var volume = new AudioVolumeController();

            var sources = new List<FakeAudioSourceAdapter>();
            var pool = new ObjectPool<IAudioSourceAdapter>(() =>
            {
                var s = new FakeAudioSourceAdapter();
                sources.Add(s);
                return s;
            });

            var sfx = new SfxPlayer(loader, volume, pool, ownsSourcePool: true, isGlobalAudioPaused: () => false);
            AudioClip clip = TestAssetFactory.CreateAudioClip("Impact");
            var options = new SfxPlayOptions
            {
                Volume = 1f,
                Pitch = 1f,
                VoiceGroupKey = "impact_group",
                MaxConcurrentVoices = 2,
                CooldownSeconds = 0.2f
            };

            // First play succeeds; immediate second blocked by cooldown.
            AudioPlaybackHandle h1 = sfx.Play(clip, options);
            Assert.IsTrue(h1.IsValid);
            Assert.IsFalse(sfx.Play(clip, options).IsValid);

            // Advance past cooldown -> second play succeeds; third blocked by maxConcurrentVoices = 2.
            sfx.Tick(0.25f);
            AudioPlaybackHandle h2 = sfx.Play(clip, options);
            Assert.IsTrue(h2.IsValid);
            sfx.Tick(0.25f);
            Assert.IsFalse(sfx.Play(clip, options).IsValid);

            // Stopping one frees a voice slot -> next play succeeds.
            h1.Stop();
            Assert.IsTrue(sfx.Play(clip, options).IsValid);

            // Music ducking smoothly ramps down and restores on lease release.
            var musicSrc = new FakeAudioSourceAdapter();
            var music = new MusicPlayer(loader, volume, musicSrc, defaultFadeSeconds: 0f);
            music.Play(TestAssetFactory.CreateAudioClip("BGM"), new MusicPlayOptions { Volume = 1f, Loop = true, FadeSeconds = 0f });
            Assert.AreEqual(1f, musicSrc.Volume, 0.001f);

            using (MusicPlayer.MusicDuckLease duck = music.AcquireDuckLease(duckScale: 0.2f, fadeSeconds: 0.2f))
            {
                music.Tick(0.1f);
                Assert.AreEqual(0.6f, musicSrc.Volume, 0.01f);
                music.Tick(0.1f);
                Assert.AreEqual(0.2f, musicSrc.Volume, 0.01f);
            }

            music.Tick(0.2f);
            Assert.AreEqual(1f, musicSrc.Volume, 0.01f);

            music.Dispose();
            sfx.Dispose();
            loader.Dispose();
        }
    }
}
