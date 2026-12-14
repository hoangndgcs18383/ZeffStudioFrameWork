using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Analytics
{
    /// <summary>
    /// Scoped telemetry &amp; breadcrumb service featuring privacy consent control,
    /// fixed-capacity breadcrumb ring buffer attached to exceptions, buffered batch dispatch,
    /// and pluggable <see cref="IAnalyticsProvider"/> sinks with exception isolation.
    /// </summary>
    public sealed class AnalyticsService : IDisposable
    {
        private const string LogModule = "Analytics";

        private readonly FrameworkLogger _logger;
        private readonly List<IAnalyticsProvider> _providers = new List<IAnalyticsProvider>();
        private readonly Queue<AnalyticsEvent> _pendingEvents = new Queue<AnalyticsEvent>();
        private readonly Dictionary<string, string> _userProperties = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly BreadcrumbEntry[] _breadcrumbRing;
        private readonly object _sync = new object();

        private int _breadcrumbWriteIndex;
        private int _breadcrumbCount;
        private bool _consentGranted = true;
        private bool _isDisposed;

        public string SessionId { get; }
        public int MaxBreadcrumbs => _breadcrumbRing.Length;
        public int MaxBufferedEvents { get; set; } = 256;
        public int AutoFlushBatchSize { get; set; } = 0; // 0 = manual flush only (or immediate if <= 1 via FlushImmediately)
        public bool FlushImmediately { get; set; } = false;
        public bool IsConsentGranted => _consentGranted;
        public bool IsDisposed => _isDisposed;

        public int ProviderCount
        {
            get
            {
                lock (_sync)
                {
                    return _providers.Count;
                }
            }
        }

        public int QueuedEventCount
        {
            get
            {
                lock (_sync)
                {
                    return _pendingEvents.Count;
                }
            }
        }

        public int BreadcrumbCount
        {
            get
            {
                lock (_sync)
                {
                    return _breadcrumbCount;
                }
            }
        }

        public AnalyticsService(
            FrameworkLogger logger = null,
            int maxBreadcrumbs = 64,
            string sessionId = null,
            bool initialConsentGranted = true)
        {
            _logger = logger ?? new FrameworkLogger();
            _breadcrumbRing = new BreadcrumbEntry[Math.Max(4, maxBreadcrumbs)];
            SessionId = string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N") : sessionId;
            _consentGranted = initialConsentGranted;
        }

        public void SetConsent(bool granted, bool clearPendingWhenRevoked = true)
        {
            lock (_sync)
            {
                _consentGranted = granted;
                if (!granted && clearPendingWhenRevoked)
                {
                    _pendingEvents.Clear();
                }
            }
        }

        public void RegisterProvider(IAnalyticsProvider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            lock (_sync)
            {
                if (_isDisposed || _providers.Contains(provider))
                {
                    return;
                }

                _providers.Add(provider);

                // Replay known user properties for newly attached providers if consent is granted.
                if (_consentGranted)
                {
                    foreach (KeyValuePair<string, string> kv in _userProperties)
                    {
                        SafeSetUserProperty(provider, kv.Key, kv.Value);
                    }
                }
            }
        }

        public bool UnregisterProvider(IAnalyticsProvider provider)
        {
            if (provider == null)
            {
                return false;
            }

            lock (_sync)
            {
                return _providers.Remove(provider);
            }
        }

        public void AddBreadcrumb(string category, string message, BreadcrumbLevel level = BreadcrumbLevel.Info)
        {
            if (_isDisposed)
            {
                return;
            }

            lock (_sync)
            {
                _breadcrumbRing[_breadcrumbWriteIndex] = new BreadcrumbEntry(category, message, level, DateTime.UtcNow);
                _breadcrumbWriteIndex = (_breadcrumbWriteIndex + 1) % _breadcrumbRing.Length;
                if (_breadcrumbCount < _breadcrumbRing.Length)
                {
                    _breadcrumbCount++;
                }
            }
        }

        public void CopyBreadcrumbs(List<BreadcrumbEntry> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            lock (_sync)
            {
                if (_breadcrumbCount == 0)
                {
                    return;
                }

                int start = (_breadcrumbWriteIndex - _breadcrumbCount + _breadcrumbRing.Length) % _breadcrumbRing.Length;
                for (int i = 0; i < _breadcrumbCount; i++)
                {
                    int idx = (start + i) % _breadcrumbRing.Length;
                    destination.Add(_breadcrumbRing[idx]);
                }
            }
        }

        public void ClearBreadcrumbs()
        {
            lock (_sync)
            {
                Array.Clear(_breadcrumbRing, 0, _breadcrumbRing.Length);
                _breadcrumbWriteIndex = 0;
                _breadcrumbCount = 0;
            }
        }

        public void SetUserProperty(string key, string value)
        {
            if (_isDisposed || string.IsNullOrWhiteSpace(key))
            {
                return;
            }

            IAnalyticsProvider[] snapshot;
            lock (_sync)
            {
                if (!_consentGranted)
                {
                    return;
                }

                _userProperties[key] = value ?? string.Empty;
                snapshot = _providers.ToArray();
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                SafeSetUserProperty(snapshot[i], key, value);
            }
        }

        public void Track(string eventName, IDictionary<string, object> parameters = null)
        {
            if (_isDisposed || string.IsNullOrWhiteSpace(eventName))
            {
                return;
            }

            Dictionary<string, object> copied = null;
            if (parameters != null && parameters.Count > 0)
            {
                copied = new Dictionary<string, object>(parameters.Count, StringComparer.Ordinal);
                foreach (KeyValuePair<string, object> kv in parameters)
                {
                    copied[kv.Key] = kv.Value;
                }
            }

            var analyticsEvent = new AnalyticsEvent(eventName, copied, DateTime.UtcNow, SessionId);
            bool shouldFlushNow;

            lock (_sync)
            {
                if (!_consentGranted)
                {
                    return;
                }

                int cap = Math.Max(1, MaxBufferedEvents);
                while (_pendingEvents.Count >= cap)
                {
                    _pendingEvents.Dequeue();
                }

                _pendingEvents.Enqueue(analyticsEvent);
                shouldFlushNow = FlushImmediately || (AutoFlushBatchSize > 0 && _pendingEvents.Count >= AutoFlushBatchSize);
            }

            if (shouldFlushNow)
            {
                Flush();
            }
        }

        public void RecordException(Exception exception, string breadcrumbCategory = "Exception")
        {
            if (_isDisposed || exception == null)
            {
                return;
            }

            AddBreadcrumb(breadcrumbCategory, exception.Message, BreadcrumbLevel.Error);

            IAnalyticsProvider[] snapshot;
            BreadcrumbEntry[] crumbs;
            lock (_sync)
            {
                if (!_consentGranted)
                {
                    return;
                }

                snapshot = _providers.ToArray();
                var list = new List<BreadcrumbEntry>(_breadcrumbCount);
                if (_breadcrumbCount > 0)
                {
                    int start = (_breadcrumbWriteIndex - _breadcrumbCount + _breadcrumbRing.Length) % _breadcrumbRing.Length;
                    for (int i = 0; i < _breadcrumbCount; i++)
                    {
                        list.Add(_breadcrumbRing[(start + i) % _breadcrumbRing.Length]);
                    }
                }

                crumbs = list.ToArray();
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                try
                {
                    snapshot[i].RecordException(exception, crumbs);
                }
                catch (Exception ex)
                {
                    _logger.Warning(LogModule, $"Provider '{snapshot[i].ProviderId}' failed in RecordException: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Synchronously dispatches all queued events to registered providers (without awaiting network flush).
        /// </summary>
        public int Flush()
        {
            AnalyticsEvent[] batch;
            IAnalyticsProvider[] snapshot;
            lock (_sync)
            {
                if (!_consentGranted || _pendingEvents.Count == 0 || _providers.Count == 0)
                {
                    return 0;
                }

                batch = _pendingEvents.ToArray();
                _pendingEvents.Clear();
                snapshot = _providers.ToArray();
            }

            for (int i = 0; i < batch.Length; i++)
            {
                AnalyticsEvent ev = batch[i];
                for (int p = 0; p < snapshot.Length; p++)
                {
                    try
                    {
                        snapshot[p].TrackEvent(ev);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning(LogModule, $"Provider '{snapshot[p].ProviderId}' failed tracking '{ev.Name}': {ex.Message}");
                    }
                }
            }

            return batch.Length;
        }

        public async Task<int> FlushAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int dispatched = Flush();

            IAnalyticsProvider[] snapshot;
            lock (_sync)
            {
                if (!_consentGranted || _providers.Count == 0)
                {
                    return dispatched;
                }

                snapshot = _providers.ToArray();
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await snapshot[i].FlushAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Warning(LogModule, $"Provider '{snapshot[i].ProviderId}' FlushAsync failed: {ex.Message}");
                }
            }

            return dispatched;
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
                _providers.Clear();
                _pendingEvents.Clear();
                _userProperties.Clear();
                Array.Clear(_breadcrumbRing, 0, _breadcrumbRing.Length);
                _breadcrumbCount = 0;
                _breadcrumbWriteIndex = 0;
            }
        }

        private void SafeSetUserProperty(IAnalyticsProvider provider, string key, string value)
        {
            try
            {
                provider.SetUserProperty(key, value);
            }
            catch (Exception ex)
            {
                _logger.Warning(LogModule, $"Provider '{provider.ProviderId}' SetUserProperty failed: {ex.Message}");
            }
        }
    }
}
