using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Audio;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Audio
{
    /// <summary>
    /// Dedicated Background Music (BGM) player supporting crossfades, injected existing
    /// <see cref="AudioSource"/>s, and Addressables-loaded clips.
    /// <para>
    /// Resource ownership guarantee:
    /// - Each channel owns its <see cref="AssetLease{AudioClip}"/>.
    /// - During a crossfade, BOTH outgoing and incoming leases remain alive; the outgoing clip's
    ///   lease is released only after fade-out completes and playback stops.
    /// - Starting a new async track cancels any still-loading previous track so its handle releases immediately.
    /// </para>
    /// </summary>
    public sealed class MusicPlayer : IDisposable
    {
        private const string LogModule = "Audio.Music";

        private readonly AddressablesAssetLoader _assetLoader;
        private readonly AudioVolumeController _volumeController;
        private readonly FrameworkLogger _logger;
        private readonly float _defaultFadeSeconds;

        private readonly ChannelState _channelA;
        private readonly ChannelState _channelB;
        private ChannelState _activeChannel;
        private ChannelState _fadingOutChannel;

        private CancellationTokenSource _inFlightLoadCts;
        private readonly List<DuckEntry> _duckLeases = new List<DuckEntry>();
        private float _currentDuckMultiplier = 1f;
        private float _targetDuckMultiplier = 1f;
        private float _duckFadeSpeed;
        private bool _isPaused;
        private bool _isDisposed;

        public bool IsPlaying => !_isDisposed && _activeChannel.Source.IsPlaying;
        public bool HasActiveClip => !_isDisposed && _activeChannel.HasClip;
        public bool IsPaused => _isPaused;
        public bool IsCrossfading => _fadingOutChannel.IsFadingOut;
        public float CurrentDuckMultiplier => _currentDuckMultiplier;
        public string CurrentClipName => _activeChannel.ClipName;
        public int ActiveClipLeaseCount =>
            (_channelA.ClipLease != null && !_channelA.ClipLease.IsReleased ? 1 : 0) +
            (_channelB.ClipLease != null && !_channelB.ClipLease.IsReleased ? 1 : 0);

        public MusicPlayer(
            AddressablesAssetLoader assetLoader,
            AudioVolumeController volumeController,
            IAudioSourceAdapter primarySource,
            IAudioSourceAdapter secondarySource = null,
            float defaultFadeSeconds = 0.5f,
            FrameworkLogger logger = null)
        {
            _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
            _volumeController = volumeController ?? throw new ArgumentNullException(nameof(volumeController));
            if (primarySource == null)
            {
                throw new ArgumentNullException(nameof(primarySource));
            }

            _defaultFadeSeconds = Mathf.Max(0f, defaultFadeSeconds);
            _logger = logger ?? new FrameworkLogger();

            _channelA = new ChannelState(primarySource);
            _channelB = new ChannelState(secondarySource);
            _activeChannel = _channelA;
            _fadingOutChannel = _channelB;

            _volumeController.VolumeChanged += RefreshChannelVolumes;
        }

        /// <summary>
        /// Plays a direct (caller-owned) <see cref="AudioClip"/> as background music.
        /// </summary>
        public void Play(AudioClip clip, MusicPlayOptions? options = null)
        {
            ThrowIfDisposed();
            CancelInFlightLoad();

            if (clip == null)
            {
                _logger.Warning(LogModule, "Play called with null AudioClip.");
                return;
            }

            StartChannelPlayback(clip, ownedLease: null, options ?? MusicPlayOptions.Default);
        }

        /// <summary>
        /// Loads an <see cref="AudioClip"/> via Addressables and plays it as background music.
        /// MusicPlayer takes ownership of the resulting <see cref="AssetLease{AudioClip}"/> and
        /// releases it when the track stops or finishes fading out.
        /// </summary>
        public Task PlayAsync(object addressablesKey, MusicPlayOptions? options = null, CancellationToken cancellationToken = default)
        {
            var tcs = new TaskCompletionSource<bool>();
            BeginPlayAddressable(
                addressablesKey,
                options ?? MusicPlayOptions.Default,
                cancellationToken,
                onStarted: () => tcs.TrySetResult(true),
                onFailed: ex => tcs.TrySetException(ex),
                onCanceled: () => tcs.TrySetCanceled());
            return tcs.Task;
        }

        public Task PlayCueAsync(AudioCue cue, MusicPlayOptions? optionsOverride = null, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (cue == null)
            {
                throw new ArgumentNullException(nameof(cue));
            }

            MusicPlayOptions resolved = optionsOverride ?? new MusicPlayOptions
            {
                Volume = cue.volume,
                Loop = cue.loop,
                FadeSeconds = -1f,
                MixerGroupOverride = cue.mixerGroupOverride
            };

            if (cue.HasDirectClip)
            {
                Play(cue.directClip, resolved);
                return Task.CompletedTask;
            }

            if (cue.HasAddressableClip)
            {
                return PlayAsync(cue.addressableClip, resolved, cancellationToken);
            }

            _logger.Warning(LogModule, $"AudioCue '{cue.name}' has neither a directClip nor a valid addressableClip.");
            return Task.CompletedTask;
        }

        /// <summary>
        /// Callback-driven Addressables play entry point shared by Task API and optional UniTask extensions.
        /// </summary>
        public void BeginPlayAddressable(
            object addressablesKey,
            MusicPlayOptions options,
            CancellationToken cancellationToken,
            Action onStarted,
            Action<Exception> onFailed,
            Action onCanceled)
        {
            if (_isDisposed)
            {
                onFailed?.Invoke(new ObjectDisposedException(nameof(MusicPlayer)));
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                onCanceled?.Invoke();
                return;
            }

            // Cancel any previous music load so a slow earlier request can never overwrite this newer track.
            CancelInFlightLoad();

            CancellationTokenSource requestCts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : new CancellationTokenSource();
            _inFlightLoadCts = requestCts;

            PendingAddressablesOperation<AssetLease<AudioClip>> pending =
                _assetLoader.BeginLoadAsset<AudioClip>(addressablesKey, requestCts.Token);

            pending.Subscribe(
                onSucceeded: lease =>
                {
                    if (_isDisposed || requestCts.IsCancellationRequested || !ReferenceEquals(_inFlightLoadCts, requestCts))
                    {
                        lease.Release();
                        CleanupRequestCts(requestCts);
                        onCanceled?.Invoke();
                        return;
                    }

                    CleanupRequestCts(requestCts);
                    StartChannelPlayback(lease.Asset, lease, options);
                    onStarted?.Invoke();
                },
                onFailed: error =>
                {
                    CleanupRequestCts(requestCts);
                    onFailed?.Invoke(error);
                },
                onCanceled: () =>
                {
                    CleanupRequestCts(requestCts);
                    onCanceled?.Invoke();
                });
        }

        public void Pause()
        {
            if (_isDisposed || _isPaused)
            {
                return;
            }

            _isPaused = true;
            _activeChannel.Source?.Pause();
            _fadingOutChannel.Source?.Pause();
        }

        public void Resume()
        {
            if (_isDisposed || !_isPaused)
            {
                return;
            }

            _isPaused = false;
            if (_activeChannel.HasClip)
            {
                _activeChannel.Source?.UnPause();
            }

            if (_fadingOutChannel.IsFadingOut)
            {
                _fadingOutChannel.Source?.UnPause();
            }
        }

        public void Stop(float fadeOutSeconds = 0f)
        {
            if (_isDisposed)
            {
                return;
            }

            CancelInFlightLoad();
            _isPaused = false;

            if (fadeOutSeconds <= 0f)
            {
                StopAndReleaseChannel(_activeChannel);
                StopAndReleaseChannel(_fadingOutChannel);
                return;
            }

            StopAndReleaseChannel(_fadingOutChannel);
            if (_activeChannel.HasClip)
            {
                _activeChannel.BeginFadeOut(fadeOutSeconds);
            }
        }

        /// <summary>
        /// Acquires an idempotent ducking lease that smoothly lowers BGM volume while active
        /// (for example during dialogue or critical alerts). Releasing all active duck leases
        /// restores BGM volume smoothly back to 1.0.
        /// </summary>
        public MusicDuckLease AcquireDuckLease(float duckScale = 0.3f, float fadeSeconds = 0.15f)
        {
            if (_isDisposed)
            {
                return new MusicDuckLease(null);
            }

            DuckEntry entry = null;
            var lease = new MusicDuckLease(() => ReleaseDuckEntry(entry, fadeSeconds));
            entry = new DuckEntry(Mathf.Clamp01(duckScale), fadeSeconds);
            _duckLeases.Add(entry);
            RecalculateDuckTarget(fadeSeconds);
            return lease;
        }

        /// <summary>
        /// Advances music fade-in, fade-out, and ducking transitions. Called each frame from <c>AudioService.Tick</c>.
        /// </summary>
        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed || unscaledDeltaTime <= 0f)
            {
                return;
            }

            if (!Mathf.Approximately(_currentDuckMultiplier, _targetDuckMultiplier))
            {
                if (_duckFadeSpeed <= 0f)
                {
                    _currentDuckMultiplier = _targetDuckMultiplier;
                }
                else
                {
                    float step = _duckFadeSpeed * unscaledDeltaTime;
                    if (_currentDuckMultiplier < _targetDuckMultiplier)
                    {
                        _currentDuckMultiplier = Mathf.Min(_targetDuckMultiplier, _currentDuckMultiplier + step);
                    }
                    else
                    {
                        _currentDuckMultiplier = Mathf.Max(_targetDuckMultiplier, _currentDuckMultiplier - step);
                    }
                }

                RefreshChannelVolumes();
            }

            if (_isPaused)
            {
                return;
            }

            UpdateChannelFade(_activeChannel, unscaledDeltaTime);
            UpdateChannelFade(_fadingOutChannel, unscaledDeltaTime);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _volumeController.VolumeChanged -= RefreshChannelVolumes;
            _duckLeases.Clear();
            _currentDuckMultiplier = 1f;
            _targetDuckMultiplier = 1f;
            CancelInFlightLoad();
            StopAndReleaseChannel(_activeChannel);
            StopAndReleaseChannel(_fadingOutChannel);
        }

        private void StartChannelPlayback(AudioClip clip, AssetLease<AudioClip> ownedLease, MusicPlayOptions options)
        {
            _isPaused = false;
            float fadeDuration = options.FadeSeconds < 0f ? _defaultFadeSeconds : options.FadeSeconds;
            bool canCrossfade = fadeDuration > 0f && _fadingOutChannel.Source != null && _activeChannel.HasClip;

            if (canCrossfade)
            {
                // Finish any older fading-out channel immediately before swapping channels.
                StopAndReleaseChannel(_fadingOutChannel);

                ChannelState previousActive = _activeChannel;
                _activeChannel = _fadingOutChannel;
                _fadingOutChannel = previousActive;
                _fadingOutChannel.BeginFadeOut(fadeDuration);
            }
            else
            {
                StopAndReleaseChannel(_activeChannel);
                StopAndReleaseChannel(_fadingOutChannel);
            }

            AudioMixerGroup targetGroup = options.MixerGroupOverride != null
                ? options.MixerGroupOverride
                : _volumeController.MusicGroup;

            IAudioSourceAdapter source = _activeChannel.Source;
            source.OutputAudioMixerGroup = targetGroup;
            source.Clip = clip;
            source.Loop = options.Loop;
            source.Pitch = 1f;
            source.SpatialBlend = 0f;

            _activeChannel.AssignClip(clip, ownedLease, Mathf.Clamp01(options.Volume));
            if (fadeDuration > 0f)
            {
                _activeChannel.BeginFadeIn(fadeDuration);
            }
            else
            {
                _activeChannel.SetFullFadeWeight();
            }

            ApplyChannelVolume(_activeChannel);
            source.Play();
        }

        private void UpdateChannelFade(ChannelState channel, float dt)
        {
            if (channel == null || !channel.HasClip)
            {
                return;
            }

            if (channel.IsFadingIn)
            {
                channel.AdvanceFade(dt);
                ApplyChannelVolume(channel);
            }
            else if (channel.IsFadingOut)
            {
                channel.AdvanceFade(dt);
                ApplyChannelVolume(channel);
                if (channel.FadeWeight <= 0f)
                {
                    // Fade-out completed: only now stop source and release its Addressables clip lease.
                    StopAndReleaseChannel(channel);
                }
            }
        }

        private void RefreshChannelVolumes()
        {
            ApplyChannelVolume(_activeChannel);
            ApplyChannelVolume(_fadingOutChannel);
        }

        private void ApplyChannelVolume(ChannelState channel)
        {
            if (channel?.Source == null || !channel.Source.IsAlive)
            {
                return;
            }

            channel.Source.Volume =
                channel.BaseVolume
                * channel.FadeWeight
                * _currentDuckMultiplier
                * _volumeController.MusicSourceScale;
        }

        private void ReleaseDuckEntry(DuckEntry entry, float fadeSeconds)
        {
            if (entry != null && _duckLeases.Remove(entry))
            {
                RecalculateDuckTarget(fadeSeconds);
            }
        }

        private void RecalculateDuckTarget(float fadeSeconds)
        {
            float target = 1f;
            for (int i = 0; i < _duckLeases.Count; i++)
            {
                if (_duckLeases[i].Scale < target)
                {
                    target = _duckLeases[i].Scale;
                }
            }

            _targetDuckMultiplier = target;
            if (fadeSeconds <= 0f)
            {
                _duckFadeSpeed = 0f;
                _currentDuckMultiplier = target;
                RefreshChannelVolumes();
            }
            else
            {
                float distance = Mathf.Abs(_currentDuckMultiplier - target);
                _duckFadeSpeed = distance / fadeSeconds;
            }
        }

        public sealed class MusicDuckLease : IDisposable
        {
            private Action _release;
            private bool _isReleased;

            public bool IsReleased => _isReleased;

            internal MusicDuckLease(Action release)
            {
                _release = release;
                _isReleased = release == null;
            }

            public void Release()
            {
                if (_isReleased)
                {
                    return;
                }

                _isReleased = true;
                Action release = _release;
                _release = null;
                release?.Invoke();
            }

            public void Dispose() => Release();
        }

        private sealed class DuckEntry
        {
            public readonly float Scale;
            public readonly float FadeSeconds;

            public DuckEntry(float scale, float fadeSeconds)
            {
                Scale = scale;
                FadeSeconds = fadeSeconds;
            }
        }

        private static void StopAndReleaseChannel(ChannelState channel)
        {
            if (channel == null)
            {
                return;
            }

            if (channel.Source != null && channel.Source.IsAlive)
            {
                channel.Source.Stop();
                channel.Source.Clip = null;
                channel.Source.Volume = 0f;
            }

            channel.ReleaseAndClear();
        }

        private void CancelInFlightLoad()
        {
            if (_inFlightLoadCts == null)
            {
                return;
            }

            CancellationTokenSource cts = _inFlightLoadCts;
            _inFlightLoadCts = null;
            if (!cts.IsCancellationRequested)
            {
                cts.Cancel();
            }

            cts.Dispose();
        }

        private void CleanupRequestCts(CancellationTokenSource cts)
        {
            if (ReferenceEquals(_inFlightLoadCts, cts))
            {
                _inFlightLoadCts = null;
            }

            cts.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(MusicPlayer));
            }
        }

        private sealed class ChannelState
        {
            public readonly IAudioSourceAdapter Source;
            public AssetLease<AudioClip> ClipLease { get; private set; }
            public string ClipName { get; private set; }
            public bool HasClip { get; private set; }
            public float BaseVolume { get; private set; }
            public float FadeWeight { get; private set; }
            public bool IsFadingIn { get; private set; }
            public bool IsFadingOut { get; private set; }

            private float _fadeDuration;
            private float _fadeElapsed;
            private float _fadeStartWeight;

            public ChannelState(IAudioSourceAdapter source)
            {
                Source = source;
            }

            public void AssignClip(AudioClip clip, AssetLease<AudioClip> lease, float baseVolume)
            {
                ClipLease = lease;
                ClipName = clip != null ? clip.name : string.Empty;
                HasClip = clip != null;
                BaseVolume = baseVolume;
            }

            public void SetFullFadeWeight()
            {
                IsFadingIn = false;
                IsFadingOut = false;
                FadeWeight = 1f;
            }

            public void BeginFadeIn(float duration)
            {
                IsFadingIn = true;
                IsFadingOut = false;
                _fadeDuration = Mathf.Max(0.0001f, duration);
                _fadeElapsed = 0f;
                _fadeStartWeight = 0f;
                FadeWeight = 0f;
            }

            public void BeginFadeOut(float duration)
            {
                IsFadingIn = false;
                IsFadingOut = true;
                _fadeDuration = Mathf.Max(0.0001f, duration);
                _fadeElapsed = 0f;
                _fadeStartWeight = FadeWeight;
            }

            public void AdvanceFade(float dt)
            {
                _fadeElapsed += dt;
                float t = Mathf.Clamp01(_fadeElapsed / _fadeDuration);

                if (IsFadingIn)
                {
                    FadeWeight = Mathf.Lerp(_fadeStartWeight, 1f, t);
                    if (t >= 1f)
                    {
                        IsFadingIn = false;
                        FadeWeight = 1f;
                    }
                }
                else if (IsFadingOut)
                {
                    FadeWeight = Mathf.Lerp(_fadeStartWeight, 0f, t);
                    if (t >= 1f)
                    {
                        IsFadingOut = false;
                        FadeWeight = 0f;
                    }
                }
            }

            public void ReleaseAndClear()
            {
                AssetLease<AudioClip> lease = ClipLease;
                ClipLease = null;
                ClipName = string.Empty;
                HasClip = false;
                BaseVolume = 0f;
                FadeWeight = 0f;
                IsFadingIn = false;
                IsFadingOut = false;

                lease?.Release();
            }
        }
    }
}
