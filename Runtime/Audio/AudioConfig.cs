using UnityEngine;
using UnityEngine.Audio;

namespace ZeffStudio.Framework.Audio
{
    /// <summary>
    /// Inspector-editable configuration for the Audio module.
    /// Runtime volume/mute states live in <see cref="AudioVolumeController"/>, never in this asset.
    /// </summary>
    [CreateAssetMenu(fileName = "AudioConfig", menuName = "Zeff Studio/Framework/Audio Config")]
    public sealed class AudioConfig : ScriptableObject
    {
        [Header("AudioMixer (Optional — reuses project's existing mixer if assigned)")]
        public AudioMixer mixer;
        public AudioMixerGroup musicGroup;
        public AudioMixerGroup sfxGroup;

        [Header("Exposed Mixer Parameters")]
        public string masterVolumeParameter = "MasterVolume";
        public string musicVolumeParameter = "MusicVolume";
        public string sfxVolumeParameter = "SfxVolume";

        [Header("Default Linear Volumes (0..1)")]
        [Range(0f, 1f)] public float defaultMasterVolume = 1f;
        [Range(0f, 1f)] public float defaultMusicVolume = 1f;
        [Range(0f, 1f)] public float defaultSfxVolume = 1f;

        [Header("Music Defaults")]
        [Min(0f)] public float defaultCrossfadeSeconds = 0.5f;

        [Header("SFX Pool Settings")]
        [Min(0)] public int initialSfxPoolSize = 8;
        [Min(1)] public int maxSfxPoolSize = 32;
    }
}
