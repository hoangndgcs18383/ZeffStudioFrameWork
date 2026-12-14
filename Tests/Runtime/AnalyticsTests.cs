using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using ZeffStudio.Framework.Analytics;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Tests
{
    public sealed class AnalyticsTests
    {
        private sealed class ThrowingAnalyticsProvider : IAnalyticsProvider
        {
            public string ProviderId => "faulty";
            public void TrackEvent(AnalyticsEvent analyticsEvent) => throw new InvalidOperationException("Boom");
            public void SetUserProperty(string key, string value) => throw new InvalidOperationException("Boom");
            public void RecordException(Exception exception, IReadOnlyList<BreadcrumbEntry> breadcrumbs) => throw new InvalidOperationException("Boom");
            public Task FlushAsync(System.Threading.CancellationToken cancellationToken) => Task.FromException(new InvalidOperationException("Boom"));
        }

        [Test]
        public async Task AnalyticsService_RingBufferBreadcrumbs_BatchFlush_ConsentOptOut_AndFaultIsolation()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            using var analytics = new AnalyticsService(logger, maxBreadcrumbs: 4, sessionId: "sess-1");
            var memory = new MemoryAnalyticsProvider("mem");
            analytics.RegisterProvider(new ThrowingAnalyticsProvider());
            analytics.RegisterProvider(memory);

            // Breadcrumbs ring buffer keeps only the latest 4 entries.
            for (int i = 1; i <= 6; i++)
            {
                analytics.AddBreadcrumb("Nav", $"Screen_{i}");
            }

            var crumbs = new List<BreadcrumbEntry>();
            analytics.CopyBreadcrumbs(crumbs);
            Assert.AreEqual(4, crumbs.Count);
            Assert.AreEqual("Screen_3", crumbs[0].Message);
            Assert.AreEqual("Screen_6", crumbs[3].Message);

            // User property & queued events isolate faulty provider cleanly.
            analytics.SetUserProperty("tier", "pro");
            Assert.AreEqual("pro", memory.UserProperties["tier"]);

            analytics.Track("level_start", new Dictionary<string, object> { { "level", 3 } });
            analytics.Track("level_win");
            Assert.AreEqual(2, analytics.QueuedEventCount);

            int flushed = await analytics.FlushAsync();
            Assert.AreEqual(2, flushed);
            Assert.AreEqual(0, analytics.QueuedEventCount);
            Assert.AreEqual(2, memory.Events.Count);
            Assert.AreEqual(1, memory.FlushCount);
            Assert.AreEqual("sess-1", memory.Events[0].SessionId);

            // RecordException appends error breadcrumb and delivers snapshot to providers.
            analytics.RecordException(new InvalidOperationException("Crash!"), "Combat");
            Assert.AreEqual(1, memory.Exceptions.Count);
            Assert.AreEqual("Crash!", memory.Exceptions[0].Breadcrumbs[memory.Exceptions[0].Breadcrumbs.Count - 1].Message);

            // Revoking consent clears pending events and blocks future events.
            analytics.Track("before_revoke");
            Assert.AreEqual(1, analytics.QueuedEventCount);
            analytics.SetConsent(false, clearPendingWhenRevoked: true);
            Assert.AreEqual(0, analytics.QueuedEventCount);
            analytics.Track("after_revoke");
            Assert.AreEqual(0, analytics.QueuedEventCount);
            Assert.AreEqual(0, analytics.Flush());
        }
    }
}
