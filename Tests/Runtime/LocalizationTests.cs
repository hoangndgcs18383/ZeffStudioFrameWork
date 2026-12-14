using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Localization;

namespace ZeffStudio.Framework.Tests
{
    public sealed class LocalizationTests
    {
        [Test]
        public async Task LocalizationService_AtomicLeaseSwapFallbackFormattingBindKeyAndValidation()
        {
            var logSink = new RecordingLogSink();
            var logger = new FrameworkLogger(FrameworkLogLevel.Warning, logSink);
            var backend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(backend, logger);
            using var loc = new LocalizationService(loader, logger);
            using var bag = new LeaseBag();

            // 1. Validate ScriptableLocalizationTable errors (empty locale, duplicate keys, empty values).
            ScriptableLocalizationTable badTable = ScriptableObject.CreateInstance<ScriptableLocalizationTable>();
            badTable.Configure(string.Empty, new[]
            {
                new LocalizationEntry("dup", "First"),
                new LocalizationEntry("dup", string.Empty),
                new LocalizationEntry(string.Empty, "Blank")
            });
            IReadOnlyList<string> validationErrors = badTable.ValidateEntries();
            Assert.IsTrue(validationErrors.Count >= 4);

            // 2. Load fallback English table and active Vietnamese table.
            ScriptableLocalizationTable enTable = ScriptableObject.CreateInstance<ScriptableLocalizationTable>();
            enTable.Configure("en", new[]
            {
                new LocalizationEntry("greet", "Hello {0}"),
                new LocalizationEntry("only_en", "Fallback OK"),
                new LocalizationEntry("broken_fmt", "Broken {0")
            });

            Task<IReadOnlyLocalizationTable> enLoad = loc.LoadScriptableLocaleAsync("l10n/en", asFallback: true);
            backend.LastOperation<ScriptableLocalizationTable>().CompleteSuccess(enTable);
            await enLoad;
            Assert.AreEqual(1, backend.GetActiveRefCount("l10n/en"));

            var boundUpdates = new List<string>();
            bag.Add(loc.BindKey("greet", s => boundUpdates.Add(s), invokeImmediately: true));
            Assert.AreEqual("Hello {0}", boundUpdates[0]); // Resolves immediately from fallback 'en' table.

            ScriptableLocalizationTable viTable = ScriptableObject.CreateInstance<ScriptableLocalizationTable>();
            viTable.Configure("vi", new[]
            {
                new LocalizationEntry("greet", "Xin chào {0}")
            });

            Task<IReadOnlyLocalizationTable> viLoad = loc.LoadScriptableLocaleAsync("l10n/vi");
            backend.LastOperation<ScriptableLocalizationTable>().CompleteSuccess(viTable);
            await viLoad;

            Assert.AreEqual("vi", loc.ActiveLocaleCode);
            Assert.AreEqual("Xin chào {0}", loc.Get("greet"));
            Assert.AreEqual("Fallback OK", loc.Get("only_en")); // Falls back to en
            Assert.AreEqual("Xin chào Hùng", loc.Format("greet", "Hùng"));
            Assert.AreEqual("Broken {0", loc.Format("broken_fmt", 42)); // FormatException isolated safely
            CollectionAssert.AreEqual(new[] { "Hello {0}", "Xin chào {0}" }, boundUpdates);

            // 3. Atomic swap: failed load preserves active 'vi' table and its lease intact.
            Task<IReadOnlyLocalizationTable> failLoad = loc.LoadScriptableLocaleAsync("l10n/ko");
            backend.LastOperation<ScriptableLocalizationTable>().CompleteFailure(new InvalidOperationException("CDN 404"));
            bool caughtLoadError = false;
            try
            {
                await failLoad;
            }
            catch (AddressablesLoadException)
            {
                caughtLoadError = true;
            }

            Assert.IsTrue(caughtLoadError);
            Assert.AreEqual("vi", loc.ActiveLocaleCode);
            Assert.AreEqual(1, backend.GetActiveRefCount("l10n/vi"));

            // 4. Superseded load releases its late handle cleanly without overwriting newer active table.
            Task<IReadOnlyLocalizationTable> staleLoad = loc.LoadScriptableLocaleAsync("l10n/jp_stale");
            FakeAddressablesOperation<ScriptableLocalizationTable> staleOp = backend.LastOperation<ScriptableLocalizationTable>();

            ScriptableLocalizationTable esTable = ScriptableObject.CreateInstance<ScriptableLocalizationTable>();
            esTable.Configure("es", new[] { new LocalizationEntry("greet", "Hola {0}") });
            Task<IReadOnlyLocalizationTable> newerLoad = loc.LoadScriptableLocaleAsync("l10n/es");
            backend.LastOperation<ScriptableLocalizationTable>().CompleteSuccess(esTable);
            await newerLoad;

            Assert.AreEqual("es", loc.ActiveLocaleCode);
            Assert.AreEqual(0, backend.GetActiveRefCount("l10n/vi")); // Old active lease released on swap
            Assert.AreEqual(1, backend.GetActiveRefCount("l10n/es"));

            ScriptableLocalizationTable jpTable = ScriptableObject.CreateInstance<ScriptableLocalizationTable>();
            jpTable.Configure("jp", new[] { new LocalizationEntry("greet", "Konichiwa") });
            staleOp.CompleteSuccess(jpTable);

            bool staleCanceled = false;
            try
            {
                await staleLoad;
            }
            catch (OperationCanceledException)
            {
                staleCanceled = true;
            }

            Assert.IsTrue(staleCanceled);
            Assert.AreEqual("es", loc.ActiveLocaleCode);
            Assert.AreEqual(0, backend.GetActiveRefCount("l10n/jp_stale"));

            // 5. LoadJsonLocaleAsync releases raw TextAsset Addressables lease immediately after parse.
            var frTextAsset = new TextAsset("greet=Bonjour {0}");
            Task<IReadOnlyLocalizationTable> jsonLoad = loc.LoadJsonLocaleAsync(
                "fr",
                "l10n/fr_json",
                customParser: raw =>
                {
                    string[] kv = raw.Split('=');
                    return new[] { new LocalizationEntry(kv[0], kv[1]) };
                });
            backend.LastOperation<TextAsset>().CompleteSuccess(frTextAsset);
            await jsonLoad;

            Assert.AreEqual("fr", loc.ActiveLocaleCode);
            Assert.AreEqual("Bonjour {0}", loc.Get("greet"));
            Assert.AreEqual(0, backend.GetActiveRefCount("l10n/fr_json"));
            Assert.AreEqual(0, backend.GetActiveRefCount("l10n/es"));
            Assert.AreEqual(1, loc.OwnedLeaseCount); // Only fallback 'en' holds a Scriptable lease now

            loc.Dispose();
            Assert.AreEqual(0, backend.GetActiveRefCount("l10n/en"));
            Assert.AreEqual(0, loader.ActiveTotalLeaseCount);
        }
    }
}
