using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Save;

namespace ZeffStudio.Framework.Tests
{
    public sealed class SaveBatch6Tests
    {
        private sealed class SimpleEnvelopeSerializer : ISaveSerializer
        {
            public string Serialize<T>(T value, bool prettyPrint = false)
            {
                if (value is SaveEnvelope env)
                {
                    return $"ENV|{env.version}|{env.savedAtUtc}|{env.payloadJson}";
                }

                return value?.ToString() ?? string.Empty;
            }

            public bool TryDeserialize<T>(string json, out T value, out string error)
            {
                if (typeof(T) == typeof(SaveEnvelope) && json != null && json.StartsWith("ENV|", StringComparison.Ordinal))
                {
                    string[] parts = json.Split(new[] { '|' }, 4);
                    if (parts.Length == 4 && int.TryParse(parts[1], out int ver))
                    {
                        object boxed = new SaveEnvelope { version = ver, savedAtUtc = parts[2], payloadJson = parts[3] };
                        value = (T)boxed;
                        error = null;
                        return true;
                    }
                }

                if (typeof(T) == typeof(string) && !string.IsNullOrEmpty(json))
                {
                    value = (T)(object)json;
                    error = null;
                    return true;
                }

                value = default;
                error = "Parse failed.";
                return false;
            }
        }

        [Test]
        public void ProtectedSaveStorage_EncryptsAuthenticatesDetectsTamperRecoversBackup_AndSupportsMultiSlot()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "zeff_save_b6_" + Guid.NewGuid().ToString("N"));
            try
            {
                var raw = new AtomicFileSaveStorage(tempDir);
                var protectedStorage = new ProtectedSaveStorage(raw, "my-secret-passphrase-12345");
                var save = new SaveService(protectedStorage, new SimpleEnvelopeSerializer(), new FrameworkLogger(FrameworkLogLevel.None));

                Assert.IsTrue(save.Save("slot_1", "coins=100", schemaVersion: 1));
                string rawDisk = File.ReadAllText(raw.GetSlotPath("slot_1"));
                Assert.IsTrue(rawDisk.StartsWith("ZSF1|", StringComparison.Ordinal));
                Assert.IsFalse(rawDisk.Contains("coins=100"));

                // Second write rotates valid first write to .bak.
                Assert.IsTrue(save.Save("slot_1", "coins=250", schemaVersion: 2));
                SaveLoadResult<string> ok = save.Load<string>("slot_1", targetSchemaVersion: 2);
                Assert.AreEqual(SaveLoadStatus.Loaded, ok.Status);
                Assert.AreEqual("coins=250", ok.Data);

                // Wrong secret key fails closed cleanly.
                var wrongKeySave = new SaveService(
                    new ProtectedSaveStorage(raw, "wrong-secret-passphrase-999"),
                    new SimpleEnvelopeSerializer(),
                    new FrameworkLogger(FrameworkLogLevel.None));
                SaveLoadResult<string> denied = wrongKeySave.Load<string>("slot_1", targetSchemaVersion: 2);
                Assert.AreEqual(SaveLoadStatus.Failed, denied.Status);

                // Tampering primary file triggers HMAC failure and automatic recovery from .bak.
                char[] chars = File.ReadAllText(raw.GetSlotPath("slot_1")).ToCharArray();
                int flipIdx = chars.Length - 2;
                chars[flipIdx] = chars[flipIdx] == 'A' ? 'B' : 'A';
                File.WriteAllText(raw.GetSlotPath("slot_1"), new string(chars));

                SaveLoadResult<string> recovered = save.Load<string>("slot_1", targetSchemaVersion: 1);
                Assert.AreEqual(SaveLoadStatus.LoadedFromBackup, recovered.Status);
                Assert.AreEqual("coins=100", recovered.Data);
                Assert.IsTrue(recovered.UsedBackup);

                // CopySlot & ListSlots multi-slot metadata.
                Assert.IsTrue(save.Save("slot_2", "coins=900", schemaVersion: 3));
                Assert.IsTrue(save.Save("settings_audio", "vol=0.5", schemaVersion: 1));
                Assert.IsTrue(save.CopySlot("slot_2", "slot_3"));

                IReadOnlyList<SaveSlotInfo> slots = save.ListSlots("slot_");
                Assert.AreEqual(3, slots.Count);
                Assert.AreEqual("slot_1", slots[0].SlotKey);
                Assert.AreEqual("slot_2", slots[1].SlotKey);
                Assert.AreEqual(3, slots[1].Version);
                Assert.AreEqual("slot_3", slots[2].SlotKey);
                Assert.AreEqual(3, slots[2].Version);
                Assert.IsTrue(slots[1].LastModifiedUtc.HasValue);

                // Copying verifies identical readable payload.
                SaveLoadResult<string> copied = save.Load<string>("slot_3", targetSchemaVersion: 3);
                Assert.AreEqual(SaveLoadStatus.Loaded, copied.Status);
                Assert.AreEqual("coins=900", copied.Data);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }
    }
}
