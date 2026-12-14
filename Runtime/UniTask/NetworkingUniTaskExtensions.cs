#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Networking;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="HttpClientService"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is unset.
    /// </summary>
    public static class NetworkingUniTaskExtensions
    {
        public static UniTask<HttpResponse> SendUniTaskAsync(
            this HttpClientService client,
            HttpRequest request,
            CancellationToken cancellationToken = default)
        {
            if (client == null)
            {
                throw new ArgumentNullException(nameof(client));
            }

            var utcs = new UniTaskCompletionSource<HttpResponse>();
            client.BeginSend(
                request,
                expectTexture: false,
                cancellationToken,
                onCompleted: response =>
                {
                    if (response.IsCanceled)
                    {
                        utcs.TrySetCanceled(cancellationToken);
                        return;
                    }

                    utcs.TrySetResult(response);
                });
            return utcs.Task;
        }

        public static async UniTask<string> GetTextUniTaskAsync(
            this HttpClientService client,
            string url,
            int timeoutSeconds = 15,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            HttpResponse response = await client.SendUniTaskAsync(HttpRequest.Get(url, timeoutSeconds, maxRetries), cancellationToken);
            if (!response.IsSuccess)
            {
                throw new InvalidOperationException($"GET '{url}' failed (HTTP {response.StatusCode}): {response.ErrorMessage}");
            }

            return response.BodyText ?? string.Empty;
        }

        public static async UniTask<T> GetJsonUniTaskAsync<T>(
            this HttpClientService client,
            string url,
            int timeoutSeconds = 15,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            string json = await client.GetTextUniTaskAsync(url, timeoutSeconds, maxRetries, cancellationToken);
            return JsonUtility.FromJson<T>(json);
        }

        public static UniTask<TextureLease> LoadTextureUniTaskAsync(
            this HttpClientService client,
            string url,
            bool useCache = true,
            int timeoutSeconds = 15,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            if (client == null)
            {
                throw new ArgumentNullException(nameof(client));
            }

            var utcs = new UniTaskCompletionSource<TextureLease>();
            client.BeginLoadTexture(
                url,
                useCache,
                timeoutSeconds,
                maxRetries,
                cancellationToken,
                onSucceeded: lease => utcs.TrySetResult(lease),
                onFailed: ex => utcs.TrySetException(ex),
                onCanceled: () => utcs.TrySetCanceled(cancellationToken));
            return utcs.Task;
        }
    }
}
#endif
