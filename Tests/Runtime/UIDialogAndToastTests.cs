using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.UI;

namespace ZeffStudio.Framework.Tests
{
    public sealed class UIDialogAndToastTests
    {
        public sealed class FakeConfirmDialogView : UIDialogViewBase<DialogChoice>
        {
            public ConfirmDialogPayload LastPayload { get; private set; }
            public override DialogChoice DefaultDismissResult => DialogChoice.Dismissed;

            public override Task OnShowAsync(object payload, CancellationToken cancellationToken)
            {
                LastPayload = payload as ConfirmDialogPayload;
                return Task.CompletedTask;
            }

            public void TriggerChoice(DialogChoice choice) => CompleteDialog(choice);
        }

        public sealed class FakeToastView : UIToastViewBase
        {
            public readonly List<string> ShownMessages = new List<string>();
            public int HiddenCount { get; private set; }

            public override void OnToastShown(ToastRequest request)
            {
                ShownMessages.Add(request.Message);
            }

            public override void OnToastHidden()
            {
                HiddenCount++;
            }
        }

        [Test]
        public async Task UIDialog_ResolvesChoice_HandlesBackButtonDismissAndCallerCancellation_WithPooling()
        {
            var backend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var host = new UITests.FakeUIHostAdapter();
            using var ui = new UIManager(loader, null, host, new FrameworkLogger(FrameworkLogLevel.None));

            var go = new GameObject("ConfirmDialog");
            FakeConfirmDialogView dialogView = go.AddComponent<FakeConfirmDialogView>();
            host.Views[go] = dialogView;

            // 1. Open dialog (Pooled) and resolve via CompleteDialog(DialogChoice.Confirm).
            Task<DialogChoice> confirmTask = ui.ConfirmAsync(
                "ui/confirm",
                "Quit Game",
                "Save before quitting?",
                lifetime: UIViewLifetime.Pooled);
            backend.LastOperation<GameObject>().CompleteSuccess(go);
            await Task.Yield();

            Assert.AreEqual("Quit Game", dialogView.LastPayload.Title);
            Assert.AreEqual(1, ui.ActiveViewCount);

            dialogView.TriggerChoice(DialogChoice.Confirm);
            DialogChoice choice = await confirmTask;

            Assert.AreEqual(DialogChoice.Confirm, choice);
            Assert.AreEqual(0, ui.ActiveViewCount);
            Assert.AreEqual(1, ui.CachedViewCount);
            Assert.IsFalse(ui.IsInputLocked);
            Assert.AreEqual(1, backend.GetActiveRefCount("ui/confirm"));

            // 2. Reopen pooled dialog (no extra Addressables op) and dismiss via Back button.
            int beforeOps = backend.CreatedOperations.Count;
            Task<DialogChoice> backTask = ui.ConfirmAsync("ui/confirm", "Back Test", "Dismiss me?", lifetime: UIViewLifetime.Pooled);
            await Task.Yield();
            Assert.AreEqual(beforeOps, backend.CreatedOperations.Count);
            Assert.IsTrue(ui.TryHandleBack());

            DialogChoice backChoice = await backTask;
            Assert.AreEqual(DialogChoice.Dismissed, backChoice);
            Assert.AreEqual(0, ui.ActiveViewCount);
            Assert.AreEqual(1, ui.CachedViewCount);

            // 3. Reopen and cancel caller CancellationToken while open.
            using var cts = new CancellationTokenSource();
            Task<DialogChoice> cancelTask = ui.ConfirmAsync(
                "ui/confirm",
                "Cancel Test",
                "Wait",
                lifetime: UIViewLifetime.Pooled,
                cancellationToken: cts.Token);
            await Task.Yield();
            Assert.AreEqual(1, ui.ActiveViewCount);

            cts.Cancel();
            bool caughtCanceled = false;
            try
            {
                await cancelTask;
            }
            catch (OperationCanceledException)
            {
                caughtCanceled = true;
            }

            Assert.IsTrue(caughtCanceled);
            Assert.AreEqual(0, ui.ActiveViewCount);

            ui.Dispose();
            Assert.AreEqual(0, backend.GetActiveRefCount("ui/confirm"));
        }

        [Test]
        public void UIToastQueue_RespectsMaxVisibleQueuesOverflowRecyclesPoolAndReleasesOnDispose()
        {
            var backend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var host = new UITests.FakeUIHostAdapter();
            using var ui = new UIManager(loader, null, host, new FrameworkLogger(FrameworkLogLevel.None));

            ui.Toasts.DefaultToastKey = "ui/toast";
            ui.Toasts.MaxVisibleToasts = 2;

            var views = new List<FakeToastView>();
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject($"Toast_{i}");
                FakeToastView tv = go.AddComponent<FakeToastView>();
                host.Views[go] = tv;
                views.Add(tv);
            }

            // Enqueue 3 toasts: first 2 become active cleanly, 3rd queues without locking UI input!
            ui.Toasts.Enqueue("First", durationSeconds: 2f);
            backend.LastOperation<GameObject>().CompleteSuccess(views[0].gameObject);

            ui.Toasts.Enqueue("Second", durationSeconds: 2f);
            backend.LastOperation<GameObject>().CompleteSuccess(views[1].gameObject);

            ui.Toasts.Enqueue("Third", durationSeconds: 1f);

            Assert.IsFalse(ui.IsInputLocked);
            Assert.AreEqual(2, ui.Toasts.ActiveToastCount);
            Assert.AreEqual(1, ui.Toasts.QueuedToastCount);
            Assert.AreEqual(2, backend.GetActiveRefCount("ui/toast"));

            // Tick past 2s: both expire into pool, and 1 pooled instance activates immediately for "Third"!
            int opsBeforeRecycle = backend.CreatedOperations.Count;
            ui.Tick(1.5f);
            Assert.AreEqual(2, ui.Toasts.ActiveToastCount);
            ui.Tick(0.6f);

            Assert.AreEqual(opsBeforeRecycle, backend.CreatedOperations.Count);
            Assert.AreEqual(1, ui.Toasts.ActiveToastCount);
            Assert.AreEqual(0, ui.Toasts.QueuedToastCount);
            Assert.AreEqual(1, ui.Toasts.PooledToastCount);
            Assert.AreEqual(1, views[0].HiddenCount);
            Assert.AreEqual(1, views[1].HiddenCount);

            // RecycleOldest overflow policy drops oldest active toast when at capacity.
            ui.Toasts.MaxVisibleToasts = 1;
            ui.Toasts.OverflowPolicy = ToastOverflowPolicy.RecycleOldest;
            ui.Toasts.DismissAll();
            Assert.AreEqual(0, ui.Toasts.ActiveToastCount);
            Assert.AreEqual(2, ui.Toasts.PooledToastCount);

            ui.Toasts.Enqueue("A", 5f);
            ui.Toasts.Enqueue("B", 5f);
            Assert.AreEqual(1, ui.Toasts.ActiveToastCount);

            ui.Dispose();
            Assert.AreEqual(0, backend.GetActiveRefCount("ui/toast"));
            Assert.AreEqual(0, loader.ActiveTotalLeaseCount);
        }
    }
}
