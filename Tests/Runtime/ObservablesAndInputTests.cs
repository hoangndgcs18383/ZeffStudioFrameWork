using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.InputRouting;
using ZeffStudio.Framework.Observables;
using ZeffStudio.Framework.UI;

namespace ZeffStudio.Framework.Tests
{
    public sealed class ObservablesAndInputTests
    {
        private sealed class RecordingInputSink : IInputChannelSink
        {
            public readonly List<InputChannelMask> Applied = new List<InputChannelMask>();
            public void ApplyEnabledChannels(InputChannelMask enabledChannels) => Applied.Add(enabledChannels);
        }

        [Test]
        public void BindablePropertyAndList_DeduplicateHandleReentrancyAndIsolateExceptions()
        {
            var logSink = new RecordingLogSink();
            var logger = new FrameworkLogger(FrameworkLogLevel.Error, logSink);
            var hp = new BindableProperty<int>(100, logger: logger);
            var bag = new LeaseBag();

            var seen = new List<int>();
            var transitions = new List<(int Prev, int Next)>();

            // Immediate bind delivers snapshot right away.
            bag.Add(hp.Bind(v => seen.Add(v), invokeImmediately: true));
            bag.Add(hp.BindTransition((prev, next) => transitions.Add((prev, next))));
            CollectionAssert.AreEqual(new[] { 100 }, seen);
            Assert.AreEqual(2, hp.ListenerCount);

            // Deduplication rejects identical value writes without notifying.
            Assert.IsFalse(hp.SetValue(100));
            CollectionAssert.AreEqual(new[] { 100 }, seen);
            Assert.AreEqual(0, transitions.Count);

            // Faulting listener logs error without blocking other listeners; re-entrant unsubscribe is safe.
            IDisposable selfSub = null;
            selfSub = hp.Bind(v =>
            {
                if (v == 80)
                {
                    selfSub.Dispose();
                    throw new InvalidOperationException("UI widget destroyed");
                }
            }, invokeImmediately: false);

            var tailSeen = new List<int>();
            bag.Add(hp.Bind(v => tailSeen.Add(v), invokeImmediately: false));

            Assert.IsTrue(hp.SetValue(80));
            CollectionAssert.AreEqual(new[] { 100, 80 }, seen);
            CollectionAssert.AreEqual(new[] { (100, 80) }, transitions);
            CollectionAssert.AreEqual(new[] { 80 }, tailSeen);
            Assert.AreEqual(1, logSink.Entries.Count);

            // Self-unsubscribed listener must not fire again; SetValueWithoutNotify changes Value quietly.
            hp.SetValueWithoutNotify(90);
            Assert.AreEqual(90, hp.Value);
            CollectionAssert.AreEqual(new[] { 80 }, tailSeen);

            // BindableList emits Added / Replaced / Removed / Cleared events and cleans up via LeaseBag.
            var list = new BindableList<string>(logger: logger);
            var listEvents = new List<BindableListChangeKind>();
            bag.Add(list.Bind(change => listEvents.Add(change.Kind)));
            list.Add("Sword");
            list[0] = "Shield";
            Assert.IsTrue(list.Remove("Shield"));
            list.Add("Potion");
            list.Clear();

            CollectionAssert.AreEqual(
                new[]
                {
                    BindableListChangeKind.Added,
                    BindableListChangeKind.Replaced,
                    BindableListChangeKind.Removed,
                    BindableListChangeKind.Added,
                    BindableListChangeKind.Cleared
                },
                listEvents);

            bag.Dispose();
            Assert.AreEqual(0, hp.ListenerCount);
            Assert.AreEqual(0, list.ListenerCount);
            list.Dispose();
            hp.Dispose();
        }

        [Test]
        public async Task InputContextService_ComposesContextsAndBlocks_AndBridgesUITransitions()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            using var input = new InputContextService(InputChannelMask.All, logger);
            var sink = new RecordingInputSink();
            using IDisposable sinkSub = input.RegisterSink(sink, invokeImmediately: true);

            Assert.IsTrue(input.IsGameplayEnabled);
            Assert.IsTrue(input.IsUIEnabled);
            CollectionAssert.AreEqual(new[] { InputChannelMask.All }, sink.Applied);

            // Context priority & LIFO tie-breaking.
            InputContextLease dialogCtx = input.PushContext(InputChannelMask.UI | InputChannelMask.Tutorial, priority: 10, "Dialog");
            Assert.AreEqual(InputChannelMask.UI | InputChannelMask.Tutorial, input.CurrentChannels);
            Assert.IsFalse(input.IsGameplayEnabled);

            // Equal priority wins by LIFO; lower priority does NOT override active priority 10.
            InputContextLease cutsceneCtx = input.PushContext(InputChannelMask.Cutscene, priority: 10, "Cutscene");
            InputContextLease lowCtx = input.PushContext(InputChannelMask.All, priority: 5, "LowFallback");
            Assert.AreEqual(InputChannelMask.Cutscene, input.CurrentChannels);

            cutsceneCtx.Release();
            Assert.AreEqual(InputChannelMask.UI | InputChannelMask.Tutorial, input.CurrentChannels);

            // Block lease strips specific bits even inside active allowed context; double-release is idempotent.
            InputBlockLease blockUi = input.AcquireBlock(InputChannelMask.UI, "ModalTransition");
            Assert.AreEqual(InputChannelMask.Tutorial, input.CurrentChannels);
            Assert.IsFalse(input.IsUIEnabled);
            blockUi.Release();
            blockUi.Release();
            Assert.IsTrue(input.IsUIEnabled);

            dialogCtx.Release();
            Assert.AreEqual(InputChannelMask.All, input.CurrentChannels); // lowCtx active (All)
            lowCtx.Release();
            Assert.AreEqual(InputChannelMask.All, input.CurrentChannels);

            // Bridge UIManager transition lock -> InputBlockLease on InputChannelMask.UI.
            var backend = new FakeAddressablesBackend();
            using var loader = new AddressablesAssetLoader(backend, logger);
            var host = new UITests.FakeUIHostAdapter();
            using var ui = new UIManager(loader, null, host, logger);
            using IDisposable bridge = UIInputBridge.AttachTransitionBlocker(ui, input, InputChannelMask.UI);

            var go = new GameObject("ModalScreen");
            var view = new UITests.FakeUIView("ModalScreen", UILayer.Popup, go)
            {
                PendingShow = new TaskCompletionSource<bool>()
            };
            host.Views[go] = view;

            Task<UIViewHandle> showTask = ui.ShowAsync("ui/modal", UILayer.Popup);
            backend.LastOperation<GameObject>().CompleteSuccess(go);
            Assert.IsTrue(ui.IsInputLocked);
            Assert.IsFalse(input.IsUIEnabled);

            view.PendingShow.SetResult(true);
            UIViewHandle handle = await showTask;
            Assert.IsFalse(ui.IsInputLocked);
            Assert.IsTrue(input.IsUIEnabled);

            await handle.CloseAsync();
        }
    }
}
