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
    public sealed class AudioBatch6Tests
    {
        private sealed class FakeSnapshotMixerSink : IAudioMixerSink, IAudioMixerSnapshotSink
        {
            public string LastSnapshot { get; private set; }
            public float LastTransitionSeconds { get; private set; }

            public bool SetFloat(string parameterName, float valueDb) => true;

            public bool TransitionToSnapshot(string snapshotName, float transitionSeconds)
            {
                LastSnapshot = snapshotName;
                LastTransitionSeconds = transitionSeconds;
                return true;
            }
        }

        [Test]
        public void AudioVolumeController_TransitionToSnapshot_DelegatesToSink()
        {
            var sink = new FakeSnapshotMixerSink();
            var controller = new AudioVolumeController(null, sink);

            Assert.IsTrue(controller.TransitionToSnapshot("Paused", 0.35f));
            Assert.AreEqual("Paused", sink.LastSnapshot);
            Assert.AreEqual(0.35f, sink.LastTransitionSeconds, 0.001f);
            Assert.IsFalse(controller.TransitionToSnapshot("", 0.2f));
        }

        [Test]
        public void SfxPlayer_FollowTarget_TracksMovingTransformAndStopsCleanlyIfNull()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            var addrBackend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(addrBackend, logger);
            var volume = new AudioVolumeController();
            var createdSources = new List<FakeAudioSourceAdapter>();
            var pool = new ObjectPool<IAudioSourceAdapter>(() =>
            {
                var s = new FakeAudioSourceAdapter();
                createdSources.Add(s);
                return s;
            });

            using var sfx = new SfxPlayer(loader, volume, pool, ownsSourcePool: true, isGlobalAudioPaused: () => false, logger: logger);
            var targetGo = new GameObject("MovingCar");
            targetGo.transform.position = new Vector3(1f, 2f, 3f);

            AudioClip clip = TestAssetFactory.CreateAudioClip("Engine");
            AudioPlaybackHandle handle = sfx.Play(clip, new SfxPlayOptions
            {
                Volume = 1f,
                Pitch = 1f,
                Loop = true,
                SpatialBlend = 1f,
                MinDistance = 1f,
                MaxDistance = 100f,
                FollowTarget = targetGo.transform
            });

            Assert.IsTrue(handle.IsValid);
            Assert.AreEqual(1f, createdSources[0].Position.x, 0.001f);

            targetGo.transform.position = new Vector3(10f, 20f, 30f);
            sfx.Tick(0.016f);
            Assert.AreEqual(10f, createdSources[0].Position.x, 0.001f);
            Assert.AreEqual(20f, createdSources[0].Position.y, 0.001f);
            Assert.AreEqual(30f, createdSources[0].Position.z, 0.001f);

            handle.Stop();
            Assert.IsFalse(handle.IsValid);
        }

        [Test]
        public async Task MusicPlaylistPlayer_AdvancesOnNaturalEnd_Loops_AndNavigates()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            var addrBackend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(addrBackend, logger);
            var volume = new AudioVolumeController();
            var sourceA = new FakeAudioSourceAdapter();
            var sourceB = new FakeAudioSourceAdapter();
            using var music = new MusicPlayer(loader, volume, sourceA, sourceB, defaultFadeSeconds: 0f, logger: logger);
            var playlist = new MusicPlaylistPlayer(music, logger, randomSeed: 42);

            AudioClip track0 = TestAssetFactory.CreateAudioClip("Track_0");
            AudioClip track1 = TestAssetFactory.CreateAudioClip("Track_1");
            playlist.LoopPlaylist = true;
            playlist.SetEntries(new[]
            {
                MusicPlaylistEntry.FromClip(track0),
                MusicPlaylistEntry.FromClip(track1)
            });

            await playlist.StartAsync(0);
            Assert.IsTrue(playlist.IsActive);
            Assert.AreEqual(0, playlist.CurrentIndex);
            Assert.AreEqual("Track_0", music.CurrentClipName);

            // Simulate natural completion of Track_0 -> Tick advances automatically to Track_1.
            sourceA.IsPlaying = false;
            playlist.Tick(0.016f);
            await Task.Yield();
            Assert.AreEqual(1, playlist.CurrentIndex);
            Assert.AreEqual("Track_1", music.CurrentClipName);

            // Next loops back to Track_0.
            await playlist.NextAsync();
            Assert.AreEqual(0, playlist.CurrentIndex);

            // Previous wraps to Track_1.
            await playlist.PreviousAsync();
            Assert.AreEqual(1, playlist.CurrentIndex);

            playlist.Stop();
            Assert.IsFalse(playlist.IsActive);
            Assert.AreEqual(-1, playlist.CurrentIndex);
        }
    }
}
