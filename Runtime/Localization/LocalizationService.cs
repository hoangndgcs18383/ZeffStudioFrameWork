using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Observables;

namespace ZeffStudio.Framework.Localization
{
    /// <summary>
    /// Hot-swappable localization service backed by <see cref="AddressablesAssetLoader"/>.
    /// <para>
    /// Ownership &amp; atomicity:
    /// While loading a new locale asynchronously, the previous active locale lease stays intact so UI remains
    /// readable and unaffected if the load fails or is superseded by a newer locale change.
    /// Old leases are released only AFTER the replacement table commits. JSON <see cref="TextAsset"/>
    /// leases are released immediately after parsing into <see cref="MemoryLocalizationTable"/>.
    /// </para>
    /// </summary>
    public sealed class LocalizationService : IDisposable
    {
        private const string LogModule = "Localization";

        private readonly AddressablesAssetLoader _addressables;
        private readonly FrameworkLogger _logger;
        private readonly BindableProperty<string> _currentLocale;

        private IReadOnlyLocalizationTable _activeTable;
        private IDisposable _activeLease;
        private int _activeSwitchVersion;

        private IReadOnlyLocalizationTable _fallbackTable;
        private IDisposable _fallbackLease;
        private int _fallbackSwitchVersion;

        private bool _isDisposed;

        public IReadOnlyBindable<string> CurrentLocale => _currentLocale;
        public string ActiveLocaleCode => _currentLocale.Value;
        public string FallbackLocaleCode => _fallbackTable != null ? _fallbackTable.LocaleCode : string.Empty;
        public int ActiveEntryCount => _activeTable != null ? _activeTable.Count : 0;
        public int OwnedLeaseCount => (_activeLease != null ? 1 : 0) + (_fallbackLease != null ? 1 : 0);
        public bool HasActiveLocale => _activeTable != null;
        public bool LogMissingKeys { get; set; }
        public bool IsDisposed => _isDisposed;

        public LocalizationService(AddressablesAssetLoader addressables, FrameworkLogger logger = null)
        {
            _addressables = addressables ?? throw new ArgumentNullException(nameof(addressables));
            _logger = logger ?? new FrameworkLogger();
            _currentLocale = new BindableProperty<string>(string.Empty, StringComparer.Ordinal, _logger);
        }

        public void SetTable(IReadOnlyLocalizationTable table, bool asFallback = false, IDisposable ownedLease = null)
        {
            if (table == null)
            {
                ownedLease?.Dispose();
                throw new ArgumentNullException(nameof(table));
            }

            if (_isDisposed)
            {
                ownedLease?.Dispose();
                throw new ObjectDisposedException(nameof(LocalizationService));
            }

            if (asFallback)
            {
                _fallbackSwitchVersion++;
                CommitFallback(table, ownedLease);
            }
            else
            {
                _activeSwitchVersion++;
                CommitActive(table, ownedLease);
            }
        }

        public async Task<IReadOnlyLocalizationTable> LoadScriptableLocaleAsync(
            object addressableKey,
            bool asFallback = false,
            CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(LocalizationService));
            }

            cancellationToken.ThrowIfCancellationRequested();

            int myVersion = asFallback ? ++_fallbackSwitchVersion : ++_activeSwitchVersion;
            AssetLease<ScriptableLocalizationTable> lease =
                await _addressables.LoadAssetAsync<ScriptableLocalizationTable>(addressableKey, cancellationToken);

            int latestVersion = asFallback ? _fallbackSwitchVersion : _activeSwitchVersion;
            if (_isDisposed || cancellationToken.IsCancellationRequested || myVersion != latestVersion)
            {
                lease.Release();
                if (_isDisposed)
                {
                    throw new ObjectDisposedException(nameof(LocalizationService));
                }

                throw new OperationCanceledException(cancellationToken);
            }

            ScriptableLocalizationTable tableAsset = lease.Asset;
            if (tableAsset == null)
            {
                lease.Release();
                throw new InvalidOperationException($"Loaded ScriptableLocalizationTable '{addressableKey}' resolved to null.");
            }

            tableAsset.RebuildIndex(_logger);
            if (asFallback)
            {
                CommitFallback(tableAsset, lease);
            }
            else
            {
                CommitActive(tableAsset, lease);
            }

            return tableAsset;
        }

        public async Task<IReadOnlyLocalizationTable> LoadJsonLocaleAsync(
            string localeCode,
            object addressableKey,
            Func<string, IEnumerable<LocalizationEntry>> customParser = null,
            bool asFallback = false,
            CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(LocalizationService));
            }

            cancellationToken.ThrowIfCancellationRequested();

            int myVersion = asFallback ? ++_fallbackSwitchVersion : ++_activeSwitchVersion;
            AssetLease<TextAsset> lease =
                await _addressables.LoadAssetAsync<TextAsset>(addressableKey, cancellationToken);

            try
            {
                int latestVersion = asFallback ? _fallbackSwitchVersion : _activeSwitchVersion;
                if (_isDisposed || cancellationToken.IsCancellationRequested || myVersion != latestVersion)
                {
                    if (_isDisposed)
                    {
                        throw new ObjectDisposedException(nameof(LocalizationService));
                    }

                    throw new OperationCanceledException(cancellationToken);
                }

                string rawJson = lease.Asset != null ? lease.Asset.text : string.Empty;
                string parsedLocaleCode = string.Empty;
                IEnumerable<LocalizationEntry> parsedEntries = customParser != null
                    ? customParser(rawJson)
                    : JsonLocalizationTableParser.ParseEntries(rawJson, out parsedLocaleCode);

                string resolvedLocale = !string.IsNullOrWhiteSpace(localeCode) ? localeCode : parsedLocaleCode;
                var table = new MemoryLocalizationTable(resolvedLocale, parsedEntries, _logger);

                if (asFallback)
                {
                    CommitFallback(table, ownedLease: null);
                }
                else
                {
                    CommitActive(table, ownedLease: null);
                }

                return table;
            }
            finally
            {
                // Parsed JSON resides purely in MemoryLocalizationTable, so release raw TextAsset immediately.
                lease.Release();
            }
        }

        public bool TryGet(string key, out string value)
        {
            if (string.IsNullOrEmpty(key))
            {
                value = null;
                return false;
            }

            if (_activeTable != null && _activeTable.TryGet(key, out value))
            {
                return true;
            }

            if (_fallbackTable != null && _fallbackTable.TryGet(key, out value))
            {
                return true;
            }

            value = null;
            return false;
        }

        public string Get(string key, string defaultValue = null)
        {
            if (TryGet(key, out string value))
            {
                return value;
            }

            if (LogMissingKeys)
            {
                _logger.Warning(LogModule, $"Missing localization key '{key ?? string.Empty}' for locale '{ActiveLocaleCode}'.");
            }

            if (defaultValue != null)
            {
                return defaultValue;
            }

            return $"[{key ?? string.Empty}]";
        }

        public string Format<T0>(string key, T0 arg0)
        {
            string template = Get(key);
            try
            {
                return string.Format(template, arg0);
            }
            catch (FormatException ex)
            {
                _logger.Error(LogModule, $"Format error for key '{key}': {ex.Message}");
                return template;
            }
        }

        public string Format<T0, T1>(string key, T0 arg0, T1 arg1)
        {
            string template = Get(key);
            try
            {
                return string.Format(template, arg0, arg1);
            }
            catch (FormatException ex)
            {
                _logger.Error(LogModule, $"Format error for key '{key}': {ex.Message}");
                return template;
            }
        }

        public string Format(string key, params object[] args)
        {
            string template = Get(key);
            if (args == null || args.Length == 0)
            {
                return template;
            }

            try
            {
                return string.Format(template, args);
            }
            catch (FormatException ex)
            {
                _logger.Error(LogModule, $"Format error for key '{key}': {ex.Message}");
                return template;
            }
        }

        public IDisposable BindKey(string key, Action<string> onResolved, bool invokeImmediately = true)
        {
            if (onResolved == null)
            {
                throw new ArgumentNullException(nameof(onResolved));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"Ignored BindKey('{key}') because LocalizationService is disposed.");
                return BindableSubscription.Empty;
            }

            return _currentLocale.Bind(_ => onResolved(Get(key)), invokeImmediately);
        }

        public void UnloadAll()
        {
            _activeSwitchVersion++;
            _fallbackSwitchVersion++;

            _activeTable = null;
            if (_activeLease != null)
            {
                IDisposable activeLease = _activeLease;
                _activeLease = null;
                activeLease.Dispose();
            }

            _fallbackTable = null;
            if (_fallbackLease != null)
            {
                IDisposable fallbackLease = _fallbackLease;
                _fallbackLease = null;
                fallbackLease.Dispose();
            }

            if (!_isDisposed)
            {
                _currentLocale.SetValue(string.Empty, forceNotify: true);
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
            _currentLocale.Dispose();
        }

        private void CommitActive(IReadOnlyLocalizationTable table, IDisposable ownedLease)
        {
            IDisposable previousLease = _activeLease;
            _activeTable = table;
            _activeLease = ownedLease;

            if (previousLease != null && !ReferenceEquals(previousLease, ownedLease))
            {
                previousLease.Dispose();
            }

            _currentLocale.SetValue(table.LocaleCode ?? string.Empty, forceNotify: true);
        }

        private void CommitFallback(IReadOnlyLocalizationTable table, IDisposable ownedLease)
        {
            IDisposable previousLease = _fallbackLease;
            _fallbackTable = table;
            _fallbackLease = ownedLease;

            if (previousLease != null && !ReferenceEquals(previousLease, ownedLease))
            {
                previousLease.Dispose();
            }

            if (_activeTable != null)
            {
                _currentLocale.Notify();
            }
        }
    }
}
