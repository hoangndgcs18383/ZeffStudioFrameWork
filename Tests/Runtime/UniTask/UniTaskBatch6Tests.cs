#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Analytics;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Networking;
using ZeffStudio.Framework.Pooling;
using ZeffStudio.Framework.UniTaskIntegration;

namespace ZeffStudio.Framework.Tests.UniTaskIntegration
{
    public sealed class UniTaskBatch6Tests
    {
        private sealed class StubTransport : IHttpTransport
        {
            public void Send(HttpRequest request, bool expectTexture, CancellationToken cancellationToken, Action<HttpResponse> onCompleted)
            {
                if (expectTexture)
                {
                    onCompleted(new HttpResponse(200, true, false, false, false, null, null, new Texture2D(2, 2, TextureFormat.RGBA32, false)));
                    return;
                }

                onCompleted(new HttpResponse(200, true, false, false, false, null, "hello-unitask"));
            }
        }

        [Test]
        public async Task UniTaskExtensions_Batch6NetworkingAnalyticsAndPlaylist_WorkWithFlagEnabled()
        {
            var destroyed = new List<UnityEngine.Object>();
            using var client = new HttpClientService(new StubTransport(), new FrameworkLogger(FrameworkLogLevel.None), obj => destroyed.Add(obj));
            string text = await client.GetTextUniTaskAsync("https://example.test/hi");
            Assert.AreEqual("hello-unitask", text);

            TextureLease lease = await client.LoadTextureUniTaskAsync("https://example.test/img.png");
            Assert.IsTrue(lease.IsValid);
            lease.Release();
            Assert.AreEqual(1, destroyed.Count);

            using var analytics = new AnalyticsService(new FrameworkLogger(FrameworkLogLevel.None));
            var mem = new MemoryAnalyticsProvider();
            analytics.RegisterProvider(mem);
            analytics.Track("ut_event");
            int flushed = await analytics.FlushUniTaskAsync();
            Assert.AreEqual(1, flushed);
            Assert.AreEqual(1, mem.FlushCount);

            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            using var loader = new AddressablesAssetLoader(new FakeAddressablesBackend(), logger);
            var vol = new AudioVolumeController();
            using var music = new MusicPlayer(loader, vol, new FakeAudioSourceAdapter(), null, 0f, logger);
            var playlist = new MusicPlaylistPlayer(music, logger);
            playlist.SetEntries(new[]
            {
                MusicPlaylistEntry.FromClip(TestAssetFactory.CreateAudioClip("U0")),
                MusicPlaylistEntry.FromClip(TestAssetFactory.CreateAudioClip("U1"))
            });
            await playlist.StartUniTaskAsync(0);
            Assert.AreEqual("U0", music.CurrentClipName);
            await playlist.NextUniTaskAsync();
            Assert.AreEqual("U1", music.CurrentClipName);
            playlist.Stop();
        }
    }
}
#endif
