using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using UnityEngine;

namespace ZeffStudio.Framework.Networking
{
    public enum HttpMethodKind
    {
        Get = 0,
        Post = 1,
        Put = 2,
        Delete = 3
    }

    public sealed class HttpRequest
    {
        public string Url { get; }
        public HttpMethodKind Method { get; }
        public Dictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] BodyBytes { get; set; }
        public int TimeoutSeconds { get; set; } = 15;
        public int MaxRetries { get; set; }
        public float RetryDelaySeconds { get; set; } = 0.25f;

        public HttpRequest(string url, HttpMethodKind method = HttpMethodKind.Get)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("HTTP URL cannot be null or empty.", nameof(url));
            }

            Url = url;
            Method = method;
        }

        public static HttpRequest Get(string url, int timeoutSeconds = 15, int maxRetries = 0) =>
            new HttpRequest(url, HttpMethodKind.Get) { TimeoutSeconds = timeoutSeconds, MaxRetries = maxRetries };

        public static HttpRequest PostJson(string url, string jsonBody, int timeoutSeconds = 15, int maxRetries = 0)
        {
            var req = new HttpRequest(url, HttpMethodKind.Post)
            {
                TimeoutSeconds = timeoutSeconds,
                MaxRetries = maxRetries,
                BodyBytes = Encoding.UTF8.GetBytes(jsonBody ?? "{}")
            };
            req.Headers["Content-Type"] = "application/json";
            req.Headers["Accept"] = "application/json";
            return req;
        }

        public static HttpRequest PutJson(string url, string jsonBody, int timeoutSeconds = 15, int maxRetries = 0)
        {
            var req = new HttpRequest(url, HttpMethodKind.Put)
            {
                TimeoutSeconds = timeoutSeconds,
                MaxRetries = maxRetries,
                BodyBytes = Encoding.UTF8.GetBytes(jsonBody ?? "{}")
            };
            req.Headers["Content-Type"] = "application/json";
            req.Headers["Accept"] = "application/json";
            return req;
        }

        public static HttpRequest Delete(string url, int timeoutSeconds = 15, int maxRetries = 0) =>
            new HttpRequest(url, HttpMethodKind.Delete) { TimeoutSeconds = timeoutSeconds, MaxRetries = maxRetries };
    }

    public sealed class HttpResponse
    {
        public long StatusCode { get; }
        public bool IsSuccess { get; }
        public bool IsNetworkError { get; }
        public bool IsCanceled { get; }
        public bool IsTimeout { get; }
        public byte[] BodyBytes { get; }
        public string BodyText { get; }
        public Texture2D Texture { get; }
        public IReadOnlyDictionary<string, string> Headers { get; }
        public string ErrorMessage { get; }
        public int AttemptCount { get; }

        public bool IsTransientFailure =>
            !IsSuccess
            && !IsCanceled
            && (IsNetworkError || IsTimeout || StatusCode == 408 || StatusCode == 429 || (StatusCode >= 500 && StatusCode <= 599));

        public HttpResponse(
            long statusCode,
            bool isSuccess,
            bool isNetworkError,
            bool isCanceled,
            bool isTimeout,
            byte[] bodyBytes,
            string bodyText,
            Texture2D texture = null,
            IReadOnlyDictionary<string, string> headers = null,
            string errorMessage = null,
            int attemptCount = 1)
        {
            StatusCode = statusCode;
            IsSuccess = isSuccess;
            IsNetworkError = isNetworkError;
            IsCanceled = isCanceled;
            IsTimeout = isTimeout;
            BodyBytes = bodyBytes;
            BodyText = bodyText;
            Texture = texture;
            Headers = headers;
            ErrorMessage = errorMessage;
            AttemptCount = Math.Max(1, attemptCount);
        }

        internal HttpResponse WithAttemptCount(int attempts) =>
            new HttpResponse(
                StatusCode,
                IsSuccess,
                IsNetworkError,
                IsCanceled,
                IsTimeout,
                BodyBytes,
                BodyText,
                Texture,
                Headers,
                ErrorMessage,
                attempts);
    }

    public interface IHttpTransport
    {
        void Send(HttpRequest request, bool expectTexture, CancellationToken cancellationToken, Action<HttpResponse> onCompleted);
    }

    public readonly struct TextureLeaseDebugInfo
    {
        public string Url { get; }
        public int RefCount { get; }
        public bool IsAlive { get; }

        public TextureLeaseDebugInfo(string url, int refCount, bool isAlive)
        {
            Url = url;
            RefCount = refCount;
            IsAlive = isAlive;
        }
    }

    /// <summary>
    /// Explicit ownership handle for a downloaded <see cref="Texture2D"/> managed by <see cref="HttpClientService"/>.
    /// Callers MUST retain this lease while displaying <see cref="Texture"/> and call <see cref="Release"/>
    /// (or add it to a <c>LeaseBag</c>) when finished. Idempotent on double release.
    /// </summary>
    public sealed class TextureLease : IDisposable
    {
        private Texture2D _texture;
        private Action<TextureLease> _releaseCallback;
        private bool _isReleased;

        public string Url { get; }
        public bool IsReleased => _isReleased;
        public bool IsValid => !_isReleased && _texture != null;
        public Texture2D Texture => _isReleased ? null : _texture;

        internal TextureLease(string url, Texture2D texture, Action<TextureLease> releaseCallback)
        {
            Url = url ?? string.Empty;
            _texture = texture;
            _releaseCallback = releaseCallback;
        }

        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            _texture = null;
            Action<TextureLease> callback = _releaseCallback;
            _releaseCallback = null;
            callback?.Invoke(this);
        }

        public void Dispose() => Release();
    }
}
