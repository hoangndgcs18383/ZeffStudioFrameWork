using System;

namespace ZeffStudio.Framework.Pooling
{
    /// <summary>
    /// Optional lifecycle interface for pooled objects/components.
    /// <para>
    /// State reset contract:
    /// - The pool owns GameObject activation, parenting, and optional transform reset.
    /// - The pooled object owns gameplay/runtime state (velocity, HP, timers, particle systems,
    ///   event subscriptions) and MUST reset it inside <see cref="OnReturnToPool"/> / <see cref="OnRentFromPool"/>.
    /// </para>
    /// </summary>
    public interface IPoolable
    {
        /// <summary>
        /// Called immediately after the object is rented (after SetActive(true) for Unity components).
        /// </summary>
        void OnRentFromPool();

        /// <summary>
        /// Called right before the object is stored back in the pool (while still active for Unity components)
        /// or right before being destroyed during pool shutdown when <see cref="PoolCloseActivePolicy.ForceReturnAndDestroy"/> is used.
        /// </summary>
        void OnReturnToPool();
    }

    /// <summary>
    /// Defines behavior when the same instance is returned to a pool more than once
    /// or when an instance not owned by the pool is passed to Return.
    /// </summary>
    public enum PoolDuplicateReturnPolicy
    {
        LogWarningAndIgnore = 0,
        ThrowException = 1
    }

    /// <summary>
    /// Defines how instances still rented (active) are handled when a pool is disposed/closed.
    /// </summary>
    public enum PoolCloseActivePolicy
    {
        /// <summary>
        /// Invokes OnReturnToPool / onReturn hook on every active instance before destroying it.
        /// Recommended default so gameplay code can stop coroutines/audio/events before destruction.
        /// </summary>
        ForceReturnAndDestroy = 0,

        /// <summary>
        /// Destroys active instances immediately without invoking OnReturnToPool.
        /// </summary>
        DestroyImmediately = 1
    }

    /// <summary>
    /// Read-only diagnostics snapshot for Unity Editor debugging and telemetry.
    /// </summary>
    public readonly struct PoolDebugSnapshot
    {
        public string PoolName { get; }
        public string ItemTypeName { get; }
        public int ActiveCount { get; }
        public int IdleCount { get; }
        public int TotalCreatedCount { get; }
        public int MaxSize { get; }
        public bool HoldsAddressablesResource { get; }
        public bool IsDisposed { get; }

        public PoolDebugSnapshot(
            string poolName,
            string itemTypeName,
            int activeCount,
            int idleCount,
            int totalCreatedCount,
            int maxSize,
            bool holdsAddressablesResource,
            bool isDisposed)
        {
            PoolName = poolName;
            ItemTypeName = itemTypeName;
            ActiveCount = activeCount;
            IdleCount = idleCount;
            TotalCreatedCount = totalCreatedCount;
            MaxSize = maxSize;
            HoldsAddressablesResource = holdsAddressablesResource;
            IsDisposed = isDisposed;
        }
    }

    /// <summary>
    /// Common control surface allowing <see cref="PoolRegistry"/> and the Editor Debugger
    /// to inspect and dispose heterogeneous pools uniformly.
    /// </summary>
    public interface IManagedPool : IDisposable
    {
        string PoolName { get; }
        bool IsDisposed { get; }
        PoolDebugSnapshot GetDebugSnapshot();
    }
}
