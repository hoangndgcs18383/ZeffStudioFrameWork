using System;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Save;

namespace ZeffStudio.Framework.Bootstrap
{
    [Serializable]
    public sealed class AudioSettingsData
    {
        public float masterVolume = 1f;
        public float musicVolume = 1f;
        public float sfxVolume = 1f;
        public bool masterMuted;
        public bool musicMuted;
        public bool sfxMuted;
    }

    /// <summary>
    /// Bridges <see cref="AudioVolumeController"/> and <see cref="SaveService"/> so the Save module
    /// stays decoupled from Audio while projects get one-line persistent audio settings.
    /// </summary>
    public static class AudioSettingsSaveAdapter
    {
        public const string DefaultSlotKey = "audio_settings";
        public const int CurrentSchemaVersion = 1;

        public static AudioSettingsData Capture(AudioVolumeController volume)
        {
            if (volume == null)
            {
                throw new ArgumentNullException(nameof(volume));
            }

            return new AudioSettingsData
            {
                masterVolume = volume.MasterVolume,
                musicVolume = volume.MusicVolume,
                sfxVolume = volume.SfxVolume,
                masterMuted = volume.MasterMuted,
                musicMuted = volume.MusicMuted,
                sfxMuted = volume.SfxMuted
            };
        }

        public static void Apply(AudioVolumeController volume, AudioSettingsData data)
        {
            if (volume == null)
            {
                throw new ArgumentNullException(nameof(volume));
            }

            if (data == null)
            {
                return;
            }

            volume.SetMasterVolume(data.masterVolume);
            volume.SetMusicVolume(data.musicVolume);
            volume.SetSfxVolume(data.sfxVolume);
            volume.SetMasterMuted(data.masterMuted);
            volume.SetMusicMuted(data.musicMuted);
            volume.SetSfxMuted(data.sfxMuted);
        }

        public static bool Save(
            SaveService saveService,
            AudioVolumeController volume,
            string slotKey = DefaultSlotKey)
        {
            if (saveService == null)
            {
                throw new ArgumentNullException(nameof(saveService));
            }

            return saveService.Save(slotKey, Capture(volume), CurrentSchemaVersion);
        }

        public static SaveLoadResult<AudioSettingsData> LoadAndApply(
            SaveService saveService,
            AudioVolumeController volume,
            string slotKey = DefaultSlotKey)
        {
            if (saveService == null)
            {
                throw new ArgumentNullException(nameof(saveService));
            }

            SaveLoadResult<AudioSettingsData> result = saveService.Load(
                slotKey,
                CurrentSchemaVersion,
                () => Capture(volume));

            if (result.HasData)
            {
                Apply(volume, result.Data);
            }

            return result;
        }

        /// <summary>
        /// Subscribes to <see cref="AudioVolumeController.VolumeChanged"/> and saves automatically
        /// on every change. Dispose the returned handle (or add it to a <c>LeaseBag</c>) to detach.
        /// </summary>
        public static IDisposable AttachAutoSave(
            SaveService saveService,
            AudioVolumeController volume,
            string slotKey = DefaultSlotKey)
        {
            if (saveService == null)
            {
                throw new ArgumentNullException(nameof(saveService));
            }

            if (volume == null)
            {
                throw new ArgumentNullException(nameof(volume));
            }

            Action handler = () => Save(saveService, volume, slotKey);
            volume.VolumeChanged += handler;
            return new AutoSaveSubscription(() => volume.VolumeChanged -= handler);
        }

        private sealed class AutoSaveSubscription : IDisposable
        {
            private Action _detach;

            public AutoSaveSubscription(Action detach)
            {
                _detach = detach;
            }

            public void Dispose()
            {
                Action detach = _detach;
                _detach = null;
                detach?.Invoke();
            }
        }
    }
}
