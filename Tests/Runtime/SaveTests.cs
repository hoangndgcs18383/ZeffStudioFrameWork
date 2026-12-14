using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Save;

namespace ZeffStudio.Framework.Tests
{
    public sealed class SaveTests
    {
        [Serializable]
        public sealed class TestProfile
        {
            public string playerName;
            public int level;
            public int coins;
        }

        private sealed class FakeSaveStorage : ISaveStorage
        {
            public readonly Dictionary<string, string> Primary = new Dictionary<string, string>();
            public readonly Dictionary<string, string> Backup = new Dictionary<string, string>();

            public bool Exists(string slotKey) => Primary.ContainsKey(slotKey) || Backup.ContainsKey(slotKey);

            public bool TryReadPrimary(string slotKey, out string content, out string error)
            {
                error = null;
                return Primary.TryGetValue(slotKey, out content);
            }

            public bool TryReadBackup(string slotKey, out string content, out string error)
            {
                error = null;
                return Backup.TryGetValue(slotKey, out content);
            }

            public void WriteAtomic(string slotKey, string content)
            {
                if (Primary.TryGetValue(slotKey, out string previous))
                {
                    Backup[slotKey] = previous;
                }

                Primary[slotKey] = content;
            }

            public bool Delete(string slotKey)
            {
                bool a = Primary.Remove(slotKey);
                bool b = Backup.Remove(slotKey);
                return a || b;
            }
        }

        private sealed class PipeSerializer : ISaveSerializer
        {
            public string Serialize<T>(T value, bool prettyPrint = false)
            {
                if (value is SaveEnvelope env)
                {
                    return $"ENV|{env.version}|{env.savedAtUtc}|{env.payloadJson}";
                }

                if (value is TestProfile profile)
                {
                    return $"PROFILE|{profile.playerName}|{profile.level}|{profile.coins}";
                }

                if (value is AudioSettingsData audio)
                {
                    return $"AUDIO|{audio.masterVolume:R}|{audio.musicVolume:R}|{audio.sfxVolume:R}|{audio.masterMuted}|{audio.musicMuted}|{audio.sfxMuted}";
                }

                throw new NotSupportedException(typeof(T).Name);
            }

            public bool TryDeserialize<T>(string json, out T value, out string error)
            {
                if (string.IsNullOrEmpty(json) || json.StartsWith("CORRUPT", StringComparison.Ordinal))
                {
                    value = default;
                    error = "Corrupt data";
                    return false;
                }

                string[] parts = json.Split('|');
                if (typeof(T) == typeof(SaveEnvelope) && parts.Length >= 4 && parts[0] == "ENV")
                {
                    if (!int.TryParse(parts[1], out int ver))
                    {
                        value = default;
                        error = "Bad version";
                        return false;
                    }

                    string payload = string.Join("|", parts, 3, parts.Length - 3);
                    value = (T)(object)new SaveEnvelope { version = ver, savedAtUtc = parts[2], payloadJson = payload };
                    error = null;
                    return true;
                }

                if (typeof(T) == typeof(TestProfile) && parts.Length == 4 && parts[0] == "PROFILE")
                {
                    value = (T)(object)new TestProfile
                    {
                        playerName = parts[1],
                        level = int.Parse(parts[2]),
                        coins = int.Parse(parts[3])
                    };
                    error = null;
                    return true;
                }

                if (typeof(T) == typeof(AudioSettingsData) && parts.Length == 7 && parts[0] == "AUDIO")
                {
                    value = (T)(object)new AudioSettingsData
                    {
                        masterVolume = float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture),
                        musicVolume = float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture),
                        sfxVolume = float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture),
                        masterMuted = bool.Parse(parts[4]),
                        musicMuted = bool.Parse(parts[5]),
                        sfxMuted = bool.Parse(parts[6])
                    };
                    error = null;
                    return true;
                }

                value = default;
                error = $"Cannot deserialize '{json}' as {typeof(T).Name}.";
                return false;
            }
        }

        private sealed class FuncMigration : ISaveMigration
        {
            private readonly Func<string, string> _fn;
            public int FromVersion { get; }
            public int ToVersion { get; }

            public FuncMigration(int from, int to, Func<string, string> fn)
            {
                FromVersion = from;
                ToVersion = to;
                _fn = fn;
            }

            public string MigratePayload(string payloadJson) => _fn(payloadJson);
        }

        [Test]
        public void SaveService_BackupFallbackAndSchemaMigrationChain()
        {
            var storage = new FakeSaveStorage();
            var serializer = new PipeSerializer();
            var service = new SaveService(storage, serializer, new FrameworkLogger(FrameworkLogLevel.None));

            // Save v2 twice so backup holds a valid v2 snapshot, then corrupt primary -> must recover v2 from .bak.
            Assert.IsTrue(service.Save("profile", new TestProfile { playerName = "A", level = 1, coins = 10 }, schemaVersion: 2));
            Assert.IsTrue(service.Save("profile", new TestProfile { playerName = "B", level = 5, coins = 50 }, schemaVersion: 2));
            storage.Primary["profile"] = "CORRUPT_BYTES";

            SaveLoadResult<TestProfile> recovered = service.Load<TestProfile>("profile", targetSchemaVersion: 2);
            Assert.IsTrue(recovered.HasData);
            Assert.AreEqual(SaveLoadStatus.LoadedFromBackup, recovered.Status);
            Assert.IsTrue(recovered.UsedBackup);
            Assert.AreEqual("A", recovered.Data.playerName);
            Assert.AreEqual(1, recovered.Data.level);

            // Migration chain v1 -> v2 -> v3
            storage.Primary["legacy"] = "ENV|1|2026-01-01|PROFILE|Hero|1|0";
            SaveLoadResult<TestProfile> missing = service.Load<TestProfile>("legacy", targetSchemaVersion: 3, () => new TestProfile { playerName = "Default" });
            Assert.AreEqual(SaveLoadStatus.Failed, missing.Status);
            Assert.AreEqual("Default", missing.Data.playerName);

            service.RegisterMigration("legacy", new FuncMigration(1, 2, s => s.Replace("|1|0", "|2|100")));
            service.RegisterMigration("legacy", new FuncMigration(2, 3, s => s.Replace("|2|100", "|3|250")));

            SaveLoadResult<TestProfile> migrated = service.Load<TestProfile>("legacy", targetSchemaVersion: 3, persistIfMigrated: true);
            Assert.AreEqual(SaveLoadStatus.Migrated, migrated.Status);
            Assert.AreEqual(1, migrated.OriginalVersion);
            Assert.AreEqual(3, migrated.CurrentVersion);
            Assert.AreEqual(3, migrated.Data.level);
            Assert.AreEqual(250, migrated.Data.coins);

            // Persisted migration loads directly as v3 without re-migrating.
            SaveLoadResult<TestProfile> reloaded = service.Load<TestProfile>("legacy", targetSchemaVersion: 3);
            Assert.AreEqual(SaveLoadStatus.Loaded, reloaded.Status);
            Assert.AreEqual(3, reloaded.OriginalVersion);
        }

        [Test]
        public void AtomicFileSaveStorage_WritesRotatesBackupAndRejectsTraversal()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ZeffSaveTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var fileStorage = new AtomicFileSaveStorage(tempDir);
                fileStorage.WriteAtomic("slot1", "first-version");
                fileStorage.WriteAtomic("slot1", "second-version");

                Assert.IsTrue(fileStorage.TryReadPrimary("slot1", out string primary, out _));
                Assert.IsTrue(fileStorage.TryReadBackup("slot1", out string backup, out _));
                Assert.AreEqual("second-version", primary);
                Assert.AreEqual("first-version", backup);
                Assert.IsFalse(File.Exists(fileStorage.GetSlotPath("slot1") + ".tmp"));

                Assert.Throws<ArgumentException>(() => fileStorage.GetSlotPath("../evil"));
                Assert.Throws<ArgumentException>(() => fileStorage.GetSlotPath("dir/slot"));

                Assert.IsTrue(fileStorage.Delete("slot1"));
                Assert.IsFalse(fileStorage.Exists("slot1"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Test]
        public void AudioSettingsSaveAdapter_RoundtripAndAutoSave()
        {
            var storage = new FakeSaveStorage();
            var save = new SaveService(storage, new PipeSerializer(), new FrameworkLogger(FrameworkLogLevel.None));
            var volume = new AudioVolumeController();

            using IDisposable autoSave = AudioSettingsSaveAdapter.AttachAutoSave(save, volume);
            volume.SetMasterVolume(0.75f);
            volume.SetMusicVolume(0.5f);
            volume.SetSfxMuted(true);

            var loadedVolume = new AudioVolumeController();
            SaveLoadResult<AudioSettingsData> result = AudioSettingsSaveAdapter.LoadAndApply(save, loadedVolume);
            Assert.IsTrue(result.HasData);
            Assert.AreEqual(0.75f, loadedVolume.MasterVolume, 0.001f);
            Assert.AreEqual(0.5f, loadedVolume.MusicVolume, 0.001f);
            Assert.IsTrue(loadedVolume.SfxMuted);
        }
    }
}
