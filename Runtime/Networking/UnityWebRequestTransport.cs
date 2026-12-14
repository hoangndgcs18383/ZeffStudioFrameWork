using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;

namespace ZeffStudio.Framework.Networking
{
    /// <summary>
    /// Production <see cref="IHttpTransport"/> backed by Unity's <see cref="UnityWebRequest"/>.
    /// Aborts and disposes native request resources cleanly on cancellation or completion.
    /// </summary>
    public sealed class UnityWebRequestTransport : IHttpTransport
    {
        public void Send(
            HttpRequest request,
            bool expectTexture,
            CancellationToken cancellationToken,
            Action<HttpResponse> onCompleted)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                onCompleted?.Invoke(new HttpResponse(
                    statusCode: 0,
                    isSuccess: false,
                    isNetworkError: false,
                    isCanceled: true,
                    isTimeout: false,
                    bodyBytes: null,
                    bodyText: null,
                    errorMessage: "HTTP request was canceled before sending."));
                return;
            }

            string verb = request.Method switch
            {
                HttpMethodKind.Post => UnityWebRequest.kHttpVerbPOST,
                HttpMethodKind.Put => UnityWebRequest.kHttpVerbPUT,
                HttpMethodKind.Delete => UnityWebRequest.kHttpVerbDELETE,
                _ => UnityWebRequest.kHttpVerbGET
            };

            var webRequest = new UnityWebRequest(request.Url, verb)
            {
                timeout = Math.Max(0, request.TimeoutSeconds)
            };

            if (expectTexture)
            {
                // DownloadHandlerTexture(bool readable): keep readable: false to avoid an extra CPU copy for display textures.
                webRequest.downloadHandler = new DownloadHandlerTexture(readable: false);
            }
            else
            {
                webRequest.downloadHandler = new DownloadHandlerBuffer();
            }

            if (request.BodyBytes != null && request.BodyBytes.Length > 0)
            {
                webRequest.uploadHandler = new UploadHandlerRaw(request.BodyBytes);
            }

            foreach (KeyValuePair<string, string> kv in request.Headers)
            {
                if (!string.IsNullOrEmpty(kv.Key))
                {
                    webRequest.SetRequestHeader(kv.Key, kv.Value ?? string.Empty);
                }
            }

            int completed = 0;
            CancellationTokenRegistration ctr = default;

            void Finish(HttpResponse response)
            {
                if (Interlocked.Exchange(ref completed, 1) != 0)
                {
                    return;
                }

                ctr.Dispose();
                webRequest.Dispose();
                onCompleted?.Invoke(response);
            }

            ctr = cancellationToken.Register(() =>
            {
                try
                {
                    webRequest.Abort();
                }
                catch (Exception)
                {
                }

                Finish(new HttpResponse(
                    statusCode: 0,
                    isSuccess: false,
                    isNetworkError: false,
                    isCanceled: true,
                    isTimeout: false,
                    bodyBytes: null,
                    bodyText: null,
                    errorMessage: "HTTP request canceled."));
            });

            UnityWebRequestAsyncOperation op = webRequest.SendWebRequest();
            op.completed += _ =>
            {
                if (Volatile.Read(ref completed) != 0)
                {
                    return;
                }

                long statusCode = webRequest.responseCode;
                string err = webRequest.error;
                bool isSuccess = webRequest.result == UnityWebRequest.Result.Success;
                bool isNetworkError = webRequest.result == UnityWebRequest.Result.ConnectionError
                                      || webRequest.result == UnityWebRequest.Result.DataProcessingError;
                bool isTimeout = !string.IsNullOrEmpty(err)
                                 && err.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0;

                Texture2D texture = null;
                byte[] bytes = null;
                string text = null;

                if (isSuccess)
                {
                    if (expectTexture)
                    {
                        texture = DownloadHandlerTexture.GetContent(webRequest);
                    }
                    else if (webRequest.downloadHandler != null)
                    {
                        bytes = webRequest.downloadHandler.data;
                        text = bytes != null ? Encoding.UTF8.GetString(bytes) : webRequest.downloadHandler.text;
                    }
                }

                Finish(new HttpResponse(
                    statusCode: statusCode,
                    isSuccess: isSuccess,
                    isNetworkError: isNetworkError,
                    isCanceled: false,
                    isTimeout: isTimeout,
                    bodyBytes: bytes,
                    bodyText: text,
                    texture: texture,
                    headers: webRequest.GetResponseHeaders(),
                    errorMessage: isSuccess ? null : (err ?? $"HTTP {statusCode}")));
            };
        }
    }
}
