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
        [SerializeField] private bool enableInGameDebugOverlay;
        [SerializeField] private KeyCode debugOverlayToggleKey = KeyCode.BackQuote;

        [Header("Audio Configuration & Existing Scene Sources (Optional)")]
        [SerializeField] private AudioConfig audioConfig;
        [SerializeField] private AudioSource existingPrimaryMusicSource;
        [SerializeField] private AudioSource existingSecondaryMusicSource;
        [SerializeField] private PooledAudioSource existingSfxSourcePrefab;

        [Header("UI & Persistence (Optional)")]
        [SerializeField] private Transform uiRoot;
        [SerializeField] private bool blockUiInputDuringTransitions = true;
        [SerializeField] private bool autoLoadAudioSettings;
        [SerializeField] private bool autoSaveAudioSettings;
        [SerializeField] private string audioSettingsSlotKey = AudioSettingsSaveAdapter.DefaultSlotKey;

        private FrameworkServices _services;
        private GameObject _poolsRoot;
        private GameObject _generatedUiRoot;
        private Diagnostics.InGameDebugOverlay _debugOverlay;
        private System.IDisposable _diagnosticsBridgeHandle;
        private System.IDisposable _audioAutoSaveHandle;
        private System.IDisposable _uiInputBridgeHandle;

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

            if (_diagnosticsBridgeHandle != null)
            {
                _diagnosticsBridgeHandle.Dispose();
                _diagnosticsBridgeHandle = null;
            }

            if (_debugOverlay != null)
            {
                Destroy(_debugOverlay);
                _debugOverlay = null;
            }

            if (_uiInputBridgeHandle != null)
            {
                _uiInputBridgeHandle.Dispose();
                _uiInputBridgeHandle = null;
            }

            if (_audioAutoSaveHandle != null)
            {
                _audioAutoSaveHandle.Dispose();
                _audioAutoSaveHandle = null;
            }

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

            if (_generatedUiRoot != null)
            {
                Destroy(_generatedUiRoot);
                _generatedUiRoot = null;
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

            Transform resolvedUiRoot = uiRoot;
            if (resolvedUiRoot == null)
            {
                _generatedUiRoot = new GameObject("[Zeff.UI]");
                _generatedUiRoot.transform.SetParent(transform, false);
                resolvedUiRoot = _generatedUiRoot.transform;
            }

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
                instanceName: gameObject.name,
                uiRoot: resolvedUiRoot);

            _diagnosticsBridgeHandle = FrameworkDiagnosticsBridge.Attach(_services);
            if (enableInGameDebugOverlay)
            {
                _debugOverlay = gameObject.AddComponent<Diagnostics.InGameDebugOverlay>();
                _debugOverlay.ToggleKey = debugOverlayToggleKey;
                _debugOverlay.Initialize(_services.Diagnostics, initialVisibility: false);
            }

            if (blockUiInputDuringTransitions)
            {
                _uiInputBridgeHandle = UIInputBridge.AttachTransitionBlocker(_services.UI, _services.Input);
            }

            string slotKey = string.IsNullOrWhiteSpace(audioSettingsSlotKey)
                ? AudioSettingsSaveAdapter.DefaultSlotKey
                : audioSettingsSlotKey;

            if (autoLoadAudioSettings)
            {
                AudioSettingsSaveAdapter.LoadAndApply(_services.Save, _services.Audio.Volume, slotKey);
            }

            if (autoSaveAudioSettings)
            {
                _audioAutoSaveHandle = AudioSettingsSaveAdapter.AttachAutoSave(_services.Save, _services.Audio.Volume, slotKey);
            }
        }

        private void HandleSceneUnloaded(Scene scene)
        {
            _services?.OnSceneUnloaded(scene);
        }
    }
}
