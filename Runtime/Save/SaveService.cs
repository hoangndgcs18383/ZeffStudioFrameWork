using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Save
{
    /// <summary>
    /// Versioned save/load service providing atomic persistence, automatic <c>.bak</c> recovery
    /// when the primary file is corrupted, and sequential schema migrations per slot.
    /// </summary>
    public sealed class SaveService
    {
        private const string LogModule = "Save";

        private readonly ISaveStorage _storage;
        private readonly ISaveSerializer _serializer;
        private readonly FrameworkLogger _logger;
        private readonly Dictionary<string, List<ISaveMigration>> _migrationsBySlot = new Dictionary<string, List<ISaveMigration>>();
        private readonly object _ioLock = new object();

        public ISaveStorage Storage => _storage;
        public ISaveSerializer Serializer => _serializer;

        public SaveService(
            ISaveStorage storage = null,
            ISaveSerializer serializer = null,
            FrameworkLogger logger = null)
        {
            _storage = storage ?? new AtomicFileSaveStorage();
            _serializer = serializer ?? UnityJsonSaveSerializer.Instance;
            _logger = logger ?? new FrameworkLogger();
        }

        public void RegisterMigration(string slotKey, ISaveMigration migration)
        {
            AtomicFileSaveStorage.ValidateSlotKey(slotKey);
            if (migration == null)
            {
                throw new ArgumentNullException(nameof(migration));
            }

            if (migration.ToVersion <= migration.FromVersion)
            {
                throw new ArgumentException(
                    $"Migration for slot '{slotKey}' must advance version (From={migration.FromVersion}, To={migration.ToVersion}).",
                    nameof(migration));
            }

            if (!_migrationsBySlot.TryGetValue(slotKey, out List<ISaveMigration> list))
            {
                list = new List<ISaveMigration>();
                _migrationsBySlot.Add(slotKey, list);
            }

            list.Add(migration);
        }

        public bool Exists(string slotKey)
        {
            AtomicFileSaveStorage.ValidateSlotKey(slotKey);
            lock (_ioLock)
            {
                return _storage.Exists(slotKey);
            }
        }

        public bool Delete(string slotKey)
        {
            AtomicFileSaveStorage.ValidateSlotKey(slotKey);
            lock (_ioLock)
            {
                return _storage.Delete(slotKey);
            }
        }

        public IReadOnlyList<SaveSlotInfo> ListSlots(string prefix = null)
        {
            if (!(_storage is ISaveSlotEnumerableStorage enumerable))
            {
                return Array.Empty<SaveSlotInfo>();
            }

            IReadOnlyList<string> keys;
            lock (_ioLock)
            {
                keys = enumerable.EnumerateSlotKeys();
            }

            var results = new List<SaveSlotInfo>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                if (!string.IsNullOrEmpty(prefix) && !key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add(GetSlotInfo(key));
            }

            return results;
        }

        public SaveSlotInfo GetSlotInfo(string slotKey)
        {
            AtomicFileSaveStorage.ValidateSlotKey(slotKey);
            string primaryRaw;
            string primaryErr;
            string backupRaw = null;
            string backupErr = null;
            bool hasPrimary;
            bool hasBackup;
            DateTime? modifiedUtc = null;

            lock (_ioLock)
            {
                hasPrimary = _storage.TryReadPrimary(slotKey, out primaryRaw, out primaryErr);
                hasBackup = _storage.TryReadBackup(slotKey, out backupRaw, out backupErr);

                if (_storage is ISaveSlotEnumerableStorage enumerable
                    && enumerable.TryGetLastModifiedUtc(slotKey, out DateTime ts))
                {
                    modifiedUtc = ts;
                }
            }

            bool physicalPrimary = hasPrimary || !string.IsNullOrEmpty(primaryErr);
            bool physicalBackup = hasBackup || !string.IsNullOrEmpty(backupErr);

            string envelopeJson = hasPrimary ? primaryRaw : (hasBackup ? backupRaw : null);
            if (!string.IsNullOrEmpty(envelopeJson))
            {
                if (_serializer.TryDeserialize(envelopeJson, out SaveEnvelope envelope, out string envErr)
                    && envelope != null
                    && envelope.version >= 1)
                {
                    return new SaveSlotInfo(
                        slotKey,
                        hasPrimary: physicalPrimary,
                        hasBackup: physicalBackup,
                        version: envelope.version,
                        savedAtUtc: envelope.savedAtUtc,
                        lastModifiedUtc: modifiedUtc,
                        isTamperedOrUnreadable: false,
                        errorMessage: null);
                }

                return new SaveSlotInfo(
                    slotKey,
                    hasPrimary: physicalPrimary,
                    hasBackup: physicalBackup,
                    version: 0,
                    savedAtUtc: null,
                    lastModifiedUtc: modifiedUtc,
                    isTamperedOrUnreadable: true,
                    errorMessage: envErr ?? "Invalid save envelope.");
            }

            bool unreadable = !string.IsNullOrEmpty(primaryErr) || !string.IsNullOrEmpty(backupErr);
            return new SaveSlotInfo(
                slotKey,
                hasPrimary: physicalPrimary,
                hasBackup: physicalBackup,
                version: 0,
                savedAtUtc: null,
                lastModifiedUtc: modifiedUtc,
                isTamperedOrUnreadable: unreadable,
                errorMessage: primaryErr ?? backupErr);
        }

        public bool CopySlot(string sourceSlotKey, string destinationSlotKey)
        {
            AtomicFileSaveStorage.ValidateSlotKey(sourceSlotKey);
            AtomicFileSaveStorage.ValidateSlotKey(destinationSlotKey);
            if (string.Equals(sourceSlotKey, destinationSlotKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            lock (_ioLock)
            {
                if (!_storage.TryReadPrimary(sourceSlotKey, out string content, out string err)
                    && !_storage.TryReadBackup(sourceSlotKey, out content, out err))
                {
                    if (!string.IsNullOrEmpty(err))
                    {
                        _logger.Warning(LogModule, $"CopySlot failed reading '{sourceSlotKey}': {err}");
                    }

                    return false;
                }

                try
                {
                    _storage.WriteAtomic(destinationSlotKey, content);
                    return true;
                }
                catch (Exception ex)
                {
                    _logger.Error(LogModule, $"CopySlot failed writing '{destinationSlotKey}': {ex.Message}");
                    return false;
                }
            }
        }

        public bool Save<T>(string slotKey, T data, int schemaVersion = 1, bool prettyPrint = false)
        {
            AtomicFileSaveStorage.ValidateSlotKey(slotKey);
            if (schemaVersion < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(schemaVersion), "Schema version must be >= 1.");
            }

            try
            {
                string payloadJson = _serializer.Serialize(data, prettyPrint);
                var envelope = new SaveEnvelope
                {
                    version = schemaVersion,
                    savedAtUtc = DateTime.UtcNow.ToString("O"),
                    payloadJson = payloadJson
                };

                string envelopeJson = _serializer.Serialize(envelope, prettyPrint);
                lock (_ioLock)
                {
                    _storage.WriteAtomic(slotKey, envelopeJson);
                }

                _logger.Verbose(LogModule, $"Saved slot '{slotKey}' (v{schemaVersion}).");
                return true;
            }
            catch (Exception ex)
            {
                _logger.Error(LogModule, $"Failed to save slot '{slotKey}': {ex.Message}");
                return false;
            }
        }

        public SaveLoadResult<T> Load<T>(
            string slotKey,
            int targetSchemaVersion = 1,
            Func<T> defaultFactory = null,
            bool persistIfMigrated = false)
        {
            AtomicFileSaveStorage.ValidateSlotKey(slotKey);
            if (targetSchemaVersion < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(targetSchemaVersion), "Target schema version must be >= 1.");
            }

            string primaryJson;
            string primaryError;
            string backupJson = null;
            string backupError = null;
            bool hasPrimary;
            bool hasBackup;

            lock (_ioLock)
            {
                hasPrimary = _storage.TryReadPrimary(slotKey, out primaryJson, out primaryError);
                hasBackup = !hasPrimary && _storage.TryReadBackup(slotKey, out backupJson, out backupError);
            }

            if (hasPrimary)
            {
                SaveLoadResult<T> primaryResult = TryDecodeAndMigrate<T>(
                    slotKey,
                    primaryJson,
                    targetSchemaVersion,
                    usedBackup: false,
                    persistIfMigrated);

                if (primaryResult.HasData)
                {
                    return primaryResult;
                }

                _logger.Warning(
                    LogModule,
                    $"Primary save for '{slotKey}' failed to load ({primaryResult.ErrorMessage}). Attempting .bak recovery.");

                lock (_ioLock)
                {
                    hasBackup = _storage.TryReadBackup(slotKey, out backupJson, out backupError);
                }

                if (!hasBackup)
                {
                    return new SaveLoadResult<T>(
                        SaveLoadStatus.Failed,
                        defaultFactory != null ? defaultFactory() : default,
                        primaryResult.OriginalVersion,
                        targetSchemaVersion,
                        usedBackup: false,
                        errorMessage: primaryResult.ErrorMessage);
                }
            }

            if (hasBackup)
            {
                SaveLoadResult<T> backupResult = TryDecodeAndMigrate<T>(
                    slotKey,
                    backupJson,
                    targetSchemaVersion,
                    usedBackup: true,
                    persistIfMigrated);

                if (backupResult.HasData)
                {
                    _logger.Warning(LogModule, $"Recovered slot '{slotKey}' from backup file.");
                    return backupResult;
                }

                return new SaveLoadResult<T>(
                    SaveLoadStatus.Failed,
                    defaultFactory != null ? defaultFactory() : default,
                    backupResult.OriginalVersion,
                    targetSchemaVersion,
                    usedBackup: true,
                    errorMessage: backupResult.ErrorMessage);
            }

            if (!string.IsNullOrEmpty(primaryError) || !string.IsNullOrEmpty(backupError))
            {
                string combined = primaryError ?? backupError;
                _logger.Error(LogModule, $"Failed to read slot '{slotKey}': {combined}");
                return new SaveLoadResult<T>(
                    SaveLoadStatus.Failed,
                    defaultFactory != null ? defaultFactory() : default,
                    0,
                    targetSchemaVersion,
                    usedBackup: false,
                    errorMessage: combined);
            }

            return new SaveLoadResult<T>(
                SaveLoadStatus.NotFound,
                defaultFactory != null ? defaultFactory() : default,
                0,
                targetSchemaVersion,
                usedBackup: false,
                errorMessage: null);
        }

        public Task<bool> SaveAsync<T>(
            string slotKey,
            T data,
            int schemaVersion = 1,
            bool prettyPrint = false,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<bool>(cancellationToken);
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            return Task.FromResult(Save(slotKey, data, schemaVersion, prettyPrint));
#else
            return Task.Run(() => Save(slotKey, data, schemaVersion, prettyPrint), cancellationToken);
#endif
        }

        public Task<SaveLoadResult<T>> LoadAsync<T>(
            string slotKey,
            int targetSchemaVersion = 1,
            Func<T> defaultFactory = null,
            bool persistIfMigrated = false,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<SaveLoadResult<T>>(cancellationToken);
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            return Task.FromResult(Load(slotKey, targetSchemaVersion, defaultFactory, persistIfMigrated));
#else
            return Task.Run(() => Load(slotKey, targetSchemaVersion, defaultFactory, persistIfMigrated), cancellationToken);
#endif
        }

        private SaveLoadResult<T> TryDecodeAndMigrate<T>(
            string slotKey,
            string envelopeJson,
            int targetVersion,
            bool usedBackup,
            bool persistIfMigrated)
        {
            if (!_serializer.TryDeserialize(envelopeJson, out SaveEnvelope envelope, out string envError)
                || envelope == null
                || envelope.version < 1
                || string.IsNullOrWhiteSpace(envelope.payloadJson))
            {
                string err = envError ?? "Save envelope is invalid or missing version/payloadJson.";
                return new SaveLoadResult<T>(SaveLoadStatus.Failed, default, 0, targetVersion, usedBackup, err);
            }

            int originalVersion = envelope.version;
            string payloadJson = envelope.payloadJson;

            if (originalVersion > targetVersion)
            {
                string err = $"Slot '{slotKey}' save version (v{originalVersion}) is newer than supported version (v{targetVersion}).";
                _logger.Warning(LogModule, err);
                return new SaveLoadResult<T>(SaveLoadStatus.Failed, default, originalVersion, targetVersion, usedBackup, err);
            }

            bool migrated = false;
            int currentVersion = originalVersion;

            if (currentVersion < targetVersion)
            {
                if (!TryRunMigrationChain(slotKey, ref currentVersion, targetVersion, ref payloadJson, out string migrateError))
                {
                    _logger.Error(LogModule, migrateError);
                    return new SaveLoadResult<T>(SaveLoadStatus.Failed, default, originalVersion, targetVersion, usedBackup, migrateError);
                }

                migrated = true;
            }

            if (!_serializer.TryDeserialize(payloadJson, out T data, out string dataError))
            {
                return new SaveLoadResult<T>(SaveLoadStatus.Failed, default, originalVersion, currentVersion, usedBackup, dataError);
            }

            if (migrated && persistIfMigrated)
            {
                Save(slotKey, data, currentVersion);
            }

            SaveLoadStatus status = usedBackup
                ? SaveLoadStatus.LoadedFromBackup
                : (migrated ? SaveLoadStatus.Migrated : SaveLoadStatus.Loaded);

            return new SaveLoadResult<T>(status, data, originalVersion, currentVersion, usedBackup, null);
        }

        private bool TryRunMigrationChain(
            string slotKey,
            ref int currentVersion,
            int targetVersion,
            ref string payloadJson,
            out string error)
        {
            if (!_migrationsBySlot.TryGetValue(slotKey, out List<ISaveMigration> migrations) || migrations.Count == 0)
            {
                error = $"No migration registered for slot '{slotKey}' from v{currentVersion} to v{targetVersion}.";
                return false;
            }

            int guard = 0;
            while (currentVersion < targetVersion)
            {
                if (++guard > 128)
                {
                    error = $"Migration loop guard triggered for slot '{slotKey}' at v{currentVersion}.";
                    return false;
                }

                ISaveMigration next = null;
                for (int i = 0; i < migrations.Count; i++)
                {
                    ISaveMigration candidate = migrations[i];
                    if (candidate.FromVersion == currentVersion && candidate.ToVersion <= targetVersion)
                    {
                        if (next == null || candidate.ToVersion > next.ToVersion)
                        {
                            next = candidate;
                        }
                    }
                }

                if (next == null)
                {
                    error = $"Missing migration step for slot '{slotKey}' starting at v{currentVersion} (target v{targetVersion}).";
                    return false;
                }

                try
                {
                    payloadJson = next.MigratePayload(payloadJson);
                    currentVersion = next.ToVersion;
                }
                catch (Exception ex)
                {
                    error = $"Migration v{next.FromVersion}->v{next.ToVersion} failed for slot '{slotKey}': {ex.Message}";
                    return false;
                }
            }

            error = null;
            return true;
        }
    }
}
