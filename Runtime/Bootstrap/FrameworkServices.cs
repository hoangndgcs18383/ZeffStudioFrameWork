using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Bootstrap
{
    /// <summary>
    /// Explicit composition root owning all core runtime framework services.
    /// <para>
    /// Creation order (dependencies first):
    /// 1. <see cref="Addressables"/>
    /// 2. <see cref="Pools"/> (depends on Addressables)
    /// 3. <see cref="Audio"/> (depends on Addressables and Pools)
    /// </para>
    /// <para>
    /// Disposal order (strict reverse):
    /// 1. <see cref="Audio"/> (stops playback, returns SFX sources, releases audio clip leases)
    /// 2. <see cref="Pools"/> (destroys active &amp; idle instances, releases Addressables prefab leases)
    /// 3. <see cref="Addressables"/> (cancels in-flight loads, releases remaining tracked leases)
    /// </para>
    /// No runtime Singleton is exposed; inject or hold a reference to this instance explicitly.
    /// </summary>
    public sealed class FrameworkServices : IDisposable
    {
        private bool _isDisposed;

        public string InstanceName { get; }
        public FrameworkLogger Logger { get; }
        public AddressablesAssetLoader Addressables { get; }
        public PoolRegistry Pools { get; }
        public AudioService Audio { get; }
        public bool IsDisposed => _isDisposed;

        public FrameworkServices(
            AudioConfig audioConfig = null,
            AudioHostOptions audioHostOptions = null,
            Transform defaultPoolContainerRoot = null,
            FrameworkLogLevel logLevel = FrameworkLogLevel.Warning,
            IAddressablesBackend addressablesBackend = null,
            IFrameworkLogSink logSink = null,
            string instanceName = "Default")
        {
            InstanceName = string.IsNullOrEmpty(instanceName) ? "Default" : instanceName;
            Logger = new FrameworkLogger(logLevel, logSink);

            // 1. Addressables (no internal dependencies)
            Addressables = new AddressablesAssetLoader(addressablesBackend, Logger);

            // 2. Pooling (depends on Addressables)
            Pools = new PoolRegistry(Addressables, defaultPoolContainerRoot, Logger);

            // 3. Audio (depends on Addressables & Pooling)
            Audio = new AudioService(Addressables, audioConfig, audioHostOptions, Pools, Logger);

            FrameworkDebugRegistry.Register(this);
        }

        /// <summary>
        /// Custom/test constructor accepting pre-built services in explicit ownership order.
        /// </summary>
        public FrameworkServices(
            FrameworkLogger logger,
            AddressablesAssetLoader addressables,
            PoolRegistry pools,
            AudioService audio,
            string instanceName = "Custom")
        {
            InstanceName = string.IsNullOrEmpty(instanceName) ? "Custom" : instanceName;
            Logger = logger ?? new FrameworkLogger();
            Addressables = addressables ?? throw new ArgumentNullException(nameof(addressables));
            Pools = pools ?? throw new ArgumentNullException(nameof(pools));
            Audio = audio ?? throw new ArgumentNullException(nameof(audio));

            FrameworkDebugRegistry.Register(this);
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            Audio.Tick(unscaledDeltaTime);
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

            // Strict reverse dependency teardown: Audio -> Pools -> Addressables.
            Audio.Dispose();
            Pools.Dispose();
            Addressables.Dispose();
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
