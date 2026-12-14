using UnityEngine;
using UnityEngine.SceneManagement;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Bootstrap
{
    /// <summary>
    /// MonoBehaviour host that creates, ticks, and disposes a <see cref="FrameworkServices"/> instance.
    /// Place this on a root GameObject in your startup/bootstrap scene (or per-scene with
    /// <see cref="dontDestroyOnLoad"/> disabled) and wire references to callers or your DI container.
    /// </summary>
    public sealed class FrameworkBootstrap : MonoBehaviour
    {
        [Header("Lifecycle")]
        [Tooltip("Keep this bootstrap host alive across scene loads.")]
        [SerializeField] private bool dontDestroyOnLoad = true;

        [Tooltip("Automatically dispose scene-tagged pools in PoolRegistry when their scene unloads.")]
        [SerializeField] private bool disposeScenePoolsOnUnload = true;

        [Header("Diagnostics")]
        [SerializeField] private FrameworkLogLevel logLevel = FrameworkLogLevel.Warning;

        [Header("Audio Configuration & Existing Scene Sources (Optional)")]
        [SerializeField] private AudioConfig audioConfig;
        [SerializeField] private AudioSource existingPrimaryMusicSource;
        [SerializeField] private AudioSource existingSecondaryMusicSource;
        [SerializeField] private PooledAudioSource existingSfxSourcePrefab;

        private FrameworkServices _services;
        private GameObject _poolsRoot;

        /// <summary>
        /// Accesses the hosted <see cref="FrameworkServices"/>. Lazily initializes if accessed
        /// before Awake due to Unity script execution order.
        /// </summary>
        public FrameworkServices Services
        {
            get
            {
                EnsureInitialized();
                return _services;
            }
        }

        private void Awake()
        {
            if (dontDestroyOnLoad)
            {
                DontDestroyOnLoad(gameObject);
            }

            EnsureInitialized();
        }

        private void OnEnable()
        {
            if (disposeScenePoolsOnUnload)
            {
                SceneManager.sceneUnloaded += HandleSceneUnloaded;
            }
        }

        private void OnDisable()
        {
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
        }

        private void Update()
        {
            if (_services != null && !_services.IsDisposed)
            {
                _services.Tick(Time.unscaledDeltaTime);
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;

            if (_services != null)
            {
                _services.Dispose();
                _services = null;
            }

            if (_poolsRoot != null)
            {
                Destroy(_poolsRoot);
                _poolsRoot = null;
            }
        }

        public void EnsureInitialized()
        {
            if (_services != null)
            {
                return;
            }

            _poolsRoot = new GameObject("[Zeff.Pools]");
            _poolsRoot.transform.SetParent(transform, false);

            var audioHostOptions = new AudioHostOptions
            {
                AudioRootParent = transform,
                ExistingPrimaryMusicSource = existingPrimaryMusicSource,
                ExistingSecondaryMusicSource = existingSecondaryMusicSource,
                ExistingSfxSourcePrefab = existingSfxSourcePrefab
            };

            _services = new FrameworkServices(
                audioConfig: audioConfig,
                audioHostOptions: audioHostOptions,
                defaultPoolContainerRoot: _poolsRoot.transform,
                logLevel: logLevel,
                instanceName: gameObject.name);
        }

        private void HandleSceneUnloaded(Scene scene)
        {
            _services?.OnSceneUnloaded(scene);
        }
    }
}
