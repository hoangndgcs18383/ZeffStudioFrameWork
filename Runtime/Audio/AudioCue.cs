using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Audio;

namespace ZeffStudio.Framework.Audio
{
    /// <summary>
    /// Reusable audio definition editable in the Unity Inspector.
    /// Assign EITHER <see cref="directClip"/> (for lightweight always-resident clips)
    /// OR <see cref="addressableClip"/> (for Addressables-streamed clips).
    /// </summary>
    [CreateAssetMenu(fileName = "AudioCue", menuName = "Zeff Studio/Framework/Audio Cue")]
    public sealed class AudioCue : ScriptableObject
    {
        [Header("Clip Source (assign Direct OR Addressable)")]
        public AudioClip directClip;
        public AssetReferenceT<AudioClip> addressableClip;

        [Header("Playback Settings")]
        [Range(0f, 1f)] public float volume = 1f;
        [Range(0.1f, 3f)] public float pitchMin = 1f;
        [Range(0.1f, 3f)] public float pitchMax = 1f;
        public bool loop;

        [Header("Spatial Settings")]
        [Range(0f, 1f)] public float spatialBlend;
        [Min(0.01f)] public float minDistance = 1f;
        [Min(0.01f)] public float maxDistance = 500f;

        [Header("Voice Limiting & Cooldown (SFX)")]
        [Tooltip("Maximum overlapping playbacks allowed for this cue. 0 = unlimited.")]
        [Min(0)] public int maxConcurrentVoices;
        [Tooltip("Minimum unscaled seconds between plays of this cue. 0 = no cooldown.")]
        [Min(0f)] public float cooldownSeconds;

        [Header("Routing Override (Optional)")]
        public AudioMixerGroup mixerGroupOverride;

        public bool HasDirectClip => directClip != null;
        public bool HasAddressableClip => addressableClip != null && addressableClip.RuntimeKeyIsValid();

        public float SamplePitch()
        {
            float min = Mathf.Min(pitchMin, pitchMax);
            float max = Mathf.Max(pitchMin, pitchMax);
            return Mathf.Approximately(min, max) ? min : Random.Range(min, max);
        }
    }
}
