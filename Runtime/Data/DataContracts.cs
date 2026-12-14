using System.Collections.Generic;
using UnityEngine;

namespace ZeffStudio.Framework.Data
{
    /// <summary>
    /// Contract implemented by every row inside a <see cref="IReadOnlyDataTable{TKey, TRow}"/>.
    /// </summary>
    public interface IDataRow<out TKey>
    {
        TKey Id { get; }
    }

    /// <summary>
    /// Non-generic validation contract inspected by the Unity Editor Validator window.
    /// </summary>
    public interface IValidatableDataTable
    {
        string TableName { get; }
        int RawRowCount { get; }
        IReadOnlyList<string> ValidateRows();
    }

    /// <summary>
    /// Base <see cref="ScriptableObject"/> class for static config/balance tables.
    /// Enables project-wide asset scanning (<c>t:DataTableAssetBase</c>) inside Unity Editor.
    /// </summary>
    public abstract class DataTableAssetBase : ScriptableObject, IValidatableDataTable
    {
        public virtual string TableName => string.IsNullOrEmpty(name) ? GetType().Name : name;
        public abstract int RawRowCount { get; }
        public abstract IReadOnlyList<string> ValidateRows();
    }

    /// <summary>
    /// Read-only O(1)-lookup data table interface exposed by <see cref="DataRegistry"/>.
    /// </summary>
    public interface IReadOnlyDataTable<TKey, TRow> where TRow : IDataRow<TKey>
    {
        string TableName { get; }
        int Count { get; }
        IReadOnlyList<TRow> Rows { get; }
        bool ContainsKey(TKey id);
        bool TryGet(TKey id, out TRow row);
        TRow GetRequired(TKey id);
    }
}
