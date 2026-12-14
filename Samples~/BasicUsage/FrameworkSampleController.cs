using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.AddressableAssets;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;
#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.UniTaskIntegration;
#else
using System.Threading.Tasks;
#endif

namespace ZeffStudio.Framework.Samples
{
    /// <summary>
    /// End-to-end sample demonstrating:
    /// 1. Explicit service wiring via <see cref="FrameworkBootstrap"/> (no runtime Singleton).
    /// 2. Addressables asset loading with <see cref="LeaseBag"/> and <see cref="SceneCancellationScope"/>.
    /// 3. <see cref="AddressablesPrefabPool{T}"/> prewarm, rent, return, and scene-scoped cleanup.
    /// 4. Separate <see cref="MusicPlayer"/> (BGM) and <see cref="SfxPlayer"/> (pooled SFX).
    /// 5. Conditional switching between <c>UniTask</c> and <c>Task</c> via <c>ZEFF_UNITASK</c>.
    /// </summary>
    public sealed class FrameworkSampleController : MonoBehaviour
    {
        [Header("Wiring")]
        [SerializeField] private FrameworkBootstrap bootstrap;

        [Header("Addressables Sample Keys")]
        [SerializeField] private AssetReferenceT<Sprite> sampleIconRef;
        [SerializeField] private AssetReferenceGameObject projectilePrefabRef;

        [Header("Audio Sample Cues")]
        [SerializeField] private AudioCue backgroundMusicCue;
        [SerializeField] private AudioCue shootSfxCue;

        private readonly LeaseBag _ownedLeases = new LeaseBag();
        private readonly List<PooledProjectileExample> _liveProjectiles = new List<PooledProjectileExample>();

        private SceneCancellationScope _sceneScope;
        private AddressablesPrefabPool<PooledProjectileExample> _projectilePool;
        private AssetLease<Sprite> _iconLease;

        private void Start()
        {
            if (bootstrap == null)
            {
                Debug.LogError("[Zeff.Sample] Assign FrameworkBootstrap in the Inspector.");
                return;
            }

            _sceneScope = _ownedLeases.Add(
                SceneCancellationScope.CreateForScene(gameObject.scene, destroyCancellationToken));

#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
            InitializeSampleUniTaskAsync(_sceneScope.Token).Forget();
#else
            _ = InitializeSampleTaskAsync(_sceneScope.Token);
#endif
        }

        private void Update()
        {
            for (int i = _liveProjectiles.Count - 1; i >= 0; i--)
            {
                PooledProjectileExample projectile = _liveProjectiles[i];
                if (projectile == null || projectile.IsExpired)
                {
                    _liveProjectiles.RemoveAt(i);
                    if (projectile != null)
                    {
                        _projectilePool?.Return(projectile);
                    }
                }
            }
        }

        public void FireSampleProjectile()
        {
            if (_projectilePool == null || !_projectilePool.IsPrefabLoaded)
            {
                return;
            }

            PooledProjectileExample proj = _projectilePool.Rent(transform.position, transform.rotation);
            proj.Launch(transform.forward * 10f, lifetimeSeconds: 2f);
            _liveProjectiles.Add(proj);

            if (shootSfxCue != null)
            {
#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
                bootstrap.Services.Audio.Sfx
                    .PlayCueUniTaskAsync(shootSfxCue, transform.position, _sceneScope.Token)
                    .Forget();
#else
                _ = bootstrap.Services.Audio.Sfx.PlayCueAsync(shootSfxCue, transform.position, _sceneScope.Token);
#endif
            }
        }

        private void OnDestroy()
        {
            // Disposes _sceneScope (canceling in-flight loads), _iconLease, and any other caller-owned leases.
            // _projectilePool was registered with gameObject.scene so FrameworkBootstrap also disposes it on scene unload,
            // and calling Dispose() here is idempotent.
            _ownedLeases.Dispose();
            _projectilePool?.Dispose();
            _liveProjectiles.Clear();
        }

#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
        private async UniTaskVoid InitializeSampleUniTaskAsync(CancellationToken ct)
        {
            try
            {
                FrameworkServices services = bootstrap.Services;

                if (sampleIconRef != null && sampleIconRef.RuntimeKeyIsValid())
                {
                    _iconLease = _ownedLeases.Add(
                        await services.Addressables.LoadAssetUniTaskAsync<Sprite>(sampleIconRef, ct));
                }

                if (projectilePrefabRef != null && projectilePrefabRef.RuntimeKeyIsValid())
                {
                    _projectilePool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(
                        projectilePrefabRef,
                        new PoolOptions { PoolName = "[Pool] SampleProjectile", MaxSize = 32 },
                        ownerScene: gameObject.scene);

                    await _projectilePool.PrewarmUniTaskAsync(8, ct);
                }

                if (backgroundMusicCue != null)
                {
                    await services.Audio.Music.PlayCueUniTaskAsync(backgroundMusicCue, cancellationToken: ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when leaving the scene or destroying this object while loading.
            }
        }
#else
        private async Task InitializeSampleTaskAsync(CancellationToken ct)
        {
            try
            {
                FrameworkServices services = bootstrap.Services;

                if (sampleIconRef != null && sampleIconRef.RuntimeKeyIsValid())
                {
                    _iconLease = _ownedLeases.Add(
                        await services.Addressables.LoadAssetAsync<Sprite>(sampleIconRef, ct));
                }

                if (projectilePrefabRef != null && projectilePrefabRef.RuntimeKeyIsValid())
                {
                    _projectilePool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(
                        projectilePrefabRef,
                        new PoolOptions { PoolName = "[Pool] SampleProjectile", MaxSize = 32 },
                        ownerScene: gameObject.scene);

                    await _projectilePool.PrewarmAsync(8, ct);
                }

                if (backgroundMusicCue != null)
                {
                    await services.Audio.Music.PlayCueAsync(backgroundMusicCue, cancellationToken: ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when leaving the scene or destroying this object while loading.
            }
        }
#endif
    }
}
