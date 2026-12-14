using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Networking;

namespace ZeffStudio.Framework.Tests
{
    public sealed class NetworkingTests
    {
        private sealed class FakeHttpTransport : IHttpTransport
        {
            private readonly Queue<Func<HttpRequest, bool, HttpResponse>> _handlers =
                new Queue<Func<HttpRequest, bool, HttpResponse>>();

            public int CallCount { get; private set; }
            public HttpRequest LastRequest { get; private set; }

            public void Enqueue(Func<HttpRequest, bool, HttpResponse> handler) => _handlers.Enqueue(handler);

            public void Send(HttpRequest request, bool expectTexture, CancellationToken cancellationToken, Action<HttpResponse> onCompleted)
            {
                CallCount++;
                LastRequest = request;

                if (cancellationToken.IsCancellationRequested)
                {
                    onCompleted(new HttpResponse(0, false, false, true, false, null, null, errorMessage: "Canceled"));
                    return;
                }

                HttpResponse res = _handlers.Count > 0
                    ? _handlers.Dequeue()(request, expectTexture)
                    : new HttpResponse(404, false, false, false, false, null, null, errorMessage: "Not found");
                onCompleted(res);
            }
        }

        [Test]
        public async Task HttpClientService_RetriesTransientErrors_Skips4xxRetry_AndHandlesCancel()
        {
            var transport = new FakeHttpTransport();
            using var client = new HttpClientService(transport, new FrameworkLogger(FrameworkLogLevel.None));

            // 1. 503 followed by 200 succeeds on attempt 2.
            transport.Enqueue((_, __) => new HttpResponse(503, false, false, false, false, null, null, errorMessage: "Busy"));
            transport.Enqueue((_, __) => new HttpResponse(200, true, false, false, false, null, "{\"ok\":true}"));

            var req = HttpRequest.Get("https://example.test/status", maxRetries: 2);
            req.RetryDelaySeconds = 0f;
            HttpResponse ok = await client.SendAsync(req);

            Assert.IsTrue(ok.IsSuccess);
            Assert.AreEqual(2, ok.AttemptCount);
            Assert.AreEqual(2, transport.CallCount);
            Assert.AreEqual("{\"ok\":true}", ok.BodyText);

            // 2. 404 is NOT retried even with maxRetries = 3.
            transport.Enqueue((_, __) => new HttpResponse(404, false, false, false, false, null, null, errorMessage: "Missing"));
            var notFoundReq = HttpRequest.Get("https://example.test/missing", maxRetries: 3);
            notFoundReq.RetryDelaySeconds = 0f;
            HttpResponse miss = await client.SendAsync(notFoundReq);

            Assert.IsFalse(miss.IsSuccess);
            Assert.AreEqual(404L, miss.StatusCode);
            Assert.AreEqual(1, miss.AttemptCount);
            Assert.AreEqual(3, transport.CallCount);

            // 3. Pre-canceled token aborts before reaching transport.
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAsync<TaskCanceledException>(async () =>
                await client.SendAsync(HttpRequest.Get("https://example.test/cancel"), cts.Token));
            Assert.AreEqual(3, transport.CallCount);
            Assert.AreEqual(0, client.InFlightRequestCount);
        }

        [Test]
        public async Task HttpClientService_TextureLease_SharesRefCountedUrlCache_AndDestroysOnlyWhenAllReleased()
        {
            var destroyed = new List<UnityEngine.Object>();
            var transport = new FakeHttpTransport();
            using var client = new HttpClientService(
                transport,
                new FrameworkLogger(FrameworkLogLevel.None),
                destroyTextureOverride: obj => destroyed.Add(obj));

            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "AvatarTex" };
            transport.Enqueue((_, expectTex) =>
            {
                Assert.IsTrue(expectTex);
                return new HttpResponse(200, true, false, false, false, null, null, texture: tex);
            });

            TextureLease leaseA = await client.LoadTextureAsync("https://cdn.test/avatar.png", useCache: true);
            TextureLease leaseB = await client.LoadTextureAsync("https://cdn.test/avatar.png", useCache: true);

            Assert.AreEqual(1, transport.CallCount);
            Assert.AreSame(tex, leaseA.Texture);
            Assert.AreSame(tex, leaseB.Texture);
            Assert.AreEqual(2, client.ActiveTextureLeaseCount);
            Assert.AreEqual(1, client.CachedTextureCount);

            // Releasing first lease keeps shared texture alive; double release is idempotent.
            leaseA.Release();
            leaseA.Release();
            Assert.IsNull(leaseA.Texture);
            Assert.IsTrue(leaseB.IsValid);
            Assert.AreEqual(1, client.ActiveTextureLeaseCount);
            Assert.AreEqual(0, destroyed.Count);

            // Releasing last lease evicts cache entry and destroys texture immediately.
            leaseB.Release();
            Assert.AreEqual(0, client.ActiveTextureLeaseCount);
            Assert.AreEqual(0, client.CachedTextureCount);
            Assert.AreEqual(1, destroyed.Count);
            Assert.AreSame(tex, destroyed[0]);
        }

        [Test]
        public async Task HttpClientService_Dispose_DestroysOutstandingUncachedAndCachedTextures()
        {
            var destroyed = new List<UnityEngine.Object>();
            var transport = new FakeHttpTransport();
            var client = new HttpClientService(
                transport,
                new FrameworkLogger(FrameworkLogLevel.None),
                destroyTextureOverride: obj => destroyed.Add(obj));

            var cachedTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var uncachedTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            transport.Enqueue((_, __) => new HttpResponse(200, true, false, false, false, null, null, texture: cachedTex));
            transport.Enqueue((_, __) => new HttpResponse(200, true, false, false, false, null, null, texture: uncachedTex));

            await client.LoadTextureAsync("https://cdn.test/a.png", useCache: true);
            await client.LoadTextureAsync("https://cdn.test/b.png", useCache: false);
            Assert.AreEqual(2, client.ActiveTextureLeaseCount);

            client.Dispose();
            Assert.AreEqual(0, client.ActiveTextureLeaseCount);
            Assert.AreEqual(0, client.CachedTextureCount);
            Assert.AreEqual(2, destroyed.Count);
        }
    }
}
