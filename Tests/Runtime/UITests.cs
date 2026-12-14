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
    public sealed class UITests
    {
        public sealed class FakeUIView : IUIView
        {
            public string ViewId { get; }
            public UILayer Layer { get; }
            public bool CloseOnBackButton { get; set; } = true;
            public GameObject RootObject { get; }
            public bool IsInteractable { get; private set; }
            public int FocusCount { get; private set; }
            public int BlurCount { get; private set; }
            public int ShowCount { get; private set; }
            public int HideCount { get; private set; }
            public TaskCompletionSource<bool> PendingShow;

            public FakeUIView(string viewId, UILayer layer, GameObject rootObject)
            {
                ViewId = viewId;
                Layer = layer;
                RootObject = rootObject;
            }

            public void OnViewCreated() { }

            public Task OnShowAsync(object payload, CancellationToken cancellationToken)
            {
                ShowCount++;
                return PendingShow != null ? PendingShow.Task : Task.CompletedTask;
            }

            public void OnFocus() => FocusCount++;
            public void OnBlur() => BlurCount++;

            public Task OnHideAsync(CancellationToken cancellationToken)
            {
                HideCount++;
                return Task.CompletedTask;
            }

            public void SetInteractable(bool interactable) => IsInteractable = interactable;
        }

        public sealed class FakeUIHostAdapter : IUIViewHostAdapter
        {
            public readonly Dictionary<GameObject, IUIView> Views = new Dictionary<GameObject, IUIView>();

            public bool TryExtractView(GameObject rootObject, out IUIView view)
                => Views.TryGetValue(rootObject, out view);

            public void AttachToLayer(GameObject rootObject, UILayer layer) { }

            public void SetActive(GameObject rootObject, bool active) => rootObject?.SetActive(active);

            public Transform GetLayerParent(UILayer layer) => null;
        }

        [Test]
        public async Task UIManager_StackFocusBlurBackAndPooledReuse()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var host = new FakeUIHostAdapter();
            var ui = new UIManager(loader, null, host, new FrameworkLogger(FrameworkLogLevel.None));

            // Open Screen A
            var goA = new GameObject("ScreenA");
            var viewA = new FakeUIView("ScreenA", UILayer.Screen, goA);
            host.Views[goA] = viewA;

            Task<UIViewHandle> showA = ui.ShowAsync("ui/screen_a", UILayer.Screen);
            backend.LastOperation<GameObject>().CompleteSuccess(goA);
            UIViewHandle handleA = await showA;

            Assert.AreEqual(1, viewA.FocusCount);
            Assert.IsTrue(viewA.IsInteractable);

            // Open Screen B (pooled) -> blurs Screen A
            var goB = new GameObject("ScreenB");
            var viewB = new FakeUIView("ScreenB", UILayer.Screen, goB);
            host.Views[goB] = viewB;

            Task<UIViewHandle> showB = ui.ShowAsync("ui/screen_b", UILayer.Screen, lifetime: UIViewLifetime.Pooled);
            backend.LastOperation<GameObject>().CompleteSuccess(goB);
            UIViewHandle handleB = await showB;

            Assert.AreEqual(1, viewA.BlurCount);
            Assert.IsFalse(viewA.IsInteractable);
            Assert.AreEqual(1, viewB.FocusCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("ui/screen_b"));

            // Back closes top screen (B) -> caches it in pool and refocuses A.
            Assert.IsTrue(ui.TryHandleBack());
            await Task.Yield();
            Assert.IsTrue(handleB.IsClosed);
            Assert.AreEqual(1, ui.CachedViewCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("ui/screen_b"));
            Assert.AreEqual(2, viewA.FocusCount);
            Assert.IsTrue(viewA.IsInteractable);

            // Reopen Screen B (pooled) -> does NOT trigger another Addressables instantiate.
            int beforeOps = backend.CreatedOperations.Count;
            UIViewHandle reopenedB = await ui.ShowAsync("ui/screen_b", UILayer.Screen, lifetime: UIViewLifetime.Pooled);
            Assert.AreEqual(beforeOps, backend.CreatedOperations.Count);
            Assert.AreEqual(2, viewB.ShowCount);
            Assert.AreEqual(0, ui.CachedViewCount);

            // Dispose releases BOTH active and pooled leases so Addressables refcounts drop to 0.
            ui.Dispose();
            Assert.IsTrue(handleA.IsClosed);
            Assert.IsTrue(reopenedB.IsClosed);
            Assert.AreEqual(0, backend.GetActiveRefCount("ui/screen_a"));
            Assert.AreEqual(0, backend.GetActiveRefCount("ui/screen_b"));
            loader.Dispose();
        }

        [Test]
        public async Task UIManager_InputLockAndMissingComponentCleanup()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var host = new FakeUIHostAdapter();
            var ui = new UIManager(loader, null, host, new FrameworkLogger(FrameworkLogLevel.None));

            // Prefab without IUIView must release InstanceLease immediately.
            var badGo = new GameObject("BadPrefab");
            Task<UIViewHandle> badTask = ui.ShowAsync("ui/bad", UILayer.Popup);
            backend.LastOperation<GameObject>().CompleteSuccess(badGo);
            Assert.ThrowsAsync<InvalidOperationException>(async () => await badTask);
            Assert.AreEqual(0, backend.GetActiveRefCount("ui/bad"));

            // Input lock stays true while OnShowAsync is pending.
            var go = new GameObject("AnimatedPopup");
            var view = new FakeUIView("AnimatedPopup", UILayer.Popup, go) { PendingShow = new TaskCompletionSource<bool>() };
            host.Views[go] = view;

            Task<UIViewHandle> showTask = ui.ShowAsync("ui/anim", UILayer.Popup);
            backend.LastOperation<GameObject>().CompleteSuccess(go);
            Assert.IsTrue(ui.IsInputLocked);
            Assert.IsFalse(view.IsInteractable);

            view.PendingShow.SetResult(true);
            UIViewHandle handle = await showTask;
            Assert.IsFalse(ui.IsInputLocked);
            Assert.IsTrue(view.IsInteractable);

            await handle.CloseAsync();
            Assert.AreEqual(0, backend.GetActiveRefCount("ui/anim"));

            ui.Dispose();
            loader.Dispose();
        }
    }
}
