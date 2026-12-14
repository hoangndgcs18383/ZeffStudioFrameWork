using System;
using UnityEngine;

namespace ZeffStudio.Framework.Addressables
{
    public enum AddressablesLeaseKind
    {
        Asset = 0,
        Instance = 1,
        AssetGroup = 2
    }

    /// <summary>
    /// Snapshot metadata used by diagnostics and the Unity Editor Framework Debugger.
    /// </summary>
    public readonly struct AddressablesLeaseDebugInfo
    {
        public int LeaseId { get; }
        public AddressablesLeaseKind Kind { get; }
        public string KeyDescription { get; }
        public string AssetTypeName { get; }
        public bool IsValid { get; }

        public AddressablesLeaseDebugInfo(
            int leaseId,
            AddressablesLeaseKind kind,
            string keyDescription,
            string assetTypeName,
            bool isValid)
        {
            LeaseId = leaseId;
            Kind = kind;
            KeyDescription = keyDescription;
            AssetTypeName = assetTypeName;
            IsValid = isValid;
        }
    }

    internal interface ITrackedLease
    {
        int LeaseId { get; }
        AddressablesLeaseDebugInfo GetDebugInfo();
        void ReleaseFromOwner();
    }

    /// <summary>
    /// Explicit ownership token for a loaded Addressables asset.
    /// Callers MUST retain this lease while using <see cref="Asset"/> and call
    /// <see cref="Release"/> (or <see cref="Dispose"/>) when finished.
    /// Calling Release more than once is safe (idempotent).
    /// </summary>
    public sealed class AssetLease<T> : IDisposable, ITrackedLease where T : UnityEngine.Object
    {
        private T _asset;
        private Action<AssetLease<T>> _releaseCallback;
        private bool _isReleased;

        public int LeaseId { get; }
        public string KeyDescription { get; }
        public bool IsReleased => _isReleased;

        /// <summary>
        /// True while the lease has not been released and the referenced Unity asset is still alive.
        /// </summary>
        public bool IsValid => !_isReleased && _asset != null;

        /// <summary>
        /// Loaded Unity asset. Returns null after <see cref="Release"/> is called.
        /// </summary>
        public T Asset => _isReleased ? null : _asset;

        internal AssetLease(int leaseId, string keyDescription, T asset, Action<AssetLease<T>> releaseCallback)
        {
            LeaseId = leaseId;
            KeyDescription = keyDescription ?? "<unknown>";
            _asset = asset;
            _releaseCallback = releaseCallback;
        }

        /// <summary>
        /// Releases the underlying Addressables handle owned by this lease.
        /// Safe to call multiple times; subsequent calls are no-ops.
        /// </summary>
        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            _asset = null;

            Action<AssetLease<T>> callback = _releaseCallback;
            _releaseCallback = null;
            callback?.Invoke(this);
        }

        public void Dispose()
        {
            Release();
        }

        void ITrackedLease.ReleaseFromOwner()
        {
            Release();
        }

        AddressablesLeaseDebugInfo ITrackedLease.GetDebugInfo()
        {
            return new AddressablesLeaseDebugInfo(
                LeaseId,
                AddressablesLeaseKind.Asset,
                KeyDescription,
                typeof(T).Name,
                IsValid);
        }
    }

    /// <summary>
    /// Explicit ownership token for an instantiated Addressables <see cref="GameObject"/>.
    /// Callers MUST call <see cref="Release"/> (or <see cref="Dispose"/>) when finished so
    /// <c>Addressables.ReleaseInstance</c> destroys the instance and releases the handle.
    /// </summary>
    public sealed class InstanceLease : IDisposable, ITrackedLease
    {
        private GameObject _instance;
        private Action<InstanceLease> _releaseCallback;
        private bool _isReleased;

        public int LeaseId { get; }
        public string KeyDescription { get; }
        public bool IsReleased => _isReleased;
        public bool IsValid => !_isReleased && _instance != null;
        public GameObject Instance => _isReleased ? null : _instance;

        internal InstanceLease(int leaseId, string keyDescription, GameObject instance, Action<InstanceLease> releaseCallback)
        {
            LeaseId = leaseId;
            KeyDescription = keyDescription ?? "<unknown>";
            _instance = instance;
            _releaseCallback = releaseCallback;
        }

        public bool TryGetComponent<T>(out T component) where T : Component
        {
            if (IsValid)
            {
                return _instance.TryGetComponent(out component);
            }

            component = null;
            return false;
        }

        /// <summary>
        /// Releases the Addressables instance handle and destroys the GameObject if still alive.
        /// Safe to call multiple times; subsequent calls are no-ops.
        /// </summary>
        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            _instance = null;

            Action<InstanceLease> callback = _releaseCallback;
            _releaseCallback = null;
            callback?.Invoke(this);
        }

        public void Dispose()
        {
            Release();
        }

        void ITrackedLease.ReleaseFromOwner()
        {
            Release();
        }

        AddressablesLeaseDebugInfo ITrackedLease.GetDebugInfo()
        {
            return new AddressablesLeaseDebugInfo(
                LeaseId,
                AddressablesLeaseKind.Instance,
                KeyDescription,
                nameof(GameObject),
                IsValid);
        }
    }

    /// <summary>
    /// Explicit ownership token for a group of Addressables assets loaded by label or multi-key.
    /// Callers MUST retain this lease while using any asset in <see cref="Assets"/> and call
    /// <see cref="Release"/> (or <see cref="Dispose"/>) when finished.
    /// </summary>
    public sealed class AssetGroupLease<T> : IDisposable, ITrackedLease where T : UnityEngine.Object
    {
        private System.Collections.Generic.IReadOnlyList<T> _assets;
        private Action<AssetGroupLease<T>> _releaseCallback;
        private bool _isReleased;

        public int LeaseId { get; }
        public string KeyDescription { get; }
        public bool IsReleased => _isReleased;
        public bool IsValid => !_isReleased && _assets != null;
        public System.Collections.Generic.IReadOnlyList<T> Assets => _isReleased ? System.Array.Empty<T>() : _assets;

        internal AssetGroupLease(
            int leaseId,
            string keyDescription,
            System.Collections.Generic.IReadOnlyList<T> assets,
            Action<AssetGroupLease<T>> releaseCallback)
        {
            LeaseId = leaseId;
            KeyDescription = keyDescription ?? "<unknown>";
            _assets = assets ?? System.Array.Empty<T>();
            _releaseCallback = releaseCallback;
        }

        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            _assets = null;

            Action<AssetGroupLease<T>> callback = _releaseCallback;
            _releaseCallback = null;
            callback?.Invoke(this);
        }

        public void Dispose() => Release();

        void ITrackedLease.ReleaseFromOwner() => Release();

        AddressablesLeaseDebugInfo ITrackedLease.GetDebugInfo()
        {
            return new AddressablesLeaseDebugInfo(
                LeaseId,
                AddressablesLeaseKind.AssetGroup,
                KeyDescription,
                $"IList<{typeof(T).Name}>",
                IsValid);
        }
    }
}
