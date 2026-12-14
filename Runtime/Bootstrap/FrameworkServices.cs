using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Analytics;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Data;
using ZeffStudio.Framework.Diagnostics;
using ZeffStudio.Framework.InputRouting;
using ZeffStudio.Framework.Localization;
using ZeffStudio.Framework.Messaging;
using ZeffStudio.Framework.Networking;
using ZeffStudio.Framework.Pooling;
using ZeffStudio.Framework.RedDot;
using ZeffStudio.Framework.Save;
using ZeffStudio.Framework.SceneFlow;
using ZeffStudio.Framework.Sequencing;
using ZeffStudio.Framework.Timing;
using ZeffStudio.Framework.Tweening;
using ZeffStudio.Framework.UI;

namespace ZeffStudio.Framework.Bootstrap
{
    /// <summary>
    /// Explicit composition root owning all core runtime framework services.
    /// <para>
    /// Creation order (dependencies first):
    /// 1. <see cref="Events"/>
    /// 2. <see cref="Diagnostics"/> (captures logs for in-game overlay)
    /// 3. <see cref="Analytics"/>
    /// 4. <see cref="Save"/>
    /// 5. <see cref="RedDot"/>
    /// 6. <see cref="Time"/>
    /// 7. <see cref="Tweens"/> (depends on Time)
    /// 8. <see cref="Input"/>
    /// 9. <see cref="Sequences"/> (depends on Time)
    /// 10. <see cref="Network"/>
    /// 11. <see cref="Addressables"/>
    /// 12. <see cref="Localization"/> (depends on Addressables)
    /// 13. <see cref="Data"/> (depends on Addressables)
    /// 14. <see cref="Pools"/> (depends on Addressables)
    /// 15. <see cref="Audio"/> (depends on Addressables and Pools)
    /// 16. <see cref="SceneFlow"/> (depends on Pools)
    /// 17. <see cref="UI"/> (depends on Addressables)
    /// </para>
    /// <para>
    /// Disposal order (strict reverse):
    /// 1. <see cref="UI"/> (releases active, dialog, pooled &amp; toast leases before Addressables shuts down)
    /// 2. <see cref="SceneFlow"/> (releases tracked scene handles while Pools &amp; Addressables are alive)
    /// 3. <see cref="Audio"/> (stops playback/playlist, returns SFX sources, releases audio clip leases)
    /// 4. <see cref="Pools"/> (destroys active &amp; idle instances, releases Addressables prefab leases)
    /// 5. <see cref="Data"/> (releases loaded data table Addressables leases before Addressables shuts down)
    /// 6. <see cref="Localization"/> (releases active/fallback locale Addressables leases before Addressables shuts down)
    /// 7. <see cref="Addressables"/> (cancels in-flight loads, releases remaining tracked leases)
    /// 8. <see cref="Network"/> (aborts in-flight HTTP requests, destroys cached/active TextureLeases)
    /// 9. <see cref="Sequences"/> (cancels queued &amp; active sequence commands before Time shuts down)
    /// 10. <see cref="Input"/> (resets channels and disposes block/context observables)
    /// 11. <see cref="Tweens"/> (cancels active tweens before Time shuts down)
    /// 12. <see cref="Time"/> (cancels timers, resets timeScale &amp; releases pause locks)
    /// 13. <see cref="RedDot"/> (clears badge nodes and reactive listeners)
    /// 14. <see cref="Analytics"/> (clears pending queue, breadcrumbs &amp; providers)
    /// 15. <see cref="Diagnostics"/> (clears sections, commands &amp; log ring buffer)
    /// 16. <see cref="Events"/> (clears subscriptions so listeners are released)
    /// </para>
    /// No runtime Singleton is exposed; inject or hold a reference to this instance explicitly.
    /// </summary>
    public sealed class FrameworkServices : IDisposable
    {
        private bool _isDisposed;

        public string InstanceName { get; }
        public FrameworkLogger Logger { get; }
        public EventBus Events { get; }
        public DiagnosticsOverlayService Diagnostics { get; }
        public AnalyticsService Analytics { get; }
        public SaveService Save { get; }
        public RedDotService RedDot { get; }
        public TimeService Time { get; }
        public TweenService Tweens { get; }
        public InputContextService Input { get; }
        public AsyncCommandQueue Sequences { get; }
        public HttpClientService Network { get; }
        public AddressablesAssetLoader Addressables { get; }
        public LocalizationService Localization { get; }
        public DataRegistry Data { get; }
        public PoolRegistry Pools { get; }
        public AudioService Audio { get; }
        public SceneFlowService SceneFlow { get; }
        public UIManager UI { get; }
        public bool IsDisposed => _isDisposed;

        public FrameworkServices(
            AudioConfig audioConfig = null,
            AudioHostOptions audioHostOptions = null,
            Transform defaultPoolContainerRoot = null,
            FrameworkLogLevel logLevel = FrameworkLogLevel.Warning,
            IAddressablesBackend addressablesBackend = null,
            IFrameworkLogSink logSink = null,
            string instanceName = "Default",
            ISaveStorage saveStorage = null,
            ISceneBackend sceneBackend = null,
            Transform uiRoot = null,
            IUIViewHostAdapter uiHostAdapter = null,
            ITimeScaleSink timeScaleSink = null,
            InputChannelMask baseInputChannels = InputChannelMask.All,
            IHttpTransport httpTransport = null)
        {
            InstanceName = string.IsNullOrEmpty(instanceName) ? "Default" : instanceName;

            var logBuffer = new DiagnosticsLogBuffer(128, logSink);
            Diagnostics = new DiagnosticsOverlayService(frameSampleWindow: 60, logBuffer: logBuffer);
            Logger = new FrameworkLogger(logLevel, logBuffer);

            // 1. Messaging (no internal dependencies)
            Events = new EventBus(Logger);

            // 3. Analytics & Breadcrumbs (no internal dependencies)
            Analytics = new AnalyticsService(Logger);

            // 4. Save (no internal dependencies)
            Save = new SaveService(saveStorage, null, Logger);

            // 5. Red Dot tree (depends on Observables)
            RedDot = new RedDotService(Logger);

            // 6. Time (no internal dependencies)
            Time = new TimeService(timeScaleSink, Logger);

            // 7. Tweening (depends on Time)
            Tweens = new TweenService(Time, Logger);

            // 8. Input (depends on Observables)
            Input = new InputContextService(baseInputChannels, Logger);

            // 9. Sequencing (depends on Time)
            Sequences = new AsyncCommandQueue(Time, Logger);

            // 10. Networking (no internal dependencies)
            Network = new HttpClientService(httpTransport, Logger);

            // 11. Addressables (no internal dependencies)
            Addressables = new AddressablesAssetLoader(addressablesBackend, Logger);

            // 12. Localization (depends on Addressables & Observables)
            Localization = new LocalizationService(Addressables, Logger);

            // 13. Data Registry (depends on Addressables)
            Data = new DataRegistry(Addressables, Logger);

            // 14. Pooling (depends on Addressables)
            Pools = new PoolRegistry(Addressables, defaultPoolContainerRoot, Logger);

            // 15. Audio (depends on Addressables & Pooling)
            Audio = new AudioService(Addressables, audioConfig, audioHostOptions, Pools, Logger);

            // 16. SceneFlow (depends on Pools)
            SceneFlow = new SceneFlowService(Pools, sceneBackend, Logger);

            // 17. UI (depends on Addressables)
            UI = new UIManager(Addressables, uiRoot, uiHostAdapter, Logger);

            FrameworkDebugRegistry.Register(this);
        }

        /// <summary>
        /// Custom/test constructor accepting pre-built services in explicit ownership order.
        /// Optional Batch 1/2/4/5/6 services default to fresh instances when omitted.
        /// </summary>
        public FrameworkServices(
            FrameworkLogger logger,
            AddressablesAssetLoader addressables,
            PoolRegistry pools,
            AudioService audio,
            string instanceName = "Custom",
            EventBus events = null,
            SaveService save = null,
            SceneFlowService sceneFlow = null,
            UIManager ui = null,
            TimeService time = null,
            InputContextService input = null,
            AsyncCommandQueue sequences = null,
            DataRegistry data = null,
            RedDotService redDot = null,
            TweenService tweens = null,
            LocalizationService localization = null,
            DiagnosticsOverlayService diagnostics = null,
            AnalyticsService analytics = null,
            HttpClientService network = null)
        {
            InstanceName = string.IsNullOrEmpty(instanceName) ? "Custom" : instanceName;
            Logger = logger ?? new FrameworkLogger();
            Events = events ?? new EventBus(Logger);
            Diagnostics = diagnostics ?? new DiagnosticsOverlayService();
            Analytics = analytics ?? new AnalyticsService(Logger);
            Save = save ?? new SaveService(logger: Logger);
            RedDot = redDot ?? new RedDotService(Logger);
            Time = time ?? new TimeService(logger: Logger);
            Tweens = tweens ?? new TweenService(Time, Logger);
            Input = input ?? new InputContextService(logger: Logger);
            Sequences = sequences ?? new AsyncCommandQueue(Time, Logger);
            Network = network ?? new HttpClientService(logger: Logger);
            Addressables = addressables ?? throw new ArgumentNullException(nameof(addressables));
            Localization = localization ?? new LocalizationService(Addressables, Logger);
            Data = data ?? new DataRegistry(Addressables, Logger);
            Pools = pools ?? throw new ArgumentNullException(nameof(pools));
            Audio = audio ?? throw new ArgumentNullException(nameof(audio));
            SceneFlow = sceneFlow ?? new SceneFlowService(Pools, logger: Logger);
            UI = ui ?? new UIManager(Addressables, logger: Logger);

            FrameworkDebugRegistry.Register(this);
        }

        public AsyncSequenceBuilder CreateSequence() => new AsyncSequenceBuilder(Time, Logger);

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            Diagnostics.Tick(unscaledDeltaTime);
            Time.Tick(unscaledDeltaTime);
            Tweens.Tick(unscaledDeltaTime);
            Addressables.Tick(unscaledDeltaTime);
            Audio.Tick(unscaledDeltaTime);
            SceneFlow.Tick(unscaledDeltaTime);
            UI.Tick(unscaledDeltaTime);
        }

        public void OnSceneUnloaded(Scene scene)
        {
            if (_isDisposed)
            {
                return;
            }

            Pools.DisposePoolsForScene(scene);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            FrameworkDebugRegistry.Unregister(this);

            // Strict reverse dependency teardown:
            // UI -> SceneFlow -> Audio -> Pools -> Data -> Localization -> Addressables -> Network ->
            // Sequences -> Input -> Tweens -> Time -> RedDot -> Analytics -> Diagnostics -> Events.
            UI.Dispose();
            SceneFlow.Dispose();
            Audio.Dispose();
            Pools.Dispose();
            Data.Dispose();
            Localization.Dispose();
            Addressables.Dispose();
            Network.Dispose();
            Sequences.Dispose();
            Input.Dispose();
            Tweens.Dispose();
            Time.Dispose();
            RedDot.Dispose();
            Analytics.Dispose();
            Diagnostics.Dispose();
            Events.Dispose();
        }
    }

    /// <summary>
    /// Editor-only diagnostic registry allowing the Framework Debugger window to inspect live
    /// <see cref="FrameworkServices"/> instances without exposing a runtime Singleton API.
    /// </summary>
    public static class FrameworkDebugRegistry
    {
        private static readonly List<FrameworkServices> ActiveInstances = new List<FrameworkServices>();

        public static IReadOnlyList<FrameworkServices> Instances => ActiveInstances;

        internal static void Register(FrameworkServices services)
        {
#if UNITY_EDITOR
            if (services != null && !ActiveInstances.Contains(services))
            {
                ActiveInstances.Add(services);
            }
#endif
        }

        internal static void Unregister(FrameworkServices services)
        {
#if UNITY_EDITOR
            ActiveInstances.Remove(services);
#endif
        }
    }
}
