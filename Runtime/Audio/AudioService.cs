using System;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Audio
{
    /// <summary>
    /// Optional existing scene/prefab audio objects that a project can pass into <see cref="AudioService"/>
    /// to reuse its existing AudioSource setup rather than creating new ones.
    /// </summary>
    public sealed class AudioHostOptions
    {
        public Transform AudioRootParent;
        public AudioSource ExistingPrimaryMusicSource;
        public AudioSource ExistingSecondaryMusicSource;
        public PooledAudioSource ExistingSfxSourcePrefab;
    }

    /// <summary>
    /// Entry point for the Audio module, grouping <see cref="Volume"/>, <see cref="Music"/>,
    /// and <see cref="Sfx"/> under one explicit lifetime owned by <c>FrameworkServices</c>.
    /// </summary>
    public sealed class AudioService : IDisposable
    {
        private readonly GameObject _ownedRootObject;
        private readonly PooledAudioSource _generatedSfxTemplate;
        private readonly ObjectPool<IAudioSourceAdapter> _sfxSourcePool;
        private readonly PoolRegistry _poolRegistry;
        private bool _isDisposed;

        public AudioVolumeController Volume { get; }
        public MusicPlayer Music { get; }
        public MusicPlaylistPlayer Playlist { get; }
        public SfxPlayer Sfx { get; }
        public bool IsDisposed => _isDisposed;

        /// <summary>
        /// Standard Unity runtime constructor. Reuses any existing AudioSources/prefab passed in
        /// <paramref name="hostOptions"/> and creates minimal defaults for any omitted ones.
        /// </summary>
        public AudioService(
            AddressablesAssetLoader assetLoader,
            AudioConfig config = null,
            AudioHostOptions hostOptions = null,
            PoolRegistry poolRegistry = null,
            FrameworkLogger logger = null)
        {
            if (assetLoader == null)
            {
                throw new ArgumentNullException(nameof(assetLoader));
            }

            logger ??= new FrameworkLogger();
            _poolRegistry = poolRegistry;
            Volume = new AudioVolumeController(config);

            Transform parent = hostOptions?.AudioRootParent;
            _ownedRootObject = new GameObject("[Zeff.Audio]");
            if (parent != null)
            {
                _ownedRootObject.transform.SetParent(parent, false);
            }

            AudioSource musicA = hostOptions?.ExistingPrimaryMusicSource != null
                ? hostOptions.ExistingPrimaryMusicSource
                : CreateMusicAudioSource("Music_Primary", _ownedRootObject.transform);

            AudioSource musicB = hostOptions?.ExistingSecondaryMusicSource != null
                ? hostOptions.ExistingSecondaryMusicSource
                : CreateMusicAudioSource("Music_Secondary", _ownedRootObject.transform);

            float defaultFade = config != null ? config.defaultCrossfadeSeconds : 0.5f;
            Music = new MusicPlayer(
                assetLoader,
                Volume,
                new UnityAudioSourceAdapter(musicA),
                new UnityAudioSourceAdapter(musicB),
                defaultFade,
                logger);
            Playlist = new MusicPlaylistPlayer(Music, logger);

            PooledAudioSource sfxTemplate = hostOptions?.ExistingSfxSourcePrefab;
            if (sfxTemplate == null)
            {
                var templateGo = new GameObject("SFX_SourceTemplate");
                templateGo.SetActive(false);
                templateGo.transform.SetParent(_ownedRootObject.transform, false);
                _generatedSfxTemplate = templateGo.AddComponent<PooledAudioSource>();
                sfxTemplate = _generatedSfxTemplate;
            }

            int initialPoolSize = config != null ? config.initialSfxPoolSize : 8;
            int maxPoolSize = config != null ? config.maxSfxPoolSize : 32;

            var sfxContainerGo = new GameObject("[Pool] SFX AudioSources");
            sfxContainerGo.transform.SetParent(_ownedRootObject.transform, false);
            Transform sfxContainer = sfxContainerGo.transform;

            var sfxPoolOptions = new PoolOptions
            {
                PoolName = "[Pool] SFX AudioSources",
                MaxSize = maxPoolSize,
                DuplicateReturnPolicy = PoolDuplicateReturnPolicy.LogWarningAndIgnore,
                CloseActivePolicy = PoolCloseActivePolicy.ForceReturnAndDestroy,
                ResetLocalTransformOnReturn = true
            };

            _sfxSourcePool = new ObjectPool<IAudioSourceAdapter>(
                createFunc: () =>
                {
                    PooledAudioSource instance = UnityEngine.Object.Instantiate(sfxTemplate, sfxContainer);
                    instance.gameObject.SetActive(false);
                    return instance.Adapter;
                },
                onRent: adapter =>
                {
                    if (adapter is UnityAudioSourceAdapter unityAdapter && unityAdapter.Source != null)
                    {
                        unityAdapter.Source.gameObject.SetActive(true);
                        var pooled = unityAdapter.Source.GetComponent<PooledAudioSource>();
                        pooled?.OnRentFromPool();
                    }
                },
                onReturn: adapter =>
                {
                    if (adapter is UnityAudioSourceAdapter unityAdapter && unityAdapter.Source != null)
                    {
                        var pooled = unityAdapter.Source.GetComponent<PooledAudioSource>();
                        pooled?.OnReturnToPool();
                        unityAdapter.Source.gameObject.SetActive(false);
                        unityAdapter.Source.transform.SetParent(sfxContainer, false);
                        unityAdapter.Source.transform.localPosition = Vector3.zero;
                    }
                },
                onDestroy: adapter =>
                {
                    if (adapter is UnityAudioSourceAdapter unityAdapter && unityAdapter.Source != null)
                    {
                        UnityEngine.Object.Destroy(unityAdapter.Source.gameObject);
                    }
                },
                isAlive: static adapter => adapter != null && adapter.IsAlive,
                options: sfxPoolOptions,
                logger: logger);

            _sfxSourcePool.Prewarm(initialPoolSize);
            _poolRegistry?.Register(_sfxSourcePool);

            Sfx = new SfxPlayer(assetLoader, Volume, _sfxSourcePool, ownsSourcePool: true, logger: logger);
        }

        /// <summary>
        /// Dependency-injected constructor intended for automated tests and custom audio backends.
        /// </summary>
        public AudioService(
            AudioVolumeController volumeController,
            MusicPlayer musicPlayer,
            SfxPlayer sfxPlayer)
        {
            Volume = volumeController ?? throw new ArgumentNullException(nameof(volumeController));
            Music = musicPlayer ?? throw new ArgumentNullException(nameof(musicPlayer));
            Playlist = new MusicPlaylistPlayer(Music);
            Sfx = sfxPlayer ?? throw new ArgumentNullException(nameof(sfxPlayer));
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            Music.Tick(unscaledDeltaTime);
            Playlist.Tick(unscaledDeltaTime);
            Sfx.Tick(unscaledDeltaTime);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            if (_sfxSourcePool != null)
            {
                _poolRegistry?.Unregister(_sfxSourcePool);
            }

            Playlist.Stop(fadeOutSeconds: 0f);
            Sfx.Dispose();
            Music.Dispose();

            if (_generatedSfxTemplate != null)
            {
                UnityEngine.Object.Destroy(_generatedSfxTemplate.gameObject);
            }

            if (_ownedRootObject != null)
            {
                UnityEngine.Object.Destroy(_ownedRootObject);
            }
        }

        private static AudioSource CreateMusicAudioSource(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            return source;
        }
    }
}
