using System;
using System.Collections.Generic;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Localization
{
    /// <summary>
    /// Inspector-editable <see cref="ScriptableObject"/> string table for a single locale.
    /// Indexed by ordinal string key for O(1) runtime lookup without per-lookup allocations.
    /// </summary>
    [CreateAssetMenu(fileName = "LocalizationTable", menuName = "Zeff Studio/Localization/Localization Table")]
    public sealed class ScriptableLocalizationTable : LocalizationTableAssetBase, IReadOnlyLocalizationTable
    {
        private const string LogModule = "Localization";

        [SerializeField] private string localeCode = "en";
        [SerializeField] private List<LocalizationEntry> entries = new List<LocalizationEntry>();

        private Dictionary<string, string> _lookup;
        private bool _isIndexed;

        public override string LocaleCode => localeCode ?? string.Empty;
        public override int RawEntryCount => entries != null ? entries.Count : 0;

        public int Count
        {
            get
            {
                EnsureIndexed();
                return _lookup.Count;
            }
        }

        private void OnEnable()
        {
            _isIndexed = false;
        }

        public void Configure(string code, IEnumerable<LocalizationEntry> items)
        {
            localeCode = code ?? string.Empty;
            if (entries == null)
            {
                entries = new List<LocalizationEntry>();
            }
            else
            {
                entries.Clear();
            }

            if (items != null)
            {
                entries.AddRange(items);
            }

            _isIndexed = false;
            RebuildIndex(null);
        }

        public void RebuildIndex(FrameworkLogger logger = null)
        {
            if (_lookup == null)
            {
                _lookup = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            else
            {
                _lookup.Clear();
            }

            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    LocalizationEntry entry = entries[i];
                    if (string.IsNullOrWhiteSpace(entry.key))
                    {
                        logger?.Warning(LogModule, $"Locale '{LocaleCode}' entry[{i}] has empty key and was skipped.");
                        continue;
                    }

                    if (_lookup.ContainsKey(entry.key))
                    {
                        logger?.Warning(LogModule, $"Locale '{LocaleCode}' has duplicate key '{entry.key}' at entry[{i}]; keeping first entry.");
                        continue;
                    }

                    _lookup.Add(entry.key, entry.value ?? string.Empty);
                }
            }

            _isIndexed = true;
        }

        public bool ContainsKey(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            EnsureIndexed();
            return _lookup.ContainsKey(key);
        }

        public bool TryGet(string key, out string value)
        {
            if (string.IsNullOrEmpty(key))
            {
                value = null;
                return false;
            }

            EnsureIndexed();
            return _lookup.TryGetValue(key, out value);
        }

        public override IReadOnlyList<string> ValidateEntries()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(localeCode))
            {
                errors.Add("LocaleCode is empty.");
            }

            if (entries == null || entries.Count == 0)
            {
                return errors;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                LocalizationEntry entry = entries[i];
                if (string.IsNullOrWhiteSpace(entry.key))
                {
                    errors.Add($"Entry[{i}] has null/empty key.");
                    continue;
                }

                if (!seen.Add(entry.key))
                {
                    errors.Add($"Entry[{i}] has duplicate key '{entry.key}'.");
                }

                if (string.IsNullOrEmpty(entry.value))
                {
                    errors.Add($"Entry[{i}] ('{entry.key}') has empty value.");
                }
            }

            return errors;
        }

        private void EnsureIndexed()
        {
            if (!_isIndexed)
            {
                RebuildIndex(null);
            }
        }
    }

    public sealed class MemoryLocalizationTable : IReadOnlyLocalizationTable
    {
        private const string LogModule = "Localization";

        private readonly Dictionary<string, string> _lookup = new Dictionary<string, string>(StringComparer.Ordinal);

        public string LocaleCode { get; }
        public int Count => _lookup.Count;

        public MemoryLocalizationTable(
            string localeCode,
            IEnumerable<LocalizationEntry> entries,
            FrameworkLogger logger = null)
        {
            LocaleCode = localeCode ?? string.Empty;
            if (entries == null)
            {
                return;
            }

            int index = 0;
            foreach (LocalizationEntry entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.key))
                {
                    logger?.Warning(LogModule, $"Memory locale '{LocaleCode}' entry[{index}] has empty key and was skipped.");
                    index++;
                    continue;
                }

                if (_lookup.ContainsKey(entry.key))
                {
                    logger?.Warning(LogModule, $"Memory locale '{LocaleCode}' has duplicate key '{entry.key}' at entry[{index}].");
                    index++;
                    continue;
                }

                _lookup.Add(entry.key, entry.value ?? string.Empty);
                index++;
            }
        }

        public bool ContainsKey(string key) => !string.IsNullOrEmpty(key) && _lookup.ContainsKey(key);

        public bool TryGet(string key, out string value)
        {
            if (string.IsNullOrEmpty(key))
            {
                value = null;
                return false;
            }

            return _lookup.TryGetValue(key, out value);
        }
    }

    public static class JsonLocalizationTableParser
    {
        [Serializable]
        private sealed class JsonTablePayload
        {
            public string localeCode;
            public LocalizationEntry[] entries;
        }

        public static IReadOnlyList<LocalizationEntry> ParseEntries(string json, out string parsedLocaleCode)
        {
            parsedLocaleCode = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                return Array.Empty<LocalizationEntry>();
            }

            JsonTablePayload payload = JsonUtility.FromJson<JsonTablePayload>(json);
            if (payload == null)
            {
                return Array.Empty<LocalizationEntry>();
            }

            parsedLocaleCode = payload.localeCode ?? string.Empty;
            return payload.entries ?? Array.Empty<LocalizationEntry>();
        }
    }
}
