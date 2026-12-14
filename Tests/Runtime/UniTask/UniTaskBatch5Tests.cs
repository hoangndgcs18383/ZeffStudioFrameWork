#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Localization;
using ZeffStudio.Framework.Timing;
using ZeffStudio.Framework.Tweening;
using ZeffStudio.Framework.UI;
using ZeffStudio.Framework.UniTaskIntegration;

namespace ZeffStudio.Framework.Tests.UniTaskIntegration
{
    public sealed class UniTaskBatch5Tests
    {
        [Test]
        public async Task UniTaskExtensions_Batch5LocalizationDialogAndTweening_WorkWithFlagEnabled()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            var backend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(backend, logger);
            using var loc = new LocalizationService(loader, logger);
            using var time = new TimeService(logger: logger);
            using var tweens = new TweenService(time, logger);
            var host = new UITests.FakeUIHostAdapter();
            using var ui = new UIManager(loader, null, host, logger);

            // 1. Localization UniTask
            ScriptableLocalizationTable table = ScriptableObject.CreateInstance<ScriptableLocalizationTable>();
            table.Configure("en", new[] { new LocalizationEntry("title", "UniTask Ready") });

            UniTask<IReadOnlyLocalizationTable> locTask = loc.LoadScriptableLocaleUniTaskAsync("l10n/en_uni");
            backend.LastOperation<ScriptableLocalizationTable>().CompleteSuccess(table);
            IReadOnlyLocalizationTable loadedTable = await locTask;
            Assert.AreEqual("UniTask Ready", loc.Get("title"));
            Assert.AreEqual("en", loadedTable.LocaleCode);

            // 2. Dialog UniTask
            var go = new GameObject("UniDialog");
            UIDialogAndToastTests.FakeConfirmDialogView dialog = go.AddComponent<UIDialogAndToastTests.FakeConfirmDialogView>();
            host.Views[go] = dialog;

            UniTask<DialogChoice> confirmTask = ui.ConfirmUniTaskAsync("ui/uni_confirm", "Confirm", "Continue?");
            backend.LastOperation<GameObject>().CompleteSuccess(go);
            await Task.Yield();
            dialog.TriggerChoice(DialogChoice.Alternate);
            Assert.AreEqual(DialogChoice.Alternate, await confirmTask);

            // 3. Tweening UniTask
            var cgGo = new GameObject("UniCanvas");
            CanvasGroup cg = cgGo.AddComponent<CanvasGroup>();
            cg.alpha = 0f;

            UniTask fadeTask = tweens.FadeCanvasGroupUniTaskAsync(cg, 1f, 0.5f, Ease.Linear, useUnscaledTime: true, CancellationToken.None);
            tweens.Tick(0.5f);
            await fadeTask;
            Assert.AreEqual(1f, cg.alpha, 0.01f);
        }
    }
}
#endif
