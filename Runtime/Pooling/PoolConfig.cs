using UnityEngine;

namespace ZeffStudio.Framework.Pooling
{
    /// <summary>
    /// Inspector-configurable defaults for a component or Addressables prefab pool.
    /// Keep runtime pool state in the pool instance, never in this ScriptableObject.
    /// </summary>
    [CreateAssetMenu(fileName = "PoolConfig", menuName = "Zeff Studio/Framework/Pool Config")]
    public sealed class PoolConfig : ScriptableObject
    {
        [Min(0)]
        [Tooltip("Number of instances created ahead of time during Prewarm.")]
        public int initialSize = 8;

        [Min(0)]
        [Tooltip("Maximum idle instances retained in the pool. 0 means unlimited.")]
        public int maxSize = 64;

        [Tooltip("Behavior when an already-returned or foreign object is passed to Return().")]
        public PoolDuplicateReturnPolicy duplicateReturnPolicy = PoolDuplicateReturnPolicy.LogWarningAndIgnore;

        [Tooltip("How still-rented instances are handled when the pool is disposed.")]
        public PoolCloseActivePolicy closeActivePolicy = PoolCloseActivePolicy.ForceReturnAndDestroy;

        [Tooltip("If enabled, resets localPosition/localRotation/localScale to prefab defaults when returning to pool.")]
        public bool resetLocalTransformOnReturn = true;
    }

    /// <summary>
    /// Value-type options used when configuring pools from code without creating a ScriptableObject.
    /// </summary>
    public struct PoolOptions
    {
        public string PoolName;
        public int MaxSize;
        public PoolDuplicateReturnPolicy DuplicateReturnPolicy;
        public PoolCloseActivePolicy CloseActivePolicy;
        public bool ResetLocalTransformOnReturn;

        public static PoolOptions Default => new PoolOptions
        {
            PoolName = null,
            MaxSize = 0,
            DuplicateReturnPolicy = PoolDuplicateReturnPolicy.LogWarningAndIgnore,
            CloseActivePolicy = PoolCloseActivePolicy.ForceReturnAndDestroy,
            ResetLocalTransformOnReturn = true
        };

        public static PoolOptions FromConfig(PoolConfig config, string poolNameOverride = null)
        {
            if (config == null)
            {
                PoolOptions defaults = Default;
                defaults.PoolName = poolNameOverride;
                return defaults;
            }

            return new PoolOptions
            {
                PoolName = string.IsNullOrEmpty(poolNameOverride) ? config.name : poolNameOverride,
                MaxSize = config.maxSize,
                DuplicateReturnPolicy = config.duplicateReturnPolicy,
                CloseActivePolicy = config.closeActivePolicy,
                ResetLocalTransformOnReturn = config.resetLocalTransformOnReturn
            };
        }
    }
}
