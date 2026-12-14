using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Messaging;
using ZeffStudio.Framework.Pooling;
using ZeffStudio.Framework.Save;
using ZeffStudio.Framework.SceneFlow;
using ZeffStudio.Framework.Timing;
using ZeffStudio.Framework.UI;

namespace ZeffStudio.Framework.Bootstrap
{
    /// <summary>
    /// Explicit composition root owning all core runtime framework services.
    /// <para>
    /// Creation order (dependencies first):
    /// 1. <see cref="Events"/>
    /// 2. <see cref="Save"/>
    /// 3. <see cref="Time"/>
    /// 4. <see cref="Addressables"/>
    /// 5. <see cref="Pools"/> (depends on Addressables)
    /// 6. <see cref="Audio"/> (depends on Addressables and Pools)
    /// 7. <see cref="SceneFlow"/> (depends on Pools)
    /// 8. <see cref="UI"/> (depends on Addressables)
    /// </para>
    /// <para>
    /// Disposal order (strict reverse):
    /// 1. <see cref="UI"/> (releases active &amp; cached view leases before Addressables shuts down)
    /// 2. <see cref="SceneFlow"/> (releases tracked scene handles while Pools &amp; Addressables are alive)
    /// 3. <see cref="Audio"/> (stops playback, returns SFX sources, releases audio clip leases)
    /// 4. <see cref="Pools"/> (destroys active &amp; idle instances, releases Addressables prefab leases)
    /// 5. <see cref="Addressables"/> (cancels in-flight loads, releases remaining tracked leases)
    /// 6. <see cref="Time"/> (cancels timers, resets timeScale &amp; releases pause locks)
    /// 7. <see cref="Events"/> (clears subscriptions so listeners are released)
    /// </para>
    /// No runtime Singleton is exposed; inject or hold a reference to this instance explicitly.
    /// </summary>
    public sealed class FrameworkServices : IDisposable
    {
        private bool _isDisposed;

        public string InstanceName { get; }
        public FrameworkLogger Logger { get; }
        public EventBus Events { get; }
        public SaveService Save { get; }
        public TimeService Time { get; }
        public AddressablesAssetLoader Addressables { get; }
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
            ITimeScaleSink timeScaleSink = null)
        {
            InstanceName = string.IsNullOrEmpty(instanceName) ? "Default" : instanceName;
            Logger = new FrameworkLogger(logLevel, logSink);

            // 1. Messaging (no internal dependencies)
            Events = new EventBus(Logger);

            // 2. Save (no internal dependencies)
            Save = new SaveService(saveStorage, null, Logger);

            // 3. Time (no internal dependencies)
            Time = new TimeService(timeScaleSink, Logger);

            // 4. Addressables (no internal dependencies)
            Addressables = new AddressablesAssetLoader(addressablesBackend, Logger);

            // 5. Pooling (depends on Addressables)
            Pools = new PoolRegistry(Addressables, defaultPoolContainerRoot, Logger);

            // 6. Audio (depends on Addressables & Pooling)
            Audio = new AudioService(Addressables, audioConfig, audioHostOptions, Pools, Logger);

            // 7. SceneFlow (depends on Pools)
            SceneFlow = new SceneFlowService(Pools, sceneBackend, Logger);

            // 8. UI (depends on Addressables)
            UI = new UIManager(Addressables, uiRoot, uiHostAdapter, Logger);

            FrameworkDebugRegistry.Register(this);
        }

        /// <summary>
        /// Custom/test constructor accepting pre-built services in explicit ownership order.
        /// Optional Batch 1/2 services default to fresh instances when omitted.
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
            TimeService time = null)
        {
            InstanceName = string.IsNullOrEmpty(instanceName) ? "Custom" : instanceName;
            Logger = logger ?? new FrameworkLogger();
            Events = events ?? new EventBus(Logger);
            Save = save ?? new SaveService(logger: Logger);
            Time = time ?? new TimeService(logger: Logger);
            Addressables = addressables ?? throw new ArgumentNullException(nameof(addressables));
            Pools = pools ?? throw new ArgumentNullException(nameof(pools));
            Audio = audio ?? throw new ArgumentNullException(nameof(audio));
            SceneFlow = sceneFlow ?? new SceneFlowService(Pools, logger: Logger);
            UI = ui ?? new UIManager(Addressables, logger: Logger);

            FrameworkDebugRegistry.Register(this);
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            Time.Tick(unscaledDeltaTime);
            Addressables.Tick(unscaledDeltaTime);
            Audio.Tick(unscaledDeltaTime);
            SceneFlow.Tick(unscaledDeltaTime);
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

            // Strict reverse dependency teardown: UI -> SceneFlow -> Audio -> Pools -> Addressables -> Time -> Events.
            UI.Dispose();
            SceneFlow.Dispose();
            Audio.Dispose();
            Pools.Dispose();
            Addressables.Dispose();
            Time.Dispose();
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
