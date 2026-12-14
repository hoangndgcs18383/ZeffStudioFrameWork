using UnityEngine;
using UnityEngine.Audio;

namespace ZeffStudio.Framework.Audio
{
    public struct MusicPlayOptions
    {
        public float Volume;
        public bool Loop;
        public float FadeSeconds;
        public AudioMixerGroup MixerGroupOverride;

        public static MusicPlayOptions Default => new MusicPlayOptions
        {
            Volume = 1f,
            Loop = true,
            FadeSeconds = -1f, // < 0 means use AudioConfig.defaultCrossfadeSeconds
            MixerGroupOverride = null
        };
    }

    public struct SfxPlayOptions
    {
        public float Volume;
        public float Pitch;
        public bool Loop;
        public float SpatialBlend;
        public bool UseWorldPosition;
        public Vector3 WorldPosition;
        public Transform FollowTarget;
        public float MinDistance;
        public float MaxDistance;
        public AudioMixerGroup MixerGroupOverride;
        public object VoiceGroupKey;
        public int MaxConcurrentVoices;
        public float CooldownSeconds;

        public static SfxPlayOptions Default => new SfxPlayOptions
        {
            Volume = 1f,
            Pitch = 1f,
            Loop = false,
            SpatialBlend = 0f,
            UseWorldPosition = false,
            WorldPosition = Vector3.zero,
            FollowTarget = null,
            MinDistance = 1f,
            MaxDistance = 500f,
            MixerGroupOverride = null,
            VoiceGroupKey = null,
            MaxConcurrentVoices = 0,
            CooldownSeconds = 0f
        };

        public static SfxPlayOptions FromCue(AudioCue cue, Vector3? worldPosition = null)
        {
            if (cue == null)
            {
                return Default;
            }

            return new SfxPlayOptions
            {
                Volume = cue.volume,
                Pitch = cue.SamplePitch(),
                Loop = cue.loop,
                SpatialBlend = cue.spatialBlend,
                UseWorldPosition = worldPosition.HasValue,
                WorldPosition = worldPosition ?? Vector3.zero,
                FollowTarget = null,
                MinDistance = cue.minDistance,
                MaxDistance = cue.maxDistance,
                MixerGroupOverride = cue.mixerGroupOverride,
                VoiceGroupKey = cue,
                MaxConcurrentVoices = cue.maxConcurrentVoices,
                CooldownSeconds = cue.cooldownSeconds
            };
        }

        public static SfxPlayOptions FromCueAttached(AudioCue cue, Transform followTarget)
        {
            SfxPlayOptions options = FromCue(cue, null);
            options.FollowTarget = followTarget;
            if (followTarget != null && options.SpatialBlend <= 0f)
            {
                options.SpatialBlend = 1f;
            }

            return options;
        }
    }

    /// <summary>
    /// Generational handle referencing one specific SFX playback instance.
    /// Safe to hold even after the sound finishes and its AudioSource is recycled by another playback.
    /// </summary>
    public readonly struct AudioPlaybackHandle
    {
        private readonly SfxPlayer _owner;
        public int PlaybackId { get; }

        public static AudioPlaybackHandle Invalid => default;
        public bool IsValid => _owner != null && PlaybackId != 0 && _owner.IsPlaybackActive(PlaybackId);

        internal AudioPlaybackHandle(SfxPlayer owner, int playbackId)
        {
            _owner = owner;
            PlaybackId = playbackId;
        }

        public void Stop()
        {
            if (_owner != null && PlaybackId != 0)
            {
                _owner.Stop(this);
            }
        }

        public void Pause()
        {
            if (_owner != null && PlaybackId != 0)
            {
                _owner.Pause(this);
            }
        }

        public void Resume()
        {
            if (_owner != null && PlaybackId != 0)
            {
                _owner.Resume(this);
            }
        }
    }

    public readonly struct ActiveSfxDebugInfo
    {
        public int PlaybackId { get; }
        public string ClipName { get; }
        public bool IsLooping { get; }
        public bool IsPaused { get; }
        public bool OwnsAddressablesLease { get; }

        public ActiveSfxDebugInfo(int playbackId, string clipName, bool isLooping, bool isPaused, bool ownsAddressablesLease)
        {
            PlaybackId = playbackId;
            ClipName = clipName;
            IsLooping = isLooping;
            IsPaused = isPaused;
            OwnsAddressablesLease = ownsAddressablesLease;
        }
    }
}
