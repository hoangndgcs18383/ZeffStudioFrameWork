using System;
using UnityEngine;
using UnityEngine.Audio;

namespace ZeffStudio.Framework.Audio
{
    /// <summary>
    /// Thin abstraction over <see cref="AudioMixer.SetFloat"/> and snapshot transitions for deterministic unit testing.
    /// </summary>
    public interface IAudioMixerSink
    {
        bool SetFloat(string parameterName, float valueDb);
    }

    public interface IAudioMixerSnapshotSink
    {
        bool TransitionToSnapshot(string snapshotName, float transitionSeconds);
    }

    internal sealed class UnityAudioMixerSink : IAudioMixerSink, IAudioMixerSnapshotSink
    {
        private readonly AudioMixer _mixer;

        public UnityAudioMixerSink(AudioMixer mixer)
        {
            _mixer = mixer;
        }

        public bool SetFloat(string parameterName, float valueDb)
        {
            if (_mixer == null || string.IsNullOrEmpty(parameterName))
            {
                return false;
            }

            return _mixer.SetFloat(parameterName, valueDb);
        }

        public bool TransitionToSnapshot(string snapshotName, float transitionSeconds)
        {
            if (_mixer == null || string.IsNullOrEmpty(snapshotName))
            {
                return false;
            }

            AudioMixerSnapshot snapshot = _mixer.FindSnapshot(snapshotName);
            if (snapshot == null)
            {
                return false;
            }

            snapshot.TransitionTo(Mathf.Max(0f, transitionSeconds));
            return true;
        }
    }

    /// <summary>
    /// Owns runtime linear volume and mute states for Master, Music, and SFX buses.
    /// Writes decibel values to an <see cref="AudioMixer"/> when configured, and exposes
    /// fallback linear source scales when no mixer is assigned (avoiding double-attenuation).
    /// </summary>
    public sealed class AudioVolumeController
    {
        public const float MinDecibels = -80f;
        public const float MinLinearThreshold = 0.0001f;

        private readonly IAudioMixerSink _mixerSink;
        private readonly string _masterParam;
        private readonly string _musicParam;
        private readonly string _sfxParam;
        private readonly bool _musicControlledByMixer;
        private readonly bool _sfxControlledByMixer;

        private float _masterVolume;
        private float _musicVolume;
        private float _sfxVolume;
        private bool _masterMuted;
        private bool _musicMuted;
        private bool _sfxMuted;

        public event Action VolumeChanged;

        public AudioMixerGroup MusicGroup { get; }
        public AudioMixerGroup SfxGroup { get; }

        public float MasterVolume
        {
            get => _masterVolume;
            set => SetMasterVolume(value);
        }

        public float MusicVolume
        {
            get => _musicVolume;
            set => SetMusicVolume(value);
        }

        public float SfxVolume
        {
            get => _sfxVolume;
            set => SetSfxVolume(value);
        }

        public bool MasterMuted
        {
            get => _masterMuted;
            set => SetMasterMuted(value);
        }

        public bool MusicMuted
        {
            get => _musicMuted;
            set => SetMusicMuted(value);
        }

        public bool SfxMuted
        {
            get => _sfxMuted;
            set => SetSfxMuted(value);
        }

        public float EffectiveMasterLinear => _masterMuted ? 0f : _masterVolume;
        public float EffectiveMusicLinear => (_masterMuted || _musicMuted) ? 0f : _masterVolume * _musicVolume;
        public float EffectiveSfxLinear => (_masterMuted || _sfxMuted) ? 0f : _masterVolume * _sfxVolume;

        /// <summary>
        /// Linear multiplier applied directly to Music <see cref="AudioSource.volume"/>.
        /// Equals 1.0 when the AudioMixer already attenuates the music bus, preventing double-attenuation.
        /// </summary>
        public float MusicSourceScale => _musicControlledByMixer ? 1f : EffectiveMusicLinear;

        /// <summary>
        /// Linear multiplier applied directly to SFX <see cref="AudioSource.volume"/>.
        /// Equals 1.0 when the AudioMixer already attenuates the SFX bus, preventing double-attenuation.
        /// </summary>
        public float SfxSourceScale => _sfxControlledByMixer ? 1f : EffectiveSfxLinear;

        public AudioVolumeController(AudioConfig config = null, IAudioMixerSink mixerSinkOverride = null)
        {
            if (config != null)
            {
                _masterVolume = Mathf.Clamp01(config.defaultMasterVolume);
                _musicVolume = Mathf.Clamp01(config.defaultMusicVolume);
                _sfxVolume = Mathf.Clamp01(config.defaultSfxVolume);
                MusicGroup = config.musicGroup;
                SfxGroup = config.sfxGroup;
                _masterParam = config.masterVolumeParameter;
                _musicParam = config.musicVolumeParameter;
                _sfxParam = config.sfxVolumeParameter;
                _mixerSink = mixerSinkOverride ?? (config.mixer != null ? new UnityAudioMixerSink(config.mixer) : null);
                _musicControlledByMixer = _mixerSink != null && MusicGroup != null && !string.IsNullOrEmpty(_musicParam);
                _sfxControlledByMixer = _mixerSink != null && SfxGroup != null && !string.IsNullOrEmpty(_sfxParam);
            }
            else
            {
                _masterVolume = 1f;
                _musicVolume = 1f;
                _sfxVolume = 1f;
                _mixerSink = mixerSinkOverride;
            }

            ApplyToMixer();
        }

        public void SetMasterVolume(float linear01)
        {
            float clamped = Mathf.Clamp01(linear01);
            if (Mathf.Approximately(_masterVolume, clamped))
            {
                return;
            }

            _masterVolume = clamped;
            ApplyAndNotify();
        }

        public void SetMusicVolume(float linear01)
        {
            float clamped = Mathf.Clamp01(linear01);
            if (Mathf.Approximately(_musicVolume, clamped))
            {
                return;
            }

            _musicVolume = clamped;
            ApplyAndNotify();
        }

        public void SetSfxVolume(float linear01)
        {
            float clamped = Mathf.Clamp01(linear01);
            if (Mathf.Approximately(_sfxVolume, clamped))
            {
                return;
            }

            _sfxVolume = clamped;
            ApplyAndNotify();
        }

        public void SetMasterMuted(bool muted)
        {
            if (_masterMuted == muted)
            {
                return;
            }

            _masterMuted = muted;
            ApplyAndNotify();
        }

        public void SetMusicMuted(bool muted)
        {
            if (_musicMuted == muted)
            {
                return;
            }

            _musicMuted = muted;
            ApplyAndNotify();
        }

        public void SetSfxMuted(bool muted)
        {
            if (_sfxMuted == muted)
            {
                return;
            }

            _sfxMuted = muted;
            ApplyAndNotify();
        }

        public bool TransitionToSnapshot(AudioMixerSnapshot snapshot, float transitionSeconds = 0.25f)
        {
            if (snapshot == null)
            {
                return false;
            }

            snapshot.TransitionTo(Mathf.Max(0f, transitionSeconds));
            return true;
        }

        public bool TransitionToSnapshot(string snapshotName, float transitionSeconds = 0.25f)
        {
            if (string.IsNullOrEmpty(snapshotName))
            {
                return false;
            }

            if (_mixerSink is IAudioMixerSnapshotSink snapshotSink)
            {
                return snapshotSink.TransitionToSnapshot(snapshotName, Mathf.Max(0f, transitionSeconds));
            }

            return false;
        }

        /// <summary>
        /// Converts a linear [0..1] amplitude scale to decibels [-80..0] for Unity AudioMixer parameters.
        /// </summary>
        public static float LinearToDecibels(float linear)
        {
            if (linear <= MinLinearThreshold)
            {
                return MinDecibels;
            }

            return Mathf.Clamp(20f * Mathf.Log10(linear), MinDecibels, 0f);
        }

        private void ApplyAndNotify()
        {
            ApplyToMixer();
            VolumeChanged?.Invoke();
        }

        private void ApplyToMixer()
        {
            if (_mixerSink == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_masterParam))
            {
                _mixerSink.SetFloat(_masterParam, LinearToDecibels(EffectiveMasterLinear));
            }

            if (!string.IsNullOrEmpty(_musicParam))
            {
                float musicBus = _musicMuted ? 0f : _musicVolume;
                _mixerSink.SetFloat(_musicParam, LinearToDecibels(musicBus));
            }

            if (!string.IsNullOrEmpty(_sfxParam))
            {
                float sfxBus = _sfxMuted ? 0f : _sfxVolume;
                _mixerSink.SetFloat(_sfxParam, LinearToDecibels(sfxBus));
            }
        }
    }
}
