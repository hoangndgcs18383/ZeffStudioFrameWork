using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.UI
{
    /// <summary>
    /// Layered UI manager coordinating HUD, Screen, Popup, Overlay, and Loading stacks.
    /// <para>
    /// Ownership rule: every instantiated view keeps its Addressables <see cref="InstanceLease"/>
    /// inside <see cref="UIManager"/> (either active or cached for <see cref="UIViewLifetime.Pooled"/>).
    /// Closing a <see cref="UIViewLifetime.DestroyOnClose"/> view or calling <see cref="Dispose"/>
    /// releases all owned <see cref="InstanceLease"/>s before <see cref="AddressablesAssetLoader"/> shuts down.
    /// </para>
    /// </summary>
    public sealed class UIManager : IDisposable
    {
        private const string LogModule = "UI";
        private static readonly int LayerCount = Enum.GetValues(typeof(UILayer)).Length;

        private readonly AddressablesAssetLoader _addressables;
        private readonly IUIViewHostAdapter _hostAdapter;
        private readonly FrameworkLogger _logger;
        private readonly List<ActiveViewRecord>[] _layers;
        private readonly Dictionary<string, Stack<CachedViewRecord>> _pooledViews = new Dictionary<string, Stack<CachedViewRecord>>();

        private int _nextHandleId;
        private int _transitionLockCount;
        private bool _isDisposed;

        public event Action<bool> InputLockChanged;

        public UIToastQueue Toasts { get; }
        public bool IsInputLocked => _transitionLockCount > 0;
        public bool IsDisposed => _isDisposed;

        public int ActiveViewCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _layers.Length; i++)
                {
                    total += _layers[i].Count;
                }

                return total;
            }
        }

        public int CachedViewCount
        {
            get
            {
                int total = 0;
                foreach (Stack<CachedViewRecord> stack in _pooledViews.Values)
                {
                    total += stack.Count;
                }

                return total;
            }
        }

        public UIManager(
            AddressablesAssetLoader addressables,
            Transform uiRoot = null,
            IUIViewHostAdapter hostAdapter = null,
            FrameworkLogger logger = null)
        {
            _addressables = addressables ?? throw new ArgumentNullException(nameof(addressables));
            _hostAdapter = hostAdapter ?? new UnityUIViewHostAdapter(uiRoot);
            _logger = logger ?? new FrameworkLogger();

            _layers = new List<ActiveViewRecord>[LayerCount];
            for (int i = 0; i < LayerCount; i++)
            {
                _layers[i] = new List<ActiveViewRecord>();
            }

            Toasts = new UIToastQueue(_addressables, _hostAdapter, _logger);
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            Toasts.Tick(unscaledDeltaTime);
        }

        public int GetLayerViewCount(UILayer layer)
        {
            return _layers[(int)layer].Count;
        }

        public Task<UIViewHandle> ShowAsync(
            object key,
            UILayer layer = UILayer.Screen,
            object payload = null,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            return ShowAsync<IUIView>(key, layer, payload, lifetime, cancellationToken);
        }

        public async Task<UIViewHandle> ShowAsync<TView>(
            object key,
            UILayer layer = UILayer.Screen,
            object payload = null,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default) where TView : class, IUIView
        {
            (string cacheKey, TView view, InstanceLease lease) =
                await AcquireViewInstanceAsync<TView>(key, layer, lifetime, cancellationToken);

            return await ActivateOpenedViewInternalAsync(
                cacheKey,
                layer,
                payload,
                lifetime,
                view,
                lease,
                cancellationToken,
                beforeShow: null);
        }

        public Task<TResult> ShowDialogAsync<TResult>(
            object key,
            object payload = null,
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            return ShowDialogAsync<IUIDialogView<TResult>, TResult>(key, payload, layer, lifetime, cancellationToken);
        }

        public async Task<TResult> ShowDialogAsync<TDialogView, TResult>(
            object key,
            object payload = null,
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
            where TDialogView : class, IUIDialogView<TResult>
        {
            (string cacheKey, TDialogView dialogView, InstanceLease lease) =
                await AcquireViewInstanceAsync<TDialogView>(key, layer, lifetime, cancellationToken);

            var resultTcs = new TaskCompletionSource<TResult>();
            int settled = 0;
            UIViewHandle activeHandle = null;
            TResult chosenResult = default;
            bool hasChosenResult = false;
            bool canceledByCaller = false;

            void FinishOnCloseCompleted()
            {
                if (Interlocked.Exchange(ref settled, 1) != 0)
                {
                    return;
                }

                dialogView.BindDialogCompletion(null);
                if (canceledByCaller)
                {
                    resultTcs.TrySetCanceled(cancellationToken);
                }
                else
                {
                    resultTcs.TrySetResult(hasChosenResult ? chosenResult : dialogView.DefaultDismissResult);
                }
            }

            void OnDialogCompleted(TResult result)
            {
                if (Volatile.Read(ref settled) != 0 || hasChosenResult)
                {
                    return;
                }

                chosenResult = result;
                hasChosenResult = true;
                dialogView.BindDialogCompletion(null);

                if (activeHandle != null && !activeHandle.IsClosed)
                {
                    _ = CloseAsync(activeHandle, CancellationToken.None);
                }
                else if (_isDisposed && Interlocked.Exchange(ref settled, 1) == 0)
                {
                    resultTcs.TrySetResult(chosenResult);
                }
            }

            try
            {
                activeHandle = await ActivateOpenedViewInternalAsync(
                    cacheKey,
                    layer,
                    payload,
                    lifetime,
                    dialogView,
                    lease,
                    cancellationToken,
                    handle =>
                    {
                        activeHandle = handle;
                        handle.CloseCompleted += FinishOnCloseCompleted;
                        dialogView.BindDialogCompletion(OnDialogCompleted);
                    });
            }
            catch
            {
                dialogView.BindDialogCompletion(null);
                throw;
            }

            CancellationTokenRegistration ctr = default;
            if (cancellationToken.CanBeCanceled)
            {
                ctr = cancellationToken.Register(() =>
                {
                    if (Volatile.Read(ref settled) != 0)
                    {
                        return;
                    }

                    canceledByCaller = true;
                    if (!activeHandle.IsClosed && !_isDisposed)
                    {
                        _ = CloseAsync(activeHandle, CancellationToken.None);
                    }
                    else if (_isDisposed)
                    {
                        FinishOnCloseCompleted();
                    }
                });
            }

            try
            {
                return await resultTcs.Task;
            }
            finally
            {
                ctr.Dispose();
            }
        }

        public Task<DialogChoice> ConfirmAsync(
            object key,
            ConfirmDialogPayload payload,
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            return ShowDialogAsync<DialogChoice>(key, payload, layer, lifetime, cancellationToken);
        }

        public Task<DialogChoice> ConfirmAsync(
            object key,
            string title,
            string message,
            string confirmText = "Đồng ý",
            string cancelText = "Hủy",
            UILayer layer = UILayer.Popup,
            UIViewLifetime lifetime = UIViewLifetime.DestroyOnClose,
            CancellationToken cancellationToken = default)
        {
            return ConfirmAsync(
                key,
                new ConfirmDialogPayload(title, message, confirmText, cancelText),
                layer,
                lifetime,
                cancellationToken);
        }

        private async Task<(string CacheKey, TView View, InstanceLease Lease)> AcquireViewInstanceAsync<TView>(
            object key,
            UILayer layer,
            UIViewLifetime lifetime,
            CancellationToken cancellationToken) where TView : class, IUIView
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(UIManager));
            }

            cancellationToken.ThrowIfCancellationRequested();

            string cacheKey = NormalizeCacheKey(key);
            IUIView view = null;
            InstanceLease lease = null;
            bool fromPool = false;

            if (lifetime == UIViewLifetime.Pooled && TryPopCached(cacheKey, out CachedViewRecord cached))
            {
                view = cached.View;
                lease = cached.Lease;
                fromPool = true;
            }

            if (view == null)
            {
                Transform layerParent = _hostAdapter.GetLayerParent(layer);
                lease = await _addressables.InstantiateAsync(key, layerParent, instantiateInWorldSpace: false, cancellationToken);

                if (_isDisposed || cancellationToken.IsCancellationRequested)
                {
                    lease.Release();
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new ObjectDisposedException(nameof(UIManager));
                }

                if (!_hostAdapter.TryExtractView(lease.Instance, out view) || view == null)
                {
                    lease.Release();
                    var missingEx = new InvalidOperationException($"Prefab '{cacheKey}' does not contain a component implementing IUIView.");
                    _logger.Error(LogModule, missingEx.Message);
                    throw missingEx;
                }

                if (!(view is TView))
                {
                    lease.Release();
                    var castEx = new InvalidOperationException($"Prefab '{cacheKey}' view '{view.GetType().Name}' does not implement {typeof(TView).Name}.");
                    _logger.Error(LogModule, castEx.Message);
                    throw castEx;
                }

                view.OnViewCreated();
            }

            if (view is not TView typedView)
            {
                if (fromPool)
                {
                    PushCached(cacheKey, view, lease);
                }
                else
                {
                    lease.Release();
                }

                throw new InvalidOperationException($"Cached view '{cacheKey}' does not implement {typeof(TView).Name}.");
            }

            return (cacheKey, typedView, lease);
        }

        /// <summary>
        /// Acquires or instantiates a view using Addressables callbacks without allocating an intermediate
        /// <see cref="Task"/> during asset loading. Used by <c>ZeffStudio.Framework.UniTask</c>.
        /// </summary>
        public void BeginAcquireViewInstance(
            object key,
            UILayer layer,
            UIViewLifetime lifetime,
            CancellationToken cancellationToken,
            Action<string, IUIView, InstanceLease, bool> onAcquired,
            Action<Exception> onFailed,
            Action onCanceled)
        {
            if (_isDisposed)
            {
                onFailed?.Invoke(new ObjectDisposedException(nameof(UIManager)));
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                onCanceled?.Invoke();
                return;
            }

            string cacheKey = NormalizeCacheKey(key);
            if (lifetime == UIViewLifetime.Pooled && TryPopCached(cacheKey, out CachedViewRecord cached))
            {
                onAcquired?.Invoke(cacheKey, cached.View, cached.Lease, true);
                return;
            }

            Transform layerParent = _hostAdapter.GetLayerParent(layer);
            PendingAddressablesOperation<InstanceLease> pending =
                _addressables.BeginInstantiate(key, layerParent, instantiateInWorldSpace: false, cancellationToken);

            pending.Subscribe(
                lease =>
                {
                    if (_isDisposed || cancellationToken.IsCancellationRequested)
                    {
                        lease.Release();
                        onCanceled?.Invoke();
                        return;
                    }

                    if (!_hostAdapter.TryExtractView(lease.Instance, out IUIView view) || view == null)
                    {
                        lease.Release();
                        var missingEx = new InvalidOperationException($"Prefab '{cacheKey}' does not contain a component implementing IUIView.");
                        _logger.Error(LogModule, missingEx.Message);
                        onFailed?.Invoke(missingEx);
                        return;
                    }

                    view.OnViewCreated();
                    onAcquired?.Invoke(cacheKey, view, lease, false);
                },
                onFailed,
                onCanceled);
        }

        /// <summary>
        /// Shared activation step used after a view instance has been acquired from pool or Addressables.
        /// </summary>
        public Task<UIViewHandle> ActivateOpenedViewAsync(
            string cacheKey,
            UILayer layer,
            object payload,
            UIViewLifetime lifetime,
            IUIView view,
            InstanceLease lease,
            CancellationToken cancellationToken)
        {
            return ActivateOpenedViewInternalAsync(
                cacheKey,
                layer,
                payload,
                lifetime,
                view,
                lease,
                cancellationToken,
                beforeShow: null);
        }

        private async Task<UIViewHandle> ActivateOpenedViewInternalAsync(
            string cacheKey,
            UILayer layer,
            object payload,
            UIViewLifetime lifetime,
            IUIView view,
            InstanceLease lease,
            CancellationToken cancellationToken,
            Action<UIViewHandle> beforeShow)
        {
            List<ActiveViewRecord> stack = _layers[(int)layer];
            bool isStackLayer = IsStackLayer(layer);
            ActiveViewRecord previousTop = isStackLayer && stack.Count > 0 ? stack[stack.Count - 1] : null;

            PushInputLock();
            try
            {
                previousTop?.View.OnBlur();
                previousTop?.View.SetInteractable(false);

                _hostAdapter.AttachToLayer(view.RootObject, layer);
                _hostAdapter.SetActive(view.RootObject, true);
                view.SetInteractable(false);

                var handle = new UIViewHandle(++_nextHandleId, cacheKey, layer, view, CloseAsync);
                var record = new ActiveViewRecord(handle, cacheKey, layer, lifetime, view, lease);
                stack.Add(record);

                beforeShow?.Invoke(handle);

                await view.OnShowAsync(payload, cancellationToken);

                if (_isDisposed)
                {
                    return handle;
                }

                // If caller closed the view while OnShowAsync was running, skip focusing it.
                if (!handle.IsClosed)
                {
                    view.SetInteractable(true);
                    view.OnFocus();
                }

                return handle;
            }
            catch
            {
                // Restore stack consistency if OnShowAsync throws or cancels.
                RemoveRecord(stack, view);
                if (lifetime == UIViewLifetime.Pooled)
                {
                    _hostAdapter.SetActive(view.RootObject, false);
                    PushCached(cacheKey, view, lease);
                }
                else
                {
                    lease.Release();
                }

                if (previousTop != null && !previousTop.Handle.IsClosed)
                {
                    previousTop.View.SetInteractable(true);
                    previousTop.View.OnFocus();
                }

                throw;
            }
            finally
            {
                PopInputLock();
            }
        }

        public async Task<bool> CloseAsync(UIViewHandle handle, CancellationToken cancellationToken = default)
        {
            if (_isDisposed || handle == null || handle.IsClosed)
            {
                return false;
            }

            List<ActiveViewRecord> stack = _layers[(int)handle.Layer];
            int index = -1;
            for (int i = 0; i < stack.Count; i++)
            {
                if (stack[i].Handle == handle)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                handle.MarkClosed();
                handle.NotifyCloseCompleted();
                return false;
            }

            ActiveViewRecord record = stack[index];
            bool wasTop = index == stack.Count - 1;
            stack.RemoveAt(index);
            handle.MarkClosed();

            PushInputLock();
            try
            {
                record.View.SetInteractable(false);
                if (wasTop)
                {
                    record.View.OnBlur();
                }

                try
                {
                    await record.View.OnHideAsync(cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.Warning(LogModule, $"OnHideAsync threw for '{record.CacheKey}': {ex.Message}");
                }

                if (record.Lifetime == UIViewLifetime.Pooled && !_isDisposed)
                {
                    _hostAdapter.SetActive(record.View.RootObject, false);
                    PushCached(record.CacheKey, record.View, record.Lease);
                }
                else
                {
                    record.Lease.Release();
                }

                if (wasTop && IsStackLayer(record.Layer) && stack.Count > 0 && !_isDisposed)
                {
                    ActiveViewRecord nextTop = stack[stack.Count - 1];
                    nextTop.View.SetInteractable(true);
                    nextTop.View.OnFocus();
                }

                return true;
            }
            finally
            {
                PopInputLock();
                handle.NotifyCloseCompleted();
            }
        }

        public Task<bool> CloseTopAsync(UILayer layer = UILayer.Popup, CancellationToken cancellationToken = default)
        {
            List<ActiveViewRecord> stack = _layers[(int)layer];
            if (stack.Count == 0)
            {
                return Task.FromResult(false);
            }

            ActiveViewRecord top = stack[stack.Count - 1];
            return CloseAsync(top.Handle, cancellationToken);
        }

        /// <summary>
        /// Handles Back / Escape input top-down across Overlay -> Popup -> Screen.
        /// Returns true if input was consumed (either closing a view or blocked during a transition).
        /// </summary>
        public bool TryHandleBack(CancellationToken cancellationToken = default)
        {
            if (_isDisposed)
            {
                return false;
            }

            if (IsInputLocked)
            {
                return true;
            }

            UILayer[] backOrder = { UILayer.Overlay, UILayer.Popup, UILayer.Screen };
            for (int i = 0; i < backOrder.Length; i++)
            {
                List<ActiveViewRecord> stack = _layers[(int)backOrder[i]];
                if (stack.Count == 0)
                {
                    continue;
                }

                ActiveViewRecord top = stack[stack.Count - 1];
                if (top.View.CloseOnBackButton)
                {
                    _ = CloseAsync(top.Handle, cancellationToken);
                    return true;
                }

                // Top view blocks back propagation underneath it.
                return false;
            }

            return false;
        }

        public async Task CloseAllInLayerAsync(
            UILayer layer,
            bool destroyPooled = false,
            CancellationToken cancellationToken = default)
        {
            List<ActiveViewRecord> stack = _layers[(int)layer];
            while (stack.Count > 0)
            {
                ActiveViewRecord top = stack[stack.Count - 1];
                await CloseAsync(top.Handle, cancellationToken);
            }

            if (destroyPooled)
            {
                ClearCachedViews();
            }
        }

        public void ClearCachedViews()
        {
            foreach (Stack<CachedViewRecord> stack in _pooledViews.Values)
            {
                while (stack.Count > 0)
                {
                    CachedViewRecord record = stack.Pop();
                    record.Lease.Release();
                }
            }

            _pooledViews.Clear();
            Toasts.ClearPool();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _transitionLockCount = 0;

            for (int i = _layers.Length - 1; i >= 0; i--)
            {
                List<ActiveViewRecord> stack = _layers[i];
                for (int j = stack.Count - 1; j >= 0; j--)
                {
                    ActiveViewRecord record = stack[j];
                    record.Handle.MarkClosed();
                    record.Lease.Release();
                    record.Handle.NotifyCloseCompleted();
                }

                stack.Clear();
            }

            ClearCachedViews();
            Toasts.Dispose();
        }

        private void PushInputLock()
        {
            _transitionLockCount++;
            if (_transitionLockCount == 1)
            {
                InputLockChanged?.Invoke(true);
            }
        }

        private void PopInputLock()
        {
            if (_transitionLockCount <= 0)
            {
                return;
            }

            _transitionLockCount--;
            if (_transitionLockCount == 0)
            {
                InputLockChanged?.Invoke(false);
            }
        }

        private bool TryPopCached(string cacheKey, out CachedViewRecord record)
        {
            if (_pooledViews.TryGetValue(cacheKey, out Stack<CachedViewRecord> stack) && stack.Count > 0)
            {
                while (stack.Count > 0)
                {
                    CachedViewRecord candidate = stack.Pop();
                    if (candidate.Lease.IsValid && candidate.View != null)
                    {
                        record = candidate;
                        return true;
                    }
                }
            }

            record = null;
            return false;
        }

        private void PushCached(string cacheKey, IUIView view, InstanceLease lease)
        {
            if (!_pooledViews.TryGetValue(cacheKey, out Stack<CachedViewRecord> stack))
            {
                stack = new Stack<CachedViewRecord>();
                _pooledViews.Add(cacheKey, stack);
            }

            stack.Push(new CachedViewRecord(view, lease));
        }

        private static bool IsStackLayer(UILayer layer)
        {
            return layer == UILayer.Screen || layer == UILayer.Popup;
        }

        private string NormalizeCacheKey(object key)
        {
            return _addressables.DescribeKey(key);
        }

        private static void RemoveRecord(List<ActiveViewRecord> stack, IUIView view)
        {
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(stack[i].View, view))
                {
                    UIViewHandle handle = stack[i].Handle;
                    stack.RemoveAt(i);
                    handle.MarkClosed();
                    handle.NotifyCloseCompleted();
                }
            }
        }

        private sealed class ActiveViewRecord
        {
            public readonly UIViewHandle Handle;
            public readonly string CacheKey;
            public readonly UILayer Layer;
            public readonly UIViewLifetime Lifetime;
            public readonly IUIView View;
            public readonly InstanceLease Lease;

            public ActiveViewRecord(
                UIViewHandle handle,
                string cacheKey,
                UILayer layer,
                UIViewLifetime lifetime,
                IUIView view,
                InstanceLease lease)
            {
                Handle = handle;
                CacheKey = cacheKey;
                Layer = layer;
                Lifetime = lifetime;
                View = view;
                Lease = lease;
            }
        }

        private sealed class CachedViewRecord
        {
            public readonly IUIView View;
            public readonly InstanceLease Lease;

            public CachedViewRecord(IUIView view, InstanceLease lease)
            {
                View = view;
                Lease = lease;
            }
        }
    }
}
