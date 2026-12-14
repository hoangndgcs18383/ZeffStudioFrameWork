using System;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Bootstrap
{
    /// <summary>
    /// Attaches live metrics and quick diagnostic actions from <see cref="FrameworkServices"/>
    /// into <see cref="FrameworkServices.Diagnostics"/> without coupling <c>Diagnostics</c> to other runtime modules.
    /// </summary>
    public static class FrameworkDiagnosticsBridge
    {
        public static IDisposable Attach(FrameworkServices services)
        {
            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            var bag = new LeaseBag();
            var diag = services.Diagnostics;

            bag.Add(diag.RegisterMetricSection("Core & Assets", list =>
            {
                list.Add(new KeyValuePair<string, string>("Instance", services.InstanceName));
                list.Add(new KeyValuePair<string, string>("Addressables Leases", services.Addressables.ActiveTotalLeaseCount.ToString()));
                list.Add(new KeyValuePair<string, string>("Active Pools", services.Pools.PoolCount.ToString()));
                list.Add(new KeyValuePair<string, string>("Data Tables", services.Data.LoadedTableCount.ToString()));
                list.Add(new KeyValuePair<string, string>("Active Locale", services.Localization.ActiveLocaleCode));
            }));

            bag.Add(diag.RegisterMetricSection("Audio, UI & Flow", list =>
            {
                list.Add(new KeyValuePair<string, string>("BGM", services.Audio.Music.IsPlaying ? services.Audio.Music.CurrentClipName : "<Stopped>"));
                list.Add(new KeyValuePair<string, string>("Playlist", services.Audio.Playlist.IsActive ? services.Audio.Playlist.CurrentTrackName : "<Idle>"));
                list.Add(new KeyValuePair<string, string>("SFX Active / Leases", $"{services.Audio.Sfx.ActivePlaybackCount} / {services.Audio.Sfx.ActiveClipLeaseCount}"));
                list.Add(new KeyValuePair<string, string>("UI Active / Pooled / Toasts", $"{services.UI.ActiveViewCount} / {services.UI.CachedViewCount} / {services.UI.Toasts.ActiveToastCount}"));
                list.Add(new KeyValuePair<string, string>("RedDot Active Nodes", services.RedDot.ActiveBadgeNodeCount.ToString()));
                list.Add(new KeyValuePair<string, string>("Active Tweens", services.Tweens.ActiveTweenCount.ToString()));
                list.Add(new KeyValuePair<string, string>("Time Scale / Paused", $"{services.Time.Scale.EffectiveTimeScale:0.00} / {services.Time.Scale.IsPaused}"));
            }));

            bag.Add(diag.RegisterMetricSection("Networking & Analytics", list =>
            {
                list.Add(new KeyValuePair<string, string>("HTTP In-Flight", services.Network.InFlightRequestCount.ToString()));
                list.Add(new KeyValuePair<string, string>("Texture Leases / Cached", $"{services.Network.ActiveTextureLeaseCount} / {services.Network.CachedTextureCount}"));
                list.Add(new KeyValuePair<string, string>("Analytics Queue / Crumbs", $"{services.Analytics.QueuedEventCount} / {services.Analytics.BreadcrumbCount}"));
                list.Add(new KeyValuePair<string, string>("Analytics Consent", services.Analytics.IsConsentGranted ? "Granted" : "Denied"));
            }));

            bag.Add(diag.RegisterCommand("Clear UI Cache", () => services.UI.ClearCachedViews()));
            bag.Add(diag.RegisterCommand("Dismiss All Toasts", () => services.UI.Toasts.DismissAll()));
            bag.Add(diag.RegisterCommand("Stop All SFX", () => services.Audio.Sfx.StopAll()));
            bag.Add(diag.RegisterCommand("Clear Unused Texture Cache", () => services.Network.ClearUnusedTextureCache()));
            bag.Add(diag.RegisterCommand("Clear RedDot Badges", () => services.RedDot.ClearAll()));
            bag.Add(diag.RegisterCommand("Flush Analytics Queue", () => services.Analytics.Flush()));

            return bag;
        }
    }
}
