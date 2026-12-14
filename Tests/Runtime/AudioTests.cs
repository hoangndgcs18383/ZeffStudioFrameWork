using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Tests
{
    public sealed class AudioTests
    {
        [Test]
        public void VolumeController_ConvertsLinearToDecibelsAndScalesWithoutMixer()
        {
            Assert.AreEqual(AudioVolumeController.MinDecibels, AudioVolumeController.LinearToDecibels(0f), 0.001f);
            Assert.AreEqual(0f, AudioVolumeController.LinearToDecibels(1f), 0.001f);
            Assert.AreEqual(-6.0206f, AudioVolumeController.LinearToDecibels(0.5f), 0.01f);

            var mixerSink = new FakeAudioMixerSink();
            var controller = new AudioVolumeController(config: null, mixerSinkOverride: mixerSink);
            controller.SetMasterVolume(0.5f);
            controller.SetSfxVolume(0.5f);

            // Without mixer group routing, source scale uses effective linear product (0.5 * 0.5 = 0.25).
            Assert.AreEqual(0.25f, controller.SfxSourceScale, 0.0001f);

            controller.SetSfxMuted(true);
            Assert.AreEqual(0f, controller.SfxSourceScale, 0.0001f);
        }

        [Test]
        public async Task MusicPlayer_CrossfadeRetainsOutgoingClipLeaseUntilFadeCompletes()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var volume = new AudioVolumeController();
            var sourceA = new FakeAudioSourceAdapter();
            var sourceB = new FakeAudioSourceAdapter();
            var music = new MusicPlayer(loader, volume, sourceA, sourceB, defaultFadeSeconds: 1f);

            Task play1 = music.PlayAsync("bgm/town", new MusicPlayOptions { Volume = 1f, Loop = true, FadeSeconds = 0f });
            backend.LastOperation<AudioClip>().CompleteSuccess(TestAssetFactory.CreateAudioClip("Town"));
            await play1;

            Assert.AreEqual(1, music.ActiveClipLeaseCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("bgm/town"));

            // Crossfade into Battle theme over 1.0s.
            Task play2 = music.PlayAsync("bgm/battle", new MusicPlayOptions { Volume = 1f, Loop = true, FadeSeconds = 1f });
            backend.LastOperation<AudioClip>().CompleteSuccess(TestAssetFactory.CreateAudioClip("Battle"));
            await play2;

            // Mid-crossfade: BOTH leases must stay alive.
            music.Tick(0.5f);
            Assert.IsTrue(music.IsCrossfading);
            Assert.AreEqual(2, music.ActiveClipLeaseCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("bgm/town"));
            Assert.AreEqual(1, backend.GetActiveRefCount("bgm/battle"));

            // Finish crossfade -> outgoing Town lease must now be released while Battle stays alive.
            music.Tick(0.6f);
            Assert.IsFalse(music.IsCrossfading);
            Assert.AreEqual(1, music.ActiveClipLeaseCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("bgm/town"));
            Assert.AreEqual(1, backend.GetActiveRefCount("bgm/battle"));

            music.Dispose();
            Assert.AreEqual(0, backend.GetActiveRefCount("bgm/battle"));
        }

        [Test]
        public async Task MusicPlayer_SwitchingTrackMidLoad_CancelsEarlierLoadAndReleasesIt()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var music = new MusicPlayer(loader, new AudioVolumeController(), new FakeAudioSourceAdapter(), new FakeAudioSourceAdapter(), 0f);

            Task slowTrackTask = music.PlayAsync("bgm/slow");
            FakeAddressablesOperation<AudioClip> slowOp = backend.LastOperation<AudioClip>();

            Task fastTrackTask = music.PlayAsync("bgm/fast");
            FakeAddressablesOperation<AudioClip> fastOp = backend.LastOperation<AudioClip>();

            Assert.IsTrue(slowTrackTask.IsCanceled);

            fastOp.CompleteSuccess(TestAssetFactory.CreateAudioClip("FastTrack"));
            await fastTrackTask;

            // Slow track finishes later -> must be released immediately without overwriting FastTrack.
            slowOp.CompleteSuccess(TestAssetFactory.CreateAudioClip("SlowTrack"));
            Assert.AreEqual("FastTrack", music.CurrentClipName);
            Assert.AreEqual(0, backend.GetActiveRefCount("bgm/slow"));
            Assert.AreEqual(1, backend.GetActiveRefCount("bgm/fast"));

            music.Dispose();
        }

        [Test]
        public async Task SfxPlayer_OnlyReturnsSourceWhenFinishedOrStopped_AndKeepsClipUntilAllPlaybacksEnd()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var volume = new AudioVolumeController();
            var createdSources = new System.Collections.Generic.List<FakeAudioSourceAdapter>();
            bool globalPaused = false;

            var sourcePool = new ObjectPool<IAudioSourceAdapter>(
                createFunc: () =>
                {
                    var s = new FakeAudioSourceAdapter();
                    createdSources.Add(s);
                    return s;
                });

            var sfx = new SfxPlayer(loader, volume, sourcePool, ownsSourcePool: true, isGlobalAudioPaused: () => globalPaused);
            AudioClip boomClip = TestAssetFactory.CreateAudioClip("Explosion");

            // Start 2 overlapping Addressables playbacks of the same clip.
            Task<AudioPlaybackHandle> t1 = sfx.PlayAsync("sfx/boom");
            backend.LastOperation<AudioClip>().CompleteSuccess(boomClip);
            AudioPlaybackHandle h1 = await t1;

            Task<AudioPlaybackHandle> t2 = sfx.PlayAsync("sfx/boom");
            backend.LastOperation<AudioClip>().CompleteSuccess(boomClip);
            AudioPlaybackHandle h2 = await t2;

            Assert.AreEqual(2, sfx.ActivePlaybackCount);
            Assert.AreEqual(2, sfx.PooledActiveSourceCount);
            Assert.AreEqual(0, sfx.PooledIdleSourceCount);
            Assert.AreEqual(2, backend.GetActiveRefCount("sfx/boom"));

            // Tick while both are playing -> neither source may return to pool.
            sfx.Tick(0.1f);
            Assert.AreEqual(2, sfx.ActivePlaybackCount);
            Assert.AreEqual(0, sfx.PooledIdleSourceCount);

            // Pause h1 -> even though IsPlaying becomes false, paused playback MUST NOT be returned!
            h1.Pause();
            sfx.Tick(0.1f);
            Assert.AreEqual(2, sfx.ActivePlaybackCount);
            Assert.AreEqual(0, sfx.PooledIdleSourceCount);

            // Global AudioListener.pause -> finished check must be skipped.
            globalPaused = true;
            createdSources[1].SimulatePlaybackFinished();
            sfx.Tick(0.1f);
            Assert.AreEqual(2, sfx.ActivePlaybackCount);

            // Unpause globally -> playback 2 naturally finished, returns source #2 and releases 1 lease.
            // Playback 1 is still paused, so the clip MUST remain loaded (refCount == 1)!
            globalPaused = false;
            sfx.Tick(0.1f);
            Assert.AreEqual(1, sfx.ActivePlaybackCount);
            Assert.AreEqual(1, sfx.PooledIdleSourceCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("sfx/boom"));
            Assert.IsFalse(h2.IsValid);
            Assert.IsTrue(h1.IsValid);

            // Stopping h1 returns the last source and releases the final clip lease.
            h1.Stop();
            Assert.AreEqual(0, sfx.ActivePlaybackCount);
            Assert.AreEqual(2, sfx.PooledIdleSourceCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("sfx/boom"));

            sfx.Dispose();
        }
    }
}
