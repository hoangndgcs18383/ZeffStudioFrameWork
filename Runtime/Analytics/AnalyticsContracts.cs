using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ZeffStudio.Framework.Analytics
{
    public enum BreadcrumbLevel
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    public readonly struct BreadcrumbEntry
    {
        public string Category { get; }
        public string Message { get; }
        public BreadcrumbLevel Level { get; }
        public DateTime TimestampUtc { get; }

        public BreadcrumbEntry(string category, string message, BreadcrumbLevel level, DateTime timestampUtc)
        {
            Category = category ?? "App";
            Message = message ?? string.Empty;
            Level = level;
            TimestampUtc = timestampUtc;
        }
    }

    public sealed class AnalyticsEvent
    {
        public string Name { get; }
        public IReadOnlyDictionary<string, object> Parameters { get; }
        public DateTime TimestampUtc { get; }
        public string SessionId { get; }

        public AnalyticsEvent(
            string name,
            IReadOnlyDictionary<string, object> parameters,
            DateTime timestampUtc,
            string sessionId)
        {
            Name = name ?? string.Empty;
            Parameters = parameters;
            TimestampUtc = timestampUtc;
            SessionId = sessionId ?? string.Empty;
        }
    }

    public interface IAnalyticsProvider
    {
        string ProviderId { get; }
        void TrackEvent(AnalyticsEvent analyticsEvent);
        void SetUserProperty(string key, string value);
        void RecordException(Exception exception, IReadOnlyList<BreadcrumbEntry> breadcrumbs);
        Task FlushAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// Lightweight in-memory analytics provider useful during development and deterministic automated tests.
    /// </summary>
    public sealed class MemoryAnalyticsProvider : IAnalyticsProvider
    {
        public string ProviderId { get; }
        public List<AnalyticsEvent> Events { get; } = new List<AnalyticsEvent>();
        public Dictionary<string, string> UserProperties { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<(Exception Exception, IReadOnlyList<BreadcrumbEntry> Breadcrumbs)> Exceptions { get; } =
            new List<(Exception, IReadOnlyList<BreadcrumbEntry>)>();
        public int FlushCount { get; private set; }

        public MemoryAnalyticsProvider(string providerId = "memory")
        {
            ProviderId = string.IsNullOrEmpty(providerId) ? "memory" : providerId;
        }

        public void TrackEvent(AnalyticsEvent analyticsEvent)
        {
            if (analyticsEvent != null)
            {
                Events.Add(analyticsEvent);
            }
        }

        public void SetUserProperty(string key, string value)
        {
            if (!string.IsNullOrEmpty(key))
            {
                UserProperties[key] = value ?? string.Empty;
            }
        }

        public void RecordException(Exception exception, IReadOnlyList<BreadcrumbEntry> breadcrumbs)
        {
            Exceptions.Add((exception, breadcrumbs));
        }

        public Task FlushAsync(CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }

            FlushCount++;
            return Task.CompletedTask;
        }
    }
}
