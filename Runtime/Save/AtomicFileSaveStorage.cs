using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ZeffStudio.Framework.Save
{
    /// <summary>
    /// Crash-safe JSON file storage using write-to-temp -> flush -> atomic replace with a <c>.bak</c> copy.
    /// Rejects path traversal tokens in slot keys so callers cannot escape <see cref="BaseDirectory"/>.
    /// </summary>
    public sealed class AtomicFileSaveStorage : ISaveSlotEnumerableStorage
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public string BaseDirectory { get; }

        public AtomicFileSaveStorage(string baseDirectory = null)
        {
            BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
                ? Path.Combine(Application.persistentDataPath, "ZeffSave")
                : baseDirectory;
        }

        public bool Exists(string slotKey)
        {
            string mainPath = GetSlotPath(slotKey);
            return File.Exists(mainPath) || File.Exists(mainPath + ".bak");
        }

        public bool TryReadPrimary(string slotKey, out string content, out string error)
        {
            return TryReadFile(GetSlotPath(slotKey), out content, out error);
        }

        public bool TryReadBackup(string slotKey, out string content, out string error)
        {
            return TryReadFile(GetSlotPath(slotKey) + ".bak", out content, out error);
        }

        public void WriteAtomic(string slotKey, string content)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            string mainPath = GetSlotPath(slotKey);
            string tempPath = mainPath + ".tmp";
            string backupPath = mainPath + ".bak";

            Directory.CreateDirectory(BaseDirectory);

            byte[] bytes = Utf8NoBom.GetBytes(content);
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            if (File.Exists(mainPath))
            {
                try
                {
                    // Replaces main atomically and moves previous main into .bak on supported filesystems.
                    File.Replace(tempPath, mainPath, backupPath, ignoreMetadataErrors: true);
                }
                catch (Exception ex) when (ex is PlatformNotSupportedException || ex is IOException)
                {
                    // Fallback for filesystems/platforms where File.Replace cannot overwrite cleanly.
                    if (File.Exists(backupPath))
                    {
                        File.Delete(backupPath);
                    }

                    File.Move(mainPath, backupPath);
                    File.Move(tempPath, mainPath);
                }
            }
            else
            {
                File.Move(tempPath, mainPath);
            }
        }

        public bool Delete(string slotKey)
        {
            string mainPath = GetSlotPath(slotKey);
            string tempPath = mainPath + ".tmp";
            string backupPath = mainPath + ".bak";
            bool deletedAny = false;

            deletedAny |= TryDeleteFile(mainPath);
            deletedAny |= TryDeleteFile(tempPath);
            deletedAny |= TryDeleteFile(backupPath);
            return deletedAny;
        }

        public IReadOnlyList<string> EnumerateSlotKeys()
        {
            if (!Directory.Exists(BaseDirectory))
            {
                return Array.Empty<string>();
            }

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] files = Directory.GetFiles(BaseDirectory);
            for (int i = 0; i < files.Length; i++)
            {
                string fileName = Path.GetFileName(files[i]);
                if (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    keys.Add(fileName.Substring(0, fileName.Length - 5));
                }
                else if (fileName.EndsWith(".json.bak", StringComparison.OrdinalIgnoreCase))
                {
                    keys.Add(fileName.Substring(0, fileName.Length - 9));
                }
            }

            var list = new List<string>(keys);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public bool TryGetLastModifiedUtc(string slotKey, out DateTime lastModifiedUtc)
        {
            string mainPath = GetSlotPath(slotKey);
            if (File.Exists(mainPath))
            {
                lastModifiedUtc = File.GetLastWriteTimeUtc(mainPath);
                return true;
            }

            string backupPath = mainPath + ".bak";
            if (File.Exists(backupPath))
            {
                lastModifiedUtc = File.GetLastWriteTimeUtc(backupPath);
                return true;
            }

            lastModifiedUtc = default;
            return false;
        }

        public string GetSlotPath(string slotKey)
        {
            string validated = ValidateSlotKey(slotKey);
            return Path.Combine(BaseDirectory, validated + ".json");
        }

        internal static string ValidateSlotKey(string slotKey)
        {
            if (string.IsNullOrWhiteSpace(slotKey))
            {
                throw new ArgumentException("Save slot key cannot be null or empty.", nameof(slotKey));
            }

            if (slotKey.Contains("..") || slotKey.IndexOf('/') >= 0 || slotKey.IndexOf('\\') >= 0)
            {
                throw new ArgumentException($"Save slot key '{slotKey}' contains forbidden path traversal characters.", nameof(slotKey));
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < slotKey.Length; i++)
            {
                if (Array.IndexOf(invalid, slotKey[i]) >= 0)
                {
                    throw new ArgumentException($"Save slot key '{slotKey}' contains invalid filename character '{slotKey[i]}'.", nameof(slotKey));
                }
            }

            return slotKey;
        }

        private static bool TryReadFile(string path, out string content, out string error)
        {
            if (!File.Exists(path))
            {
                content = null;
                error = null;
                return false;
            }

            try
            {
                content = File.ReadAllText(path, Utf8NoBom);
                if (string.IsNullOrWhiteSpace(content))
                {
                    error = $"Save file '{Path.GetFileName(path)}' is empty.";
                    content = null;
                    return false;
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                content = null;
                error = ex.Message;
                return false;
            }
        }

        private static bool TryDeleteFile(string path)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
    }
}
