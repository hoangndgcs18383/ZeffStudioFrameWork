using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Networking
{
    /// <summary>
    /// Scoped HTTP client with retry/backoff for transient errors, JSON convenience APIs,
    /// and reference-counted remote <see cref="Texture2D"/> caching via explicit <see cref="TextureLease"/>.
    /// Zero global Singleton; owned and disposed by <c>FrameworkServices</c>.
    /// </summary>
    public sealed class HttpClientService : IDisposable
    {
        private const string LogModule = "Networking";

        private readonly IHttpTransport _transport;
        private readonly FrameworkLogger _logger;
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();
        private readonly Dictionary<string, CachedTextureEntry> _textureCache = new Dictionary<string, CachedTextureEntry>(StringComparer.Ordinal);
        private readonly HashSet<Texture2D> _uncachedLiveTextures = new HashSet<Texture2D>();
        private readonly Action<UnityEngine.Object> _destroyTexture;
        private readonly object _sync = new object();

        private int _activeTextureLeaseCount;
        private int _inFlightRequestCount;
        private bool _isDisposed;

        public int ActiveTextureLeaseCount
        {
            get
            {
                lock (_sync)
                {
                    return _activeTextureLeaseCount;
                }
            }
        }

        public int CachedTextureCount
        {
            get
            {
                lock (_sync)
                {
                    return _textureCache.Count;
                }
            }
        }

        public int InFlightRequestCount => Volatile.Read(ref _inFlightRequestCount);
        public bool IsDisposed => _isDisposed;

        public HttpClientService(
            IHttpTransport transport = null,
            FrameworkLogger logger = null,
            Action<UnityEngine.Object> destroyTextureOverride = null)
        {
            _transport = transport ?? new UnityWebRequestTransport();
            _logger = logger ?? new FrameworkLogger();
            _destroyTexture = destroyTextureOverride ?? UnityEngine.Object.Destroy;
        }

        public Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken = default)
        {
            var tcs = new TaskCompletionSource<HttpResponse>();
            BeginSend(
                request,
                expectTexture: false,
                cancellationToken,
                onCompleted: response =>
                {
                    if (response.IsCanceled)
                    {
                        tcs.TrySetCanceled();
                        return;
                    }

                    tcs.TrySetResult(response);
                });
            return tcs.Task;
        }

        public async Task<string> GetTextAsync(string url, int timeoutSeconds = 15, int maxRetries = 0, CancellationToken cancellationToken = default)
        {
            HttpResponse response = await SendAsync(HttpRequest.Get(url, timeoutSeconds, maxRetries), cancellationToken);
            if (!response.IsSuccess)
            {
                throw new InvalidOperationException($"GET '{url}' failed (HTTP {response.StatusCode}): {response.ErrorMessage}");
            }

            return response.BodyText ?? string.Empty;
        }

        public async Task<T> GetJsonAsync<T>(string url, int timeoutSeconds = 15, int maxRetries = 0, CancellationToken cancellationToken = default)
        {
            string json = await GetTextAsync(url, timeoutSeconds, maxRetries, cancellationToken);
            return JsonUtility.FromJson<T>(json);
        }

        public async Task<TResponse> PostJsonAsync<TRequest, TResponse>(
            string url,
            TRequest payload,
            int timeoutSeconds = 15,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            string body = JsonUtility.ToJson(payload);
            HttpResponse response = await SendAsync(HttpRequest.PostJson(url, body, timeoutSeconds, maxRetries), cancellationToken);
            if (!response.IsSuccess)
            {
                throw new InvalidOperationException($"POST '{url}' failed (HTTP {response.StatusCode}): {response.ErrorMessage}");
            }

            return JsonUtility.FromJson<TResponse>(response.BodyText ?? string.Empty);
        }

        public Task<TextureLease> LoadTextureAsync(
            string url,
            bool useCache = true,
            int timeoutSeconds = 15,
            int maxRetries = 0,
            CancellationToken cancellationToken = default)
        {
            var tcs = new TaskCompletionSource<TextureLease>();
            BeginLoadTexture(
                url,
                useCache,
                timeoutSeconds,
                maxRetries,
                cancellationToken,
                onSucceeded: lease => tcs.TrySetResult(lease),
                onFailed: ex => tcs.TrySetException(ex),
                onCanceled: () => tcs.TrySetCanceled());
            return tcs.Task;
        }

        /// <summary>
        /// Callback-driven request runner shared by <c>Task</c> and optional <c>UniTask</c> extensions.
        /// </summary>
        public void BeginSend(
            HttpRequest request,
            bool expectTexture,
            CancellationToken cancellationToken,
            Action<HttpResponse> onCompleted)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (_isDisposed)
            {
                onCompleted?.Invoke(new HttpResponse(0, false, false, true, false, null, null, errorMessage: "HttpClientService is disposed."));
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                onCompleted?.Invoke(new HttpResponse(0, false, false, true, false, null, null, errorMessage: "Canceled before send."));
                return;
            }

            Interlocked.Increment(ref _inFlightRequestCount);
            CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token, cancellationToken);
            int maxAttempts = Math.Max(1, request.MaxRetries + 1);

            void Attempt(int attemptNumber)
            {
                _transport.Send(request, expectTexture, linkedCts.Token, response =>
                {
                    if (_isDisposed || linkedCts.IsCancellationRequested || response.IsCanceled)
                    {
                        // Destroy any late texture delivered after cancellation/disposal to prevent GPU leak.
                        if (response.Texture != null)
                        {
                            SafeDestroyTexture(response.Texture);
                        }

                        linkedCts.Dispose();
                        Interlocked.Decrement(ref _inFlightRequestCount);
                        onCompleted?.Invoke(new HttpResponse(
                            statusCode: response.StatusCode,
                            isSuccess: false,
                            isNetworkError: response.IsNetworkError,
                            isCanceled: true,
                            isTimeout: response.IsTimeout,
                            bodyBytes: null,
                            bodyText: null,
                            errorMessage: response.ErrorMessage ?? "Canceled.",
                            attemptCount: attemptNumber));
                        return;
                    }

                    if (response.IsTransientFailure && attemptNumber < maxAttempts)
                    {
                        float delaySec = Math.Max(0f, request.RetryDelaySeconds) * attemptNumber;
                        if (delaySec <= 0f)
                        {
                            Attempt(attemptNumber + 1);
                            return;
                        }

                        _ = RetryAfterDelayAsync(delaySec, linkedCts.Token, () => Attempt(attemptNumber + 1), () =>
                        {
                            linkedCts.Dispose();
                            Interlocked.Decrement(ref _inFlightRequestCount);
                            onCompleted?.Invoke(new HttpResponse(0, false, false, true, false, null, null, errorMessage: "Canceled during retry.", attemptCount: attemptNumber));
                        });
                        return;
                    }

                    linkedCts.Dispose();
                    Interlocked.Decrement(ref _inFlightRequestCount);
                    onCompleted?.Invoke(response.WithAttemptCount(attemptNumber));
                });
            }

            Attempt(1);
        }

        /// <summary>
        /// Callback-driven texture download returning an explicit <see cref="TextureLease"/>.
        /// When <paramref name="useCache"/> is true, multiple callers share one <see cref="Texture2D"/>
        /// and it stays alive until ALL active leases are released.
        /// </summary>
        public void BeginLoadTexture(
            string url,
            bool useCache,
            int timeoutSeconds,
            int maxRetries,
            CancellationToken cancellationToken,
            Action<TextureLease> onSucceeded,
            Action<Exception> onFailed,
            Action onCanceled)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                onFailed?.Invoke(new ArgumentException("Texture URL cannot be null or empty.", nameof(url)));
                return;
            }

            if (_isDisposed)
            {
                onFailed?.Invoke(new ObjectDisposedException(nameof(HttpClientService)));
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                onCanceled?.Invoke();
                return;
            }

            if (useCache)
            {
                lock (_sync)
                {
                    if (_textureCache.TryGetValue(url, out CachedTextureEntry existing) && existing.Texture != null)
                    {
                        existing.RefCount++;
                        _activeTextureLeaseCount++;
                        onSucceeded?.Invoke(CreateCachedLease(url, existing));
                        return;
                    }
                }
            }

            HttpRequest request = HttpRequest.Get(url, timeoutSeconds, maxRetries);
            BeginSend(request, expectTexture: true, cancellationToken, response =>
            {
                if (_isDisposed || response.IsCanceled)
                {
                    if (response.Texture != null)
                    {
                        SafeDestroyTexture(response.Texture);
                    }

                    if (_isDisposed)
                    {
                        onFailed?.Invoke(new ObjectDisposedException(nameof(HttpClientService)));
                    }
                    else
                    {
                        onCanceled?.Invoke();
                    }

                    return;
                }

                if (!response.IsSuccess || response.Texture == null)
                {
                    string err = response.ErrorMessage ?? $"Texture download failed (HTTP {response.StatusCode}).";
                    onFailed?.Invoke(new InvalidOperationException($"Failed to download texture '{url}': {err}"));
                    return;
                }

                TextureLease lease;
                lock (_sync)
                {
                    if (_isDisposed)
                    {
                        SafeDestroyTexture(response.Texture);
                        onFailed?.Invoke(new ObjectDisposedException(nameof(HttpClientService)));
                        return;
                    }

                    if (useCache)
                    {
                        if (_textureCache.TryGetValue(url, out CachedTextureEntry racedEntry) && racedEntry.Texture != null)
                        {
                            // Another request finished first for this URL: keep the shared texture and discard duplicate.
                            SafeDestroyTexture(response.Texture);
                            racedEntry.RefCount++;
                            _activeTextureLeaseCount++;
                            lease = CreateCachedLease(url, racedEntry);
                        }
                        else
                        {
                            var entry = new CachedTextureEntry(response.Texture) { RefCount = 1 };
                            _textureCache[url] = entry;
                            _activeTextureLeaseCount++;
                            lease = CreateCachedLease(url, entry);
                        }
                    }
                    else
                    {
                        _uncachedLiveTextures.Add(response.Texture);
                        _activeTextureLeaseCount++;
                        lease = new TextureLease(url, response.Texture, released => ReleaseUncachedTexture(released.Url, response.Texture));
                    }
                }

                onSucceeded?.Invoke(lease);
            });
        }

        public void CopyActiveTextureDebugInfo(List<TextureLeaseDebugInfo> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            lock (_sync)
            {
                foreach (KeyValuePair<string, CachedTextureEntry> kv in _textureCache)
                {
                    destination.Add(new TextureLeaseDebugInfo(kv.Key, kv.Value.RefCount, kv.Value.Texture != null));
                }
            }
        }

        /// <summary>
        /// Evicts cached textures that currently have zero active leases.
        /// Textures still referenced by live <see cref="TextureLease"/> objects remain valid until released.
        /// </summary>
        public int ClearUnusedTextureCache()
        {
            int evicted = 0;
            lock (_sync)
            {
                var toRemove = new List<string>();
                foreach (KeyValuePair<string, CachedTextureEntry> kv in _textureCache)
                {
                    if (kv.Value.RefCount <= 0)
                    {
                        toRemove.Add(kv.Key);
                    }
                }

                for (int i = 0; i < toRemove.Count; i++)
                {
                    string key = toRemove[i];
                    CachedTextureEntry entry = _textureCache[key];
                    _textureCache.Remove(key);
                    if (entry.Texture != null)
                    {
                        SafeDestroyTexture(entry.Texture);
                    }

                    evicted++;
                }
            }

            return evicted;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_isDisposed)
                {
                    return;
                }

                _isDisposed = true;
            }

            if (!_lifetimeCts.IsCancellationRequested)
            {
                _lifetimeCts.Cancel();
            }

            _lifetimeCts.Dispose();

            lock (_sync)
            {
                foreach (CachedTextureEntry entry in _textureCache.Values)
                {
                    entry.RefCount = 0;
                    if (entry.Texture != null)
                    {
                        SafeDestroyTexture(entry.Texture);
                        entry.Texture = null;
                    }
                }

                _textureCache.Clear();

                foreach (Texture2D tex in _uncachedLiveTextures)
                {
                    if (tex != null)
                    {
                        SafeDestroyTexture(tex);
                    }
                }

                _uncachedLiveTextures.Clear();
                _activeTextureLeaseCount = 0;
            }
        }

        private TextureLease CreateCachedLease(string url, CachedTextureEntry entry)
        {
            return new TextureLease(url, entry.Texture, _ => ReleaseCachedTexture(url, entry));
        }

        private void ReleaseCachedTexture(string url, CachedTextureEntry entry)
        {
            Texture2D destroyTarget = null;
            lock (_sync)
            {
                if (_activeTextureLeaseCount > 0)
                {
                    _activeTextureLeaseCount--;
                }

                if (entry.RefCount > 0)
                {
                    entry.RefCount--;
                }

                if (entry.RefCount == 0 && _textureCache.TryGetValue(url, out CachedTextureEntry current) && ReferenceEquals(current, entry))
                {
                    _textureCache.Remove(url);
                    destroyTarget = entry.Texture;
                    entry.Texture = null;
                }
            }

            if (destroyTarget != null)
            {
                SafeDestroyTexture(destroyTarget);
            }
        }

        private void ReleaseUncachedTexture(string url, Texture2D texture)
        {
            bool shouldDestroy = false;
            lock (_sync)
            {
                if (_activeTextureLeaseCount > 0)
                {
                    _activeTextureLeaseCount--;
                }

                if (_uncachedLiveTextures.Remove(texture))
                {
                    shouldDestroy = true;
                }
            }

            if (shouldDestroy && texture != null)
            {
                SafeDestroyTexture(texture);
            }
        }

        private async Task RetryAfterDelayAsync(float delaySeconds, CancellationToken ct, Action onReady, Action onCanceled)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
                onReady();
            }
            catch (OperationCanceledException)
            {
                onCanceled();
            }
        }

        private void SafeDestroyTexture(Texture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            try
            {
                _destroyTexture?.Invoke(texture);
            }
            catch (Exception ex)
            {
                _logger.Warning(LogModule, $"Failed to destroy Texture2D: {ex.Message}");
            }
        }

        private sealed class CachedTextureEntry
        {
            public Texture2D Texture;
            public int RefCount;

            public CachedTextureEntry(Texture2D texture)
            {
                Texture = texture;
            }
        }
    }
}
