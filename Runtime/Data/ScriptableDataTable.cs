using System;
using System.Collections.Generic;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Data
{
    /// <summary>
    /// Inspector-editable <see cref="ScriptableObject"/> data table providing O(1) dictionary lookup
    /// without per-lookup allocations, plus duplicate/null validation for Unity Editor checks.
    /// </summary>
    public abstract class ScriptableDataTable<TKey, TRow> : DataTableAssetBase, IReadOnlyDataTable<TKey, TRow>
        where TRow : IDataRow<TKey>
    {
        private const string LogModule = "Data";

        [SerializeField] private List<TRow> rows = new List<TRow>();

        private Dictionary<TKey, TRow> _lookup;
        private List<TRow> _indexedRows;
        private bool _isIndexed;

        protected virtual IEqualityComparer<TKey> KeyComparer => EqualityComparer<TKey>.Default;

        public override int RawRowCount => rows != null ? rows.Count : 0;

        public int Count
        {
            get
            {
                EnsureIndexed();
                return _indexedRows.Count;
            }
        }

        public IReadOnlyList<TRow> Rows
        {
            get
            {
                EnsureIndexed();
                return _indexedRows;
            }
        }

        protected virtual void OnEnable()
        {
            _isIndexed = false;
        }

        public void SetRows(IEnumerable<TRow> newRows)
        {
            if (rows == null)
            {
                rows = new List<TRow>();
            }
            else
            {
                rows.Clear();
            }

            if (newRows != null)
            {
                rows.AddRange(newRows);
            }

            _isIndexed = false;
            RebuildIndex(null);
        }

        public void RebuildIndex(FrameworkLogger logger = null)
        {
            IEqualityComparer<TKey> comparer = KeyComparer ?? EqualityComparer<TKey>.Default;
            if (_lookup == null)
            {
                _lookup = new Dictionary<TKey, TRow>(comparer);
            }
            else
            {
                _lookup.Clear();
            }

            if (_indexedRows == null)
            {
                _indexedRows = new List<TRow>();
            }
            else
            {
                _indexedRows.Clear();
            }

            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    TRow row = rows[i];
                    if (object.Equals(row, null))
                    {
                        logger?.Warning(LogModule, $"Table '{TableName}' row[{i}] is null and was skipped.");
                        continue;
                    }

                    TKey key = row.Id;
                    if (IsNullOrWhitespaceKey(key))
                    {
                        logger?.Warning(LogModule, $"Table '{TableName}' row[{i}] has null/empty Id and was skipped.");
                        continue;
                    }

                    if (_lookup.ContainsKey(key))
                    {
                        logger?.Warning(LogModule, $"Table '{TableName}' has duplicate Id '{key}' at row[{i}]; keeping first entry.");
                        continue;
                    }

                    _lookup.Add(key, row);
                    _indexedRows.Add(row);
                }
            }

            _isIndexed = true;
        }

        public bool ContainsKey(TKey id)
        {
            if (object.Equals(id, null))
            {
                return false;
            }

            EnsureIndexed();
            return _lookup.ContainsKey(id);
        }

        public bool TryGet(TKey id, out TRow row)
        {
            if (object.Equals(id, null))
            {
                row = default;
                return false;
            }

            EnsureIndexed();
            return _lookup.TryGetValue(id, out row);
        }

        public TRow GetRequired(TKey id)
        {
            if (!TryGet(id, out TRow row))
            {
                throw new KeyNotFoundException($"Key '{id}' was not found in data table '{TableName}'.");
            }

            return row;
        }

        public override IReadOnlyList<string> ValidateRows()
        {
            var errors = new List<string>();
            if (rows == null || rows.Count == 0)
            {
                return errors;
            }

            IEqualityComparer<TKey> comparer = KeyComparer ?? EqualityComparer<TKey>.Default;
            var seen = new HashSet<TKey>(comparer);

            for (int i = 0; i < rows.Count; i++)
            {
                TRow row = rows[i];
                if (object.Equals(row, null))
                {
                    errors.Add($"Row[{i}] is null.");
                    continue;
                }

                TKey key = row.Id;
                if (object.Equals(key, null))
                {
                    errors.Add($"Row[{i}] has null Id.");
                }
                else if (key is string strKey && string.IsNullOrWhiteSpace(strKey))
                {
                    errors.Add($"Row[{i}] has empty/whitespace Id.");
                }
                else if (!seen.Add(key))
                {
                    errors.Add($"Row[{i}] has duplicate Id '{key}'.");
                }

                ValidateCustomRow(i, row, errors);
            }

            return errors;
        }

        protected virtual void ValidateCustomRow(int index, TRow row, List<string> errors)
        {
        }

        private void EnsureIndexed()
        {
            if (!_isIndexed)
            {
                RebuildIndex(null);
            }
        }

        private static bool IsNullOrWhitespaceKey(TKey key)
        {
            if (object.Equals(key, null))
            {
                return true;
            }

            return key is string strKey && string.IsNullOrWhiteSpace(strKey);
        }
    }

    /// <summary>
    /// Immutable runtime O(1) data table constructed from JSON rows or label-loaded ScriptableObject rows.
    /// </summary>
    public sealed class MemoryDataTable<TKey, TRow> : IReadOnlyDataTable<TKey, TRow>
        where TRow : IDataRow<TKey>
    {
        private const string LogModule = "Data";

        private readonly Dictionary<TKey, TRow> _lookup;
        private readonly List<TRow> _rows;

        public string TableName { get; }
        public int Count => _rows.Count;
        public IReadOnlyList<TRow> Rows => _rows;

        public MemoryDataTable(
            string tableName,
            IEnumerable<TRow> rows,
            IEqualityComparer<TKey> comparer = null,
            FrameworkLogger logger = null)
        {
            TableName = string.IsNullOrEmpty(tableName) ? typeof(TRow).Name : tableName;
            IEqualityComparer<TKey> resolvedComparer = comparer ?? EqualityComparer<TKey>.Default;
            _lookup = new Dictionary<TKey, TRow>(resolvedComparer);
            _rows = new List<TRow>();

            if (rows == null)
            {
                return;
            }

            int index = 0;
            foreach (TRow row in rows)
            {
                if (object.Equals(row, null))
                {
                    logger?.Warning(LogModule, $"Memory table '{TableName}' row[{index}] is null and was skipped.");
                    index++;
                    continue;
                }

                TKey key = row.Id;
                if (object.Equals(key, null) || (key is string strKey && string.IsNullOrWhiteSpace(strKey)))
                {
                    logger?.Warning(LogModule, $"Memory table '{TableName}' row[{index}] has null/empty Id and was skipped.");
                    index++;
                    continue;
                }

                if (_lookup.ContainsKey(key))
                {
                    logger?.Warning(LogModule, $"Memory table '{TableName}' has duplicate Id '{key}' at row[{index}]; keeping first entry.");
                    index++;
                    continue;
                }

                _lookup.Add(key, row);
                _rows.Add(row);
                index++;
            }
        }

        public bool ContainsKey(TKey id)
        {
            return !object.Equals(id, null) && _lookup.ContainsKey(id);
        }

        public bool TryGet(TKey id, out TRow row)
        {
            if (object.Equals(id, null))
            {
                row = default;
                return false;
            }

            return _lookup.TryGetValue(id, out row);
        }

        public TRow GetRequired(TKey id)
        {
            if (!TryGet(id, out TRow row))
            {
                throw new KeyNotFoundException($"Key '{id}' was not found in data table '{TableName}'.");
            }

            return row;
        }
    }

    /// <summary>
    /// Zero-dependency helper parsing JSON arrays wrapped as <c>{"rows":[...]}</c> via <see cref="JsonUtility"/>.
    /// </summary>
    public static class JsonDataTableParser
    {
        [Serializable]
        private sealed class RowWrapper<TRow>
        {
            public TRow[] rows;
        }

        public static IReadOnlyList<TRow> ParseRows<TRow>(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return Array.Empty<TRow>();
            }

            RowWrapper<TRow> wrapper = JsonUtility.FromJson<RowWrapper<TRow>>(json);
            return wrapper?.rows ?? Array.Empty<TRow>();
        }
    }
}
