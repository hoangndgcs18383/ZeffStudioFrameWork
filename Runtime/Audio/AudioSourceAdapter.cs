using UnityEngine;
using UnityEngine.Audio;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Audio
{
    /// <summary>
    /// Playback adapter over <see cref="AudioSource"/>. Allows unit testing playback,
    /// pooling return timing, pause safety, and Addressables clip release without native audio hardware.
    /// </summary>
    public interface IAudioSourceAdapter
    {
        bool IsAlive { get; }
        bool IsPlaying { get; }
        AudioClip Clip { get; set; }
        float Volume { get; set; }
        float Pitch { get; set; }
        bool Loop { get; set; }
        float SpatialBlend { get; set; }
        float MinDistance { get; set; }
        float MaxDistance { get; set; }
        AudioMixerGroup OutputAudioMixerGroup { get; set; }
        Vector3 Position { get; set; }

        void Play();
        void Pause();
        void UnPause();
        void Stop();
    }

    /// <summary>
    /// Production wrapper around a Unity <see cref="AudioSource"/>.
    /// </summary>
    public sealed class UnityAudioSourceAdapter : IAudioSourceAdapter
    {
        public AudioSource Source { get; }

        public UnityAudioSourceAdapter(AudioSource source)
        {
            Source = source;
        }

        public bool IsAlive => Source != null;
        public bool IsPlaying => Source != null && Source.isPlaying;

        public AudioClip Clip
        {
            get => Source != null ? Source.clip : null;
            set { if (Source != null) Source.clip = value; }
        }

        public float Volume
        {
            get => Source != null ? Source.volume : 0f;
            set { if (Source != null) Source.volume = value; }
        }

        public float Pitch
        {
            get => Source != null ? Source.pitch : 1f;
            set { if (Source != null) Source.pitch = value; }
        }

        public bool Loop
        {
            get => Source != null && Source.loop;
            set { if (Source != null) Source.loop = value; }
        }

        public float SpatialBlend
        {
            get => Source != null ? Source.spatialBlend : 0f;
            set { if (Source != null) Source.spatialBlend = value; }
        }

        public float MinDistance
        {
            get => Source != null ? Source.minDistance : 1f;
            set { if (Source != null) Source.minDistance = value; }
        }

        public float MaxDistance
        {
            get => Source != null ? Source.maxDistance : 500f;
            set { if (Source != null) Source.maxDistance = value; }
        }

        public AudioMixerGroup OutputAudioMixerGroup
        {
            get => Source != null ? Source.outputAudioMixerGroup : null;
            set { if (Source != null) Source.outputAudioMixerGroup = value; }
        }

        public Vector3 Position
        {
            get => Source != null ? Source.transform.position : Vector3.zero;
            set { if (Source != null) Source.transform.position = value; }
        }

        public void Play()
        {
            if (Source != null)
            {
                Source.Play();
            }
        }

        public void Pause()
        {
            if (Source != null)
            {
                Source.Pause();
            }
        }

        public void UnPause()
        {
            if (Source != null)
            {
                Source.UnPause();
            }
        }

        public void Stop()
        {
            if (Source != null)
            {
                Source.Stop();
            }
        }
    }

    /// <summary>
    /// Poolable component attached to pooled SFX <see cref="AudioSource"/> GameObjects.
    /// Projects with existing custom SFX AudioSource prefabs can attach this component to reuse them.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class PooledAudioSource : MonoBehaviour, IPoolable
    {
        private AudioSource _audioSource;
        private UnityAudioSourceAdapter _adapter;

        public AudioSource AudioSource
        {
            get
            {
                if (_audioSource == null)
                {
                    _audioSource = GetComponent<AudioSource>();
                }

                return _audioSource;
            }
        }

        public IAudioSourceAdapter Adapter
        {
            get
            {
                if (_adapter == null)
                {
                    _adapter = new UnityAudioSourceAdapter(AudioSource);
                }

                return _adapter;
            }
        }

        private void Awake()
        {
            AudioSource source = AudioSource;
            source.playOnAwake = false;
        }

        public void OnRentFromPool()
        {
            AudioSource source = AudioSource;
            source.playOnAwake = false;
        }

        public void OnReturnToPool()
        {
            AudioSource source = AudioSource;
            if (source == null)
            {
                return;
            }

            source.Stop();
            source.clip = null;
            source.loop = false;
            source.volume = 1f;
            source.pitch = 1f;
            source.spatialBlend = 0f;
            source.outputAudioMixerGroup = null;
        }
    }
}
