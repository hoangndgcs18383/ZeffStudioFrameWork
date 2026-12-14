using System;

namespace ZeffStudio.Framework.Save
{
    public enum SaveLoadStatus
    {
        Loaded = 0,
        LoadedFromBackup = 1,
        Migrated = 2,
        NotFound = 3,
        Failed = 4
    }

    /// <summary>
    /// Versioned wrapper stored on disk so schema migrations can inspect <see cref="version"/>
    /// before deserializing <see cref="payloadJson"/> into the latest model type.
    /// </summary>
    [Serializable]
    public sealed class SaveEnvelope
    {
        public int version;
        public string savedAtUtc;
        public string payloadJson;
    }

    public readonly struct SaveLoadResult<T>
    {
        public SaveLoadStatus Status { get; }
        public T Data { get; }
        public int OriginalVersion { get; }
        public int CurrentVersion { get; }
        public bool UsedBackup { get; }
        public string ErrorMessage { get; }

        public bool HasData =>
            Status == SaveLoadStatus.Loaded
            || Status == SaveLoadStatus.LoadedFromBackup
            || Status == SaveLoadStatus.Migrated;

        public SaveLoadResult(
            SaveLoadStatus status,
            T data,
            int originalVersion,
            int currentVersion,
            bool usedBackup,
            string errorMessage)
        {
            Status = status;
            Data = data;
            OriginalVersion = originalVersion;
            CurrentVersion = currentVersion;
            UsedBackup = usedBackup;
            ErrorMessage = errorMessage;
        }
    }

    /// <summary>
    /// Storage backend abstraction enabling atomic file persistence in production and
    /// deterministic corruption/recovery unit tests without touching the filesystem.
    /// </summary>
    public interface ISaveStorage
    {
        bool Exists(string slotKey);
        bool TryReadPrimary(string slotKey, out string content, out string error);
        bool TryReadBackup(string slotKey, out string content, out string error);
        void WriteAtomic(string slotKey, string content);
        bool Delete(string slotKey);
    }

    /// <summary>
    /// Serializer abstraction (defaults to Unity <c>JsonUtility</c>; projects can plug in
    /// Newtonsoft.Json or another serializer if dictionaries/polymorphism are needed).
    /// </summary>
    public interface ISaveSerializer
    {
        string Serialize<T>(T value, bool prettyPrint = false);
        bool TryDeserialize<T>(string json, out T value, out string error);
    }

    /// <summary>
    /// Transforms a serialized payload JSON string from <see cref="FromVersion"/> to <see cref="ToVersion"/>.
    /// </summary>
    public interface ISaveMigration
    {
        int FromVersion { get; }
        int ToVersion { get; }
        string MigratePayload(string payloadJson);
    }

    /// <summary>
    /// Snapshot metadata describing a discovered save slot without deserializing its game payload.
    /// </summary>
    public readonly struct SaveSlotInfo
    {
        public string SlotKey { get; }
        public bool HasPrimary { get; }
        public bool HasBackup { get; }
        public int Version { get; }
        public string SavedAtUtc { get; }
        public DateTime? LastModifiedUtc { get; }
        public bool IsTamperedOrUnreadable { get; }
        public string ErrorMessage { get; }

        public bool Exists => HasPrimary || HasBackup;

        public SaveSlotInfo(
            string slotKey,
            bool hasPrimary,
            bool hasBackup,
            int version,
            string savedAtUtc,
            DateTime? lastModifiedUtc,
            bool isTamperedOrUnreadable,
            string errorMessage)
        {
            SlotKey = slotKey;
            HasPrimary = hasPrimary;
            HasBackup = hasBackup;
            Version = version;
            SavedAtUtc = savedAtUtc;
            LastModifiedUtc = lastModifiedUtc;
            IsTamperedOrUnreadable = isTamperedOrUnreadable;
            ErrorMessage = errorMessage;
        }
    }

    /// <summary>
    /// Optional capability implemented by storage backends that can enumerate existing save slots.
    /// </summary>
    public interface ISaveSlotEnumerableStorage : ISaveStorage
    {
        System.Collections.Generic.IReadOnlyList<string> EnumerateSlotKeys();
        bool TryGetLastModifiedUtc(string slotKey, out DateTime lastModifiedUtc);
    }
}
