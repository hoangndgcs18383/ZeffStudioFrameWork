using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Audio;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Audio
{
    /// <summary>
    /// Pooled Sound Effects (SFX) player.
    /// <para>
    /// Ownership &amp; pooling guarantees:
    /// 1. Pooled <see cref="IAudioSourceAdapter"/> instances are NEVER returned while playing,
    ///    paused, or globally paused (<see cref="AudioListener.pause"/>). They are returned ONLY
    ///    after playback naturally completes or is explicitly stopped.
    /// 2. Each Addressables-backed SFX playback holds its own <see cref="AssetLease{AudioClip}"/>
    ///    until that specific playback finishes or stops. When multiple overlapping SFX play the
    ///    same clip, the clip stays loaded until ALL active playbacks using it have ended.
    /// </para>
    /// </summary>
    public sealed class SfxPlayer : IDisposable
    {
        private const string LogModule = "Audio.Sfx";

        private readonly AddressablesAssetLoader _assetLoader;
        private readonly AudioVolumeController _volumeController;
        private readonly ObjectPool<IAudioSourceAdapter> _sourcePool;
        private readonly bool _ownsSourcePool;
        private readonly Func<bool> _isGlobalAudioPaused;
        private readonly FrameworkLogger _logger;

        private readonly List<ActivePlayback> _activePlaybacks = new List<ActivePlayback>();
        private readonly Dictionary<object, float> _lastPlayedTimeByKey = new Dictionary<object, float>();
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();

        private int _nextPlaybackId;
        private float _unscaledClock;
        private bool _isDisposed;

        public int ActivePlaybackCount => _activePlaybacks.Count;
        public int PooledIdleSourceCount => _sourcePool.IdleCount;
        public int PooledActiveSourceCount => _sourcePool.ActiveCount;
        public bool IsDisposed => _isDisposed;

        public int ActiveClipLeaseCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _activePlaybacks.Count; i++)
                {
                    AssetLease<AudioClip> lease = _activePlaybacks[i].ClipLease;
                    if (lease != null && !lease.IsReleased)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public SfxPlayer(
            AddressablesAssetLoader assetLoader,
            AudioVolumeController volumeController,
            ObjectPool<IAudioSourceAdapter> sourcePool,
            bool ownsSourcePool = true,
            Func<bool> isGlobalAudioPaused = null,
            FrameworkLogger logger = null)
        {
            _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
            _volumeController = volumeController ?? throw new ArgumentNullException(nameof(volumeController));
            _sourcePool = sourcePool ?? throw new ArgumentNullException(nameof(sourcePool));
            _ownsSourcePool = ownsSourcePool;
            _isGlobalAudioPaused = isGlobalAudioPaused ?? (() => AudioListener.pause);
            _logger = logger ?? new FrameworkLogger();

            _volumeController.VolumeChanged += RefreshActiveVolumes;
        }

        /// <summary>
        /// Plays a direct (caller-owned) <see cref="AudioClip"/> using a pooled AudioSource.
        /// Returns <see cref="AudioPlaybackHandle.Invalid"/> if blocked by voice limit or cooldown.
        /// </summary>
        public AudioPlaybackHandle Play(AudioClip clip, SfxPlayOptions? options = null)
        {
            ThrowIfDisposed();
            if (clip == null)
            {
                _logger.Warning(LogModule, "Play called with null AudioClip.");
                return AudioPlaybackHandle.Invalid;
            }

            SfxPlayOptions resolved = options ?? SfxPlayOptions.Default;
            object voiceKey = resolved.VoiceGroupKey ?? clip;
            if (!CanPlayVoice(voiceKey, resolved.MaxConcurrentVoices, resolved.CooldownSeconds))
            {
                return AudioPlaybackHandle.Invalid;
            }

            return StartPlayback(clip, ownedLease: null, resolved, voiceKey);
        }

        /// <summary>
        /// Loads an <see cref="AudioClip"/> via Addressables and plays it on a pooled AudioSource.
        /// The clip lease is retained until this playback finishes or is stopped.
        /// </summary>
        public Task<AudioPlaybackHandle> PlayAsync(
            object addressablesKey,
            SfxPlayOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var tcs = new TaskCompletionSource<AudioPlaybackHandle>();
            BeginPlayAddressable(
                addressablesKey,
                options ?? SfxPlayOptions.Default,
                cancellationToken,
                onStarted: handle => tcs.TrySetResult(handle),
                onFailed: ex => tcs.TrySetException(ex),
                onCanceled: () => tcs.TrySetCanceled());
            return tcs.Task;
        }

        public Task<AudioPlaybackHandle> PlayCueAsync(
            AudioCue cue,
            Vector3? worldPosition = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (cue == null)
            {
                throw new ArgumentNullException(nameof(cue));
            }

            SfxPlayOptions options = SfxPlayOptions.FromCue(cue, worldPosition);
            if (cue.HasDirectClip)
            {
                return Task.FromResult(Play(cue.directClip, options));
            }

            if (cue.HasAddressableClip)
            {
                return PlayAsync(cue.addressableClip, options, cancellationToken);
            }

            _logger.Warning(LogModule, $"AudioCue '{cue.name}' has neither a directClip nor a valid addressableClip.");
            return Task.FromResult(AudioPlaybackHandle.Invalid);
        }

        public Task<AudioPlaybackHandle> PlayCueAttachedAsync(
            AudioCue cue,
            Transform followTarget,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (cue == null)
            {
                throw new ArgumentNullException(nameof(cue));
            }

            SfxPlayOptions options = SfxPlayOptions.FromCueAttached(cue, followTarget);
            if (cue.HasDirectClip)
            {
                return Task.FromResult(Play(cue.directClip, options));
            }

            if (cue.HasAddressableClip)
            {
                return PlayAsync(cue.addressableClip, options, cancellationToken);
            }

            _logger.Warning(LogModule, $"AudioCue '{cue.name}' has neither a directClip nor a valid addressableClip.");
            return Task.FromResult(AudioPlaybackHandle.Invalid);
        }

        /// <summary>
        /// Callback-driven Addressables SFX play entry point shared by Task API and optional UniTask extensions.
        /// </summary>
        public void BeginPlayAddressable(
            object addressablesKey,
            SfxPlayOptions options,
            CancellationToken cancellationToken,
            Action<AudioPlaybackHandle> onStarted,
            Action<Exception> onFailed,
            Action onCanceled)
        {
            if (_isDisposed)
            {
                onFailed?.Invoke(new ObjectDisposedException(nameof(SfxPlayer)));
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                onCanceled?.Invoke();
                return;
            }

            object voiceKey = options.VoiceGroupKey ?? addressablesKey;
            if (!CanPlayVoice(voiceKey, options.MaxConcurrentVoices, options.CooldownSeconds))
            {
                onStarted?.Invoke(AudioPlaybackHandle.Invalid);
                return;
            }

            CancellationTokenSource linkedCts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token, cancellationToken)
                : null;
            CancellationToken effectiveToken = linkedCts != null ? linkedCts.Token : _lifetimeCts.Token;

            PendingAddressablesOperation<AssetLease<AudioClip>> pending =
                _assetLoader.BeginLoadAsset<AudioClip>(addressablesKey, effectiveToken);

            pending.Subscribe(
                onSucceeded: lease =>
                {
                    linkedCts?.Dispose();
                    if (_isDisposed || effectiveToken.IsCancellationRequested)
                    {
                        lease.Release();
                        onCanceled?.Invoke();
                        return;
                    }

                    if (!CanPlayVoice(voiceKey, options.MaxConcurrentVoices, options.CooldownSeconds))
                    {
                        lease.Release();
                        onStarted?.Invoke(AudioPlaybackHandle.Invalid);
                        return;
                    }

                    AudioPlaybackHandle handle = StartPlayback(lease.Asset, lease, options, voiceKey);
                    onStarted?.Invoke(handle);
                },
                onFailed: error =>
                {
                    linkedCts?.Dispose();
                    onFailed?.Invoke(error);
                },
                onCanceled: () =>
                {
                    linkedCts?.Dispose();
                    onCanceled?.Invoke();
                });
        }

        public bool IsPlaybackActive(int playbackId)
        {
            return FindPlaybackIndex(playbackId) >= 0;
        }

        public void Pause(AudioPlaybackHandle handle)
        {
            int index = FindPlaybackIndex(handle.PlaybackId);
            if (index < 0)
            {
                return;
            }

            ActivePlayback playback = _activePlaybacks[index];
            if (!playback.IsPaused && playback.Source.IsAlive)
            {
                playback.IsPaused = true;
                playback.Source.Pause();
            }
        }

        public void Resume(AudioPlaybackHandle handle)
        {
            int index = FindPlaybackIndex(handle.PlaybackId);
            if (index < 0)
            {
                return;
            }

            ActivePlayback playback = _activePlaybacks[index];
            if (playback.IsPaused && playback.Source.IsAlive)
            {
                playback.IsPaused = false;
                playback.Source.UnPause();
            }
        }

        public void Stop(AudioPlaybackHandle handle)
        {
            int index = FindPlaybackIndex(handle.PlaybackId);
            if (index < 0)
            {
                return;
            }

            CompleteAndRecycleAt(index);
        }

        public void StopAll()
        {
            for (int i = _activePlaybacks.Count - 1; i >= 0; i--)
            {
                CompleteAndRecycleAt(i);
            }
        }

        /// <summary>
        /// Checks active SFX sources and recycles ONLY those that have finished playing.
        /// Called each frame from <c>AudioService.Tick</c>.
        /// </summary>
        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            if (unscaledDeltaTime > 0f)
            {
                _unscaledClock += unscaledDeltaTime;
            }

            if (_activePlaybacks.Count == 0 || _isGlobalAudioPaused())
            {
                return;
            }

            for (int i = _activePlaybacks.Count - 1; i >= 0; i--)
            {
                ActivePlayback playback = _activePlaybacks[i];

                // If the underlying AudioSource was destroyed externally (e.g. scene unload), clean up lease.
                if (!playback.Source.IsAlive)
                {
                    CompleteAndRecycleAt(i);
                    continue;
                }

                // Follow 3D moving target while alive; stop tracking cleanly if destroyed.
                if (playback.TrackFollowTarget)
                {
                    if (playback.FollowTarget != null)
                    {
                        playback.Source.Position = playback.FollowTarget.position;
                    }
                    else
                    {
                        playback.TrackFollowTarget = false;
                    }
                }

                // Never return a paused or actively playing source.
                if (playback.IsPaused || playback.Source.IsPlaying)
                {
                    continue;
                }

                // Non-paused source stopped playing -> playback has finished.
                CompleteAndRecycleAt(i);
            }
        }

        public void CopyActiveDebugInfo(List<ActiveSfxDebugInfo> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            for (int i = 0; i < _activePlaybacks.Count; i++)
            {
                ActivePlayback pb = _activePlaybacks[i];
                destination.Add(new ActiveSfxDebugInfo(
                    pb.PlaybackId,
                    pb.ClipName,
                    pb.IsLooping,
                    pb.IsPaused,
                    pb.ClipLease != null && !pb.ClipLease.IsReleased));
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _volumeController.VolumeChanged -= RefreshActiveVolumes;
            _lastPlayedTimeByKey.Clear();

            if (!_lifetimeCts.IsCancellationRequested)
            {
                _lifetimeCts.Cancel();
            }

            _lifetimeCts.Dispose();

            // Stop every active SFX, release all clip leases, and return sources before disposing pool.
            StopAll();

            if (_ownsSourcePool)
            {
                _sourcePool.Dispose();
            }
        }

        private bool CanPlayVoice(object voiceKey, int maxConcurrentVoices, float cooldownSeconds)
        {
            if (voiceKey == null)
            {
                return true;
            }

            if (cooldownSeconds > 0f && _lastPlayedTimeByKey.TryGetValue(voiceKey, out float lastPlayed))
            {
                if ((_unscaledClock - lastPlayed) < cooldownSeconds)
                {
                    return false;
                }
            }

            if (maxConcurrentVoices > 0 && CountActiveVoices(voiceKey) >= maxConcurrentVoices)
            {
                return false;
            }

            return true;
        }

        private int CountActiveVoices(object voiceKey)
        {
            int count = 0;
            for (int i = 0; i < _activePlaybacks.Count; i++)
            {
                if (Equals(_activePlaybacks[i].VoiceGroupKey, voiceKey))
                {
                    count++;
                }
            }

            return count;
        }

        private AudioPlaybackHandle StartPlayback(
            AudioClip clip,
            AssetLease<AudioClip> ownedLease,
            SfxPlayOptions options,
            object voiceKey)
        {
            IAudioSourceAdapter source = _sourcePool.Rent();
            AudioMixerGroup targetGroup = options.MixerGroupOverride != null
                ? options.MixerGroupOverride
                : _volumeController.SfxGroup;

            float baseVolume = Mathf.Clamp01(options.Volume);
            source.OutputAudioMixerGroup = targetGroup;
            source.Clip = clip;
            source.Volume = baseVolume * _volumeController.SfxSourceScale;
            source.Pitch = options.Pitch <= 0f ? 1f : options.Pitch;
            source.Loop = options.Loop;
            source.SpatialBlend = Mathf.Clamp01(options.SpatialBlend);
            source.MinDistance = Mathf.Max(0.01f, options.MinDistance);
            source.MaxDistance = Mathf.Max(source.MinDistance, options.MaxDistance);

            if (options.FollowTarget != null)
            {
                source.Position = options.FollowTarget.position;
            }
            else if (options.UseWorldPosition)
            {
                source.Position = options.WorldPosition;
            }

            source.Play();

            if (voiceKey != null && options.CooldownSeconds > 0f)
            {
                _lastPlayedTimeByKey[voiceKey] = _unscaledClock;
            }

            int playbackId = ++_nextPlaybackId;
            _activePlaybacks.Add(new ActivePlayback(
                playbackId,
                source,
                ownedLease,
                voiceKey,
                clip != null ? clip.name : string.Empty,
                baseVolume,
                options.Loop,
                options.FollowTarget));

            return new AudioPlaybackHandle(this, playbackId);
        }

        private void CompleteAndRecycleAt(int index)
        {
            ActivePlayback playback = _activePlaybacks[index];
            _activePlaybacks.RemoveAt(index);

            // Order matters: stop and clear clip reference on the AudioSource BEFORE releasing the Addressables lease,
            // then return the clean source to the pool.
            if (playback.Source.IsAlive)
            {
                playback.Source.Stop();
                playback.Source.Clip = null;
            }

            playback.ClipLease?.Release();
            _sourcePool.TryReturn(playback.Source);
        }

        private void RefreshActiveVolumes()
        {
            float scale = _volumeController.SfxSourceScale;
            for (int i = 0; i < _activePlaybacks.Count; i++)
            {
                ActivePlayback pb = _activePlaybacks[i];
                if (pb.Source.IsAlive)
                {
                    pb.Source.Volume = pb.BaseVolume * scale;
                }
            }
        }

        private int FindPlaybackIndex(int playbackId)
        {
            if (playbackId == 0)
            {
                return -1;
            }

            for (int i = 0; i < _activePlaybacks.Count; i++)
            {
                if (_activePlaybacks[i].PlaybackId == playbackId)
                {
                    return i;
                }
            }

            return -1;
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(SfxPlayer));
            }
        }

        private sealed class ActivePlayback
        {
            public readonly int PlaybackId;
            public readonly IAudioSourceAdapter Source;
            public readonly AssetLease<AudioClip> ClipLease;
            public readonly object VoiceGroupKey;
            public readonly string ClipName;
            public readonly float BaseVolume;
            public readonly bool IsLooping;
            public readonly Transform FollowTarget;
            public bool TrackFollowTarget;
            public bool IsPaused;

            public ActivePlayback(
                int playbackId,
                IAudioSourceAdapter source,
                AssetLease<AudioClip> clipLease,
                object voiceGroupKey,
                string clipName,
                float baseVolume,
                bool isLooping,
                Transform followTarget)
            {
                PlaybackId = playbackId;
                Source = source;
                ClipLease = clipLease;
                VoiceGroupKey = voiceGroupKey;
                ClipName = clipName;
                BaseVolume = baseVolume;
                IsLooping = isLooping;
                FollowTarget = followTarget;
                TrackFollowTarget = followTarget != null;
            }
        }
    }
}
