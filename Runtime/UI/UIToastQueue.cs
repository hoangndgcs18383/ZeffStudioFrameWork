using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.UI
{
    public enum ToastOverflowPolicy
    {
        Queue = 0,
        RecycleOldest = 1
    }

    public readonly struct ToastRequest
    {
        public object Key { get; }
        public string Message { get; }
        public float DurationSeconds { get; }
        public object Payload { get; }

        public ToastRequest(
            object key,
            string message,
            float durationSeconds = 2f,
            object payload = null)
        {
            Key = key;
            Message = message ?? string.Empty;
            DurationSeconds = durationSeconds > 0f ? durationSeconds : 2f;
            Payload = payload;
        }
    }

    public interface IUIToastView : IUIView
    {
        void OnToastShown(ToastRequest request);
        void OnToastHidden();
    }

    public abstract class UIToastViewBase : UIViewBase, IUIToastView
    {
        public override UILayer Layer => UILayer.Overlay;
        public override bool CloseOnBackButton => false;

        public abstract void OnToastShown(ToastRequest request);

        public virtual void OnToastHidden()
        {
        }
    }

    /// <summary>
    /// Pooled toast notification queue managed under <see cref="UIManager.Toasts"/>.
    /// Operates independently of <see cref="UIManager.IsInputLocked"/> so floating notifications
    /// never block gameplay or modal transitions while retaining clean Addressables <see cref="InstanceLease"/> ownership.
    /// </summary>
    public sealed class UIToastQueue : IDisposable
    {
        private const string LogModule = "UI.Toast";

        private readonly AddressablesAssetLoader _addressables;
        private readonly IUIViewHostAdapter _hostAdapter;
        private readonly FrameworkLogger _logger;
        private readonly List<ActiveToastRecord> _activeToasts = new List<ActiveToastRecord>();
        private readonly Queue<ToastRequest> _pendingQueue = new Queue<ToastRequest>();
        private readonly Dictionary<string, Stack<PooledToastRecord>> _toastPool = new Dictionary<string, Stack<PooledToastRecord>>();

        private object _defaultToastKey;
        private int _maxVisibleToasts = 3;
        private int _maxPooledPerKey = 4;
        private int _inFlightCount;
        private int _generation;
        private bool _isDisposed;

        public object DefaultToastKey
        {
            get => _defaultToastKey;
            set => _defaultToastKey = value;
        }

        public int MaxVisibleToasts
        {
            get => _maxVisibleToasts;
            set => _maxVisibleToasts = Math.Max(1, value);
        }

        public int MaxPooledPerKey
        {
            get => _maxPooledPerKey;
            set => _maxPooledPerKey = Math.Max(0, value);
        }

        public ToastOverflowPolicy OverflowPolicy { get; set; } = ToastOverflowPolicy.Queue;
        public int ActiveToastCount => _activeToasts.Count;
        public int QueuedToastCount => _pendingQueue.Count;
        public int InFlightToastCount => _inFlightCount;
        public bool IsDisposed => _isDisposed;

        public int PooledToastCount
        {
            get
            {
                int total = 0;
                foreach (Stack<PooledToastRecord> stack in _toastPool.Values)
                {
                    total += stack.Count;
                }

                return total;
            }
        }

        internal UIToastQueue(
            AddressablesAssetLoader addressables,
            IUIViewHostAdapter hostAdapter,
            FrameworkLogger logger)
        {
            _addressables = addressables ?? throw new ArgumentNullException(nameof(addressables));
            _hostAdapter = hostAdapter ?? throw new ArgumentNullException(nameof(hostAdapter));
            _logger = logger ?? new FrameworkLogger();
        }

        public void Enqueue(string message, float durationSeconds = 2f, object payload = null)
        {
            if (_defaultToastKey == null)
            {
                _logger.Warning(LogModule, "Ignored Enqueue(message) because DefaultToastKey is not configured.");
                return;
            }

            Enqueue(new ToastRequest(_defaultToastKey, message, durationSeconds, payload));
        }

        public void Enqueue(object prefabKey, string message, float durationSeconds = 2f, object payload = null)
        {
            Enqueue(new ToastRequest(prefabKey, message, durationSeconds, payload));
        }

        public void Enqueue(ToastRequest request)
        {
            if (_isDisposed)
            {
                return;
            }

            if (request.Key == null)
            {
                _logger.Warning(LogModule, "Ignored ToastRequest with null Addressables prefab key.");
                return;
            }

            if (OverflowPolicy == ToastOverflowPolicy.RecycleOldest
                && _activeToasts.Count + _inFlightCount >= _maxVisibleToasts
                && _activeToasts.Count > 0)
            {
                ActiveToastRecord oldest = _activeToasts[0];
                _activeToasts.RemoveAt(0);
                RecycleOrReleaseToast(oldest);
            }

            _pendingQueue.Enqueue(request);
            PumpQueue();
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed)
            {
                return;
            }

            float dt = unscaledDeltaTime > 0f ? unscaledDeltaTime : 0f;
            for (int i = _activeToasts.Count - 1; i >= 0; i--)
            {
                ActiveToastRecord record = _activeToasts[i];
                record.RemainingSeconds -= dt;
                if (record.RemainingSeconds <= 0f)
                {
                    _activeToasts.RemoveAt(i);
                    RecycleOrReleaseToast(record);
                }
            }

            PumpQueue();
        }

        public void DismissAll(bool clearQueue = true)
        {
            _generation++;

            if (clearQueue)
            {
                _pendingQueue.Clear();
            }

            for (int i = _activeToasts.Count - 1; i >= 0; i--)
            {
                RecycleOrReleaseToast(_activeToasts[i]);
            }

            _activeToasts.Clear();

            if (!clearQueue && !_isDisposed)
            {
                PumpQueue();
            }
        }

        public void ClearPool()
        {
            foreach (Stack<PooledToastRecord> stack in _toastPool.Values)
            {
                while (stack.Count > 0)
                {
                    PooledToastRecord pooled = stack.Pop();
                    pooled.Lease.Release();
                }
            }

            _toastPool.Clear();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _generation++;
            _pendingQueue.Clear();

            for (int i = _activeToasts.Count - 1; i >= 0; i--)
            {
                ActiveToastRecord active = _activeToasts[i];
                SafeInvokeHidden(active.View);
                active.Lease.Release();
            }

            _activeToasts.Clear();
            ClearPool();
        }

        private void PumpQueue()
        {
            while (!_isDisposed
                && (_activeToasts.Count + _inFlightCount) < _maxVisibleToasts
                && _pendingQueue.Count > 0)
            {
                ToastRequest request = _pendingQueue.Dequeue();
                string cacheKey = _addressables.DescribeKey(request.Key);

                if (TryPopPooled(cacheKey, out PooledToastRecord pooled))
                {
                    ActivateToast(cacheKey, pooled.View, pooled.Lease, request);
                    continue;
                }

                _inFlightCount++;
                int requestGeneration = _generation;
                Transform parent = _hostAdapter.GetLayerParent(UILayer.Overlay);
                PendingAddressablesOperation<InstanceLease> pending =
                    _addressables.BeginInstantiate(request.Key, parent, instantiateInWorldSpace: false, CancellationToken.None);

                pending.Subscribe(
                    lease =>
                    {
                        _inFlightCount = Math.Max(0, _inFlightCount - 1);
                        if (_isDisposed)
                        {
                            lease.Release();
                            return;
                        }

                        if (!_hostAdapter.TryExtractView(lease.Instance, out IUIView rawView)
                            || !(rawView is IUIToastView toastView))
                        {
                            lease.Release();
                            _logger.Error(LogModule, $"Toast prefab '{cacheKey}' does not implement IUIToastView.");
                            PumpQueue();
                            return;
                        }

                        toastView.OnViewCreated();

                        if (requestGeneration != _generation)
                        {
                            _hostAdapter.SetActive(toastView.RootObject, false);
                            PushOrRelease(cacheKey, toastView, lease);
                            PumpQueue();
                            return;
                        }

                        ActivateToast(cacheKey, toastView, lease, request);
                        PumpQueue();
                    },
                    error =>
                    {
                        _inFlightCount = Math.Max(0, _inFlightCount - 1);
                        _logger.Error(LogModule, $"Failed to instantiate toast '{cacheKey}': {error.Message}");
                        PumpQueue();
                    },
                    () =>
                    {
                        _inFlightCount = Math.Max(0, _inFlightCount - 1);
                        PumpQueue();
                    });
            }
        }

        private void ActivateToast(
            string cacheKey,
            IUIToastView view,
            InstanceLease lease,
            ToastRequest request)
        {
            _hostAdapter.AttachToLayer(view.RootObject, UILayer.Overlay);
            _hostAdapter.SetActive(view.RootObject, true);
            try
            {
                view.OnToastShown(request);
            }
            catch (Exception ex)
            {
                _logger.Error(LogModule, $"OnToastShown threw for '{cacheKey}': {ex.Message}");
            }

            _activeToasts.Add(new ActiveToastRecord(cacheKey, view, lease, request.DurationSeconds));
        }

        private void RecycleOrReleaseToast(ActiveToastRecord record)
        {
            SafeInvokeHidden(record.View);
            if (_isDisposed)
            {
                record.Lease.Release();
                return;
            }

            _hostAdapter.SetActive(record.View.RootObject, false);
            PushOrRelease(record.CacheKey, record.View, record.Lease);
        }

        private void PushOrRelease(string cacheKey, IUIToastView view, InstanceLease lease)
        {
            if (_isDisposed || _maxPooledPerKey == 0)
            {
                lease.Release();
                return;
            }

            if (!_toastPool.TryGetValue(cacheKey, out Stack<PooledToastRecord> stack))
            {
                stack = new Stack<PooledToastRecord>();
                _toastPool.Add(cacheKey, stack);
            }

            if (stack.Count >= _maxPooledPerKey)
            {
                lease.Release();
                return;
            }

            stack.Push(new PooledToastRecord(view, lease));
        }

        private bool TryPopPooled(string cacheKey, out PooledToastRecord pooled)
        {
            if (_toastPool.TryGetValue(cacheKey, out Stack<PooledToastRecord> stack))
            {
                while (stack.Count > 0)
                {
                    PooledToastRecord candidate = stack.Pop();
                    if (candidate.Lease.IsValid && candidate.View != null)
                    {
                        pooled = candidate;
                        return true;
                    }
                }
            }

            pooled = null;
            return false;
        }

        private void SafeInvokeHidden(IUIToastView view)
        {
            try
            {
                view.OnToastHidden();
            }
            catch (Exception ex)
            {
                _logger.Error(LogModule, $"OnToastHidden threw: {ex.Message}");
            }
        }

        private sealed class ActiveToastRecord
        {
            public readonly string CacheKey;
            public readonly IUIToastView View;
            public readonly InstanceLease Lease;
            public float RemainingSeconds;

            public ActiveToastRecord(string cacheKey, IUIToastView view, InstanceLease lease, float durationSeconds)
            {
                CacheKey = cacheKey;
                View = view;
                Lease = lease;
                RemainingSeconds = durationSeconds;
            }
        }

        private sealed class PooledToastRecord
        {
            public readonly IUIToastView View;
            public readonly InstanceLease Lease;

            public PooledToastRecord(IUIToastView view, InstanceLease lease)
            {
                View = view;
                Lease = lease;
            }
        }
    }
}
