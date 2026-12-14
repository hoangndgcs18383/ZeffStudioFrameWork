using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeffStudio.Framework.Localization
{
    [Serializable]
    public struct LocalizationEntry
    {
        public string key;
        public string value;

        public LocalizationEntry(string key, string value)
        {
            this.key = key;
            this.value = value;
        }
    }

    /// <summary>
    /// Non-generic validation contract inspected by the Unity Editor Validator window.
    /// </summary>
    public interface IValidatableLocalizationTable
    {
        string LocaleCode { get; }
        int RawEntryCount { get; }
        IReadOnlyList<string> ValidateEntries();
    }

    public abstract class LocalizationTableAssetBase : ScriptableObject, IValidatableLocalizationTable
    {
        public abstract string LocaleCode { get; }
        public abstract int RawEntryCount { get; }
        public abstract IReadOnlyList<string> ValidateEntries();
    }

    public interface IReadOnlyLocalizationTable
    {
        string LocaleCode { get; }
        int Count { get; }
        bool ContainsKey(string key);
        bool TryGet(string key, out string value);
    }
}
