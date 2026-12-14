using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Data
{
    /// <summary>
    /// Central static config &amp; balance table registry backed by <see cref="AddressablesAssetLoader"/>.
    /// <para>
    /// Ownership rule:
    /// <list type="bullet">
    /// <item><description><see cref="ScriptableDataTable{TKey, TRow}"/> assets keep their <see cref="AssetLease{T}"/> inside <see cref="DataRegistry"/> until <see cref="UnloadTable{TKey, TRow}"/> or <see cref="Dispose"/>.</description></item>
    /// <item><description>Label-grouped asset rows keep their <see cref="AssetGroupLease{T}"/> until unloaded or disposed.</description></item>
    /// <item><description>JSON tables release their temporary <see cref="TextAsset"/> lease immediately after parsing into <see cref="MemoryDataTable{TKey, TRow}"/>.</description></item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class DataRegistry : IDisposable
    {
        private const string LogModule = "Data";

        private readonly AddressablesAssetLoader _addressables;
        private readonly FrameworkLogger _logger;
        private readonly Dictionary<(Type KeyType, Type RowType), RegisteredTableEntry> _tables =
            new Dictionary<(Type KeyType, Type RowType), RegisteredTableEntry>();

        private bool _isDisposed;

        public int LoadedTableCount => _tables.Count;

        public int OwnedLeaseCount
        {
            get
            {
                int count = 0;
                foreach (RegisteredTableEntry entry in _tables.Values)
                {
                    if (entry.OwnedLease != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public bool IsDisposed => _isDisposed;

        public DataRegistry(AddressablesAssetLoader addressables, FrameworkLogger logger = null)
        {
            _addressables = addressables ?? throw new ArgumentNullException(nameof(addressables));
            _logger = logger ?? new FrameworkLogger();
        }

        public void RegisterTable<TKey, TRow>(
            IReadOnlyDataTable<TKey, TRow> table,
            IDisposable ownedLease = null) where TRow : IDataRow<TKey>
        {
            if (table == null)
            {
                ownedLease?.Dispose();
                throw new ArgumentNullException(nameof(table));
            }

            if (_isDisposed)
            {
                ownedLease?.Dispose();
                throw new ObjectDisposedException(nameof(DataRegistry));
            }

            (Type, Type) key = (typeof(TKey), typeof(TRow));
            if (_tables.TryGetValue(key, out RegisteredTableEntry existing))
            {
                if (existing.OwnedLease != null && !ReferenceEquals(existing.OwnedLease, ownedLease))
                {
                    existing.OwnedLease.Dispose();
                }

                _logger.Warning(LogModule, $"Replaced already-loaded data table for row '{typeof(TRow).Name}'.");
            }

            _tables[key] = new RegisteredTableEntry(table, ownedLease);
        }

        public bool IsLoaded<TKey, TRow>() where TRow : IDataRow<TKey>
        {
            return _tables.ContainsKey((typeof(TKey), typeof(TRow)));
        }

        public bool TryGetTable<TKey, TRow>(out IReadOnlyDataTable<TKey, TRow> table)
            where TRow : IDataRow<TKey>
        {
            if (_tables.TryGetValue((typeof(TKey), typeof(TRow)), out RegisteredTableEntry entry)
                && entry.Table is IReadOnlyDataTable<TKey, TRow> typed)
            {
                table = typed;
                return true;
            }

            table = null;
            return false;
        }

        public IReadOnlyDataTable<TKey, TRow> GetTable<TKey, TRow>() where TRow : IDataRow<TKey>
        {
            if (!TryGetTable<TKey, TRow>(out IReadOnlyDataTable<TKey, TRow> table))
            {
                throw new InvalidOperationException(
                    $"Data table for row type '{typeof(TRow).Name}' (key '{typeof(TKey).Name}') is not loaded.");
            }

            return table;
        }

        public bool TryGetRow<TKey, TRow>(TKey id, out TRow row) where TRow : IDataRow<TKey>
        {
            if (TryGetTable<TKey, TRow>(out IReadOnlyDataTable<TKey, TRow> table))
            {
                return table.TryGet(id, out row);
            }

            row = default;
            return false;
        }

        public TRow GetRequiredRow<TKey, TRow>(TKey id) where TRow : IDataRow<TKey>
        {
            return GetTable<TKey, TRow>().GetRequired(id);
        }

        public async Task<IReadOnlyDataTable<TKey, TRow>> LoadScriptableTableAsync<TTable, TKey, TRow>(
            object addressableKey,
            CancellationToken cancellationToken = default)
            where TTable : ScriptableDataTable<TKey, TRow>
            where TRow : IDataRow<TKey>
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(DataRegistry));
            }

            AssetLease<TTable> lease = await _addressables.LoadAssetAsync<TTable>(addressableKey, cancellationToken);
            if (_isDisposed)
            {
                lease.Release();
                throw new ObjectDisposedException(nameof(DataRegistry));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                lease.Release();
                throw new OperationCanceledException(cancellationToken);
            }

            TTable tableAsset = lease.Asset;
            if (tableAsset == null)
            {
                lease.Release();
                throw new InvalidOperationException($"Loaded ScriptableDataTable '{addressableKey}' resolved to null.");
            }

            tableAsset.RebuildIndex(_logger);
            RegisterTable<TKey, TRow>(tableAsset, lease);
            return tableAsset;
        }

        public async Task<IReadOnlyDataTable<TKey, TRow>> LoadAssetRowsByLabelAsync<TKey, TRow>(
            string label,
            IEqualityComparer<TKey> comparer = null,
            CancellationToken cancellationToken = default)
            where TRow : UnityEngine.Object, IDataRow<TKey>
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(DataRegistry));
            }

            AssetGroupLease<TRow> groupLease = await _addressables.LoadAssetsByLabelAsync<TRow>(label, cancellationToken);
            if (_isDisposed)
            {
                groupLease.Release();
                throw new ObjectDisposedException(nameof(DataRegistry));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                groupLease.Release();
                throw new OperationCanceledException(cancellationToken);
            }

            var table = new MemoryDataTable<TKey, TRow>(label, groupLease.Assets, comparer, _logger);
            RegisterTable<TKey, TRow>(table, groupLease);
            return table;
        }

        public async Task<IReadOnlyDataTable<TKey, TRow>> LoadJsonTableAsync<TKey, TRow>(
            object addressableKey,
            Func<string, IEnumerable<TRow>> customParser = null,
            string tableName = null,
            IEqualityComparer<TKey> comparer = null,
            CancellationToken cancellationToken = default)
            where TRow : IDataRow<TKey>
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(DataRegistry));
            }

            AssetLease<TextAsset> lease = await _addressables.LoadAssetAsync<TextAsset>(addressableKey, cancellationToken);
            try
            {
                if (_isDisposed)
                {
                    throw new ObjectDisposedException(nameof(DataRegistry));
                }

                cancellationToken.ThrowIfCancellationRequested();

                string json = lease.Asset != null ? lease.Asset.text : string.Empty;
                IEnumerable<TRow> parsedRows = customParser != null
                    ? customParser(json)
                    : JsonDataTableParser.ParseRows<TRow>(json);

                string resolvedName = !string.IsNullOrEmpty(tableName)
                    ? tableName
                    : _addressables.DescribeKey(addressableKey);

                var table = new MemoryDataTable<TKey, TRow>(resolvedName, parsedRows, comparer, _logger);
                RegisterTable<TKey, TRow>(table, ownedLease: null);
                return table;
            }
            finally
            {
                // Parsed JSON data resides purely in MemoryDataTable, so the raw TextAsset handle releases right away.
                lease.Release();
            }
        }

        public bool UnloadTable<TKey, TRow>() where TRow : IDataRow<TKey>
        {
            (Type, Type) key = (typeof(TKey), typeof(TRow));
            if (!_tables.TryGetValue(key, out RegisteredTableEntry entry))
            {
                return false;
            }

            _tables.Remove(key);
            entry.OwnedLease?.Dispose();
            return true;
        }

        public void UnloadAll()
        {
            if (_tables.Count == 0)
            {
                return;
            }

            var entries = new List<RegisteredTableEntry>(_tables.Values);
            _tables.Clear();

            for (int i = entries.Count - 1; i >= 0; i--)
            {
                entries[i].OwnedLease?.Dispose();
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            UnloadAll();
        }

        private sealed class RegisteredTableEntry
        {
            public readonly object Table;
            public readonly IDisposable OwnedLease;

            public RegisteredTableEntry(object table, IDisposable ownedLease)
            {
                Table = table;
                OwnedLease = ownedLease;
            }
        }
    }
}
