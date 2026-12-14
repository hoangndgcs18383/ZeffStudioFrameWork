using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ZeffStudio.Framework.UI
{
    public enum UILayer
    {
        Hud = 0,
        Screen = 1,
        Popup = 2,
        Overlay = 3,
        Loading = 4
    }

    public enum UIViewLifetime
    {
        DestroyOnClose = 0,
        Pooled = 1
    }

    /// <summary>
    /// Lifecycle contract for views managed by <see cref="UIManager"/>.
    /// Inherit from <see cref="UIViewBase"/> for standard MonoBehaviour views.
    /// </summary>
    public interface IUIView
    {
        string ViewId { get; }
        UILayer Layer { get; }
        bool CloseOnBackButton { get; }
        GameObject RootObject { get; }
        void OnViewCreated();
        Task OnShowAsync(object payload, CancellationToken cancellationToken);
        void OnFocus();
        void OnBlur();
        Task OnHideAsync(CancellationToken cancellationToken);
        void SetInteractable(bool interactable);
    }

    /// <summary>
    /// Thin adapter isolating GameObject parenting, activation, and component lookup
    /// so <see cref="UIManager"/> can be unit tested deterministically outside Unity.
    /// </summary>
    public interface IUIViewHostAdapter
    {
        bool TryExtractView(GameObject rootObject, out IUIView view);
        void AttachToLayer(GameObject rootObject, UILayer layer);
        void SetActive(GameObject rootObject, bool active);
        Transform GetLayerParent(UILayer layer);
    }

    public sealed class UnityUIViewHostAdapter : IUIViewHostAdapter
    {
        private readonly Transform _uiRoot;
        private readonly Transform[] _layerRoots = new Transform[5];

        public UnityUIViewHostAdapter(Transform uiRoot = null)
        {
            _uiRoot = uiRoot;
        }

        public bool TryExtractView(GameObject rootObject, out IUIView view)
        {
            if (rootObject != null && rootObject.TryGetComponent(out IUIView found))
            {
                view = found;
                return true;
            }

            view = null;
            return false;
        }

        public void AttachToLayer(GameObject rootObject, UILayer layer)
        {
            if (rootObject == null)
            {
                return;
            }

            Transform parent = GetLayerParent(layer);
            if (parent != null)
            {
                rootObject.transform.SetParent(parent, worldPositionStays: false);
            }
        }

        public void SetActive(GameObject rootObject, bool active)
        {
            if (rootObject != null)
            {
                rootObject.SetActive(active);
            }
        }

        public Transform GetLayerParent(UILayer layer)
        {
            int index = (int)layer;
            if (index < 0 || index >= _layerRoots.Length || _uiRoot == null)
            {
                return null;
            }

            if (_layerRoots[index] == null)
            {
                var layerGo = new GameObject($"[Layer.{layer}]");
                layerGo.transform.SetParent(_uiRoot, false);
                _layerRoots[index] = layerGo.transform;
            }

            return _layerRoots[index];
        }
    }

    /// <summary>
    /// Ownership handle returned when opening a view through <see cref="UIManager"/>.
    /// Allows callers to close specifically the view instance they opened without touching others.
    /// </summary>
    public sealed class UIViewHandle : IDisposable
    {
        private Func<UIViewHandle, CancellationToken, Task<bool>> _closeFunc;
        private bool _isClosed;
        private bool _closeCompletedNotified;

        internal event Action CloseCompleted;

        public int HandleId { get; }
        public string ViewKey { get; }
        public UILayer Layer { get; }
        public IUIView View { get; private set; }
        public bool IsClosed => _isClosed;
        public bool IsValid => !_isClosed && View != null;

        internal UIViewHandle(
            int handleId,
            string viewKey,
            UILayer layer,
            IUIView view,
            Func<UIViewHandle, CancellationToken, Task<bool>> closeFunc)
        {
            HandleId = handleId;
            ViewKey = viewKey;
            Layer = layer;
            View = view;
            _closeFunc = closeFunc;
        }

        public Task<bool> CloseAsync(CancellationToken cancellationToken = default)
        {
            if (_isClosed || _closeFunc == null)
            {
                return Task.FromResult(false);
            }

            return _closeFunc(this, cancellationToken);
        }

        public void Dispose()
        {
            if (_isClosed)
            {
                return;
            }

            _ = CloseAsync(CancellationToken.None);
        }

        internal void MarkClosed()
        {
            _isClosed = true;
            _closeFunc = null;
            View = null;
        }

        internal void NotifyCloseCompleted()
        {
            _isClosed = true;
            if (_closeCompletedNotified)
            {
                return;
            }

            _closeCompletedNotified = true;
            Action callback = CloseCompleted;
            CloseCompleted = null;
            callback?.Invoke();
        }
    }
}
