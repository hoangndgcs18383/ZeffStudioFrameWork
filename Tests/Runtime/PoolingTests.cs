using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Tests
{
    public sealed class PoolingTests
    {
        [Test]
        public void ObjectPool_RentAndReturn_ResetsPoolableAndGuardsDoubleReturn()
        {
            var logs = new RecordingLogSink();
            var logger = new FrameworkLogger(FrameworkLogLevel.Warning, logs);
            int nextId = 0;

            var pool = new ObjectPool<FakePoolItem>(
                createFunc: () => new FakePoolItem(++nextId),
                options: new PoolOptions
                {
                    PoolName = "TestPool",
                    DuplicateReturnPolicy = PoolDuplicateReturnPolicy.LogWarningAndIgnore
                },
                logger: logger);

            FakePoolItem item = pool.Rent();
            Assert.AreEqual(1, item.RentCount);
            Assert.AreEqual(1, pool.ActiveCount);
            Assert.AreEqual(0, pool.IdleCount);

            item.DirtyCounter = 42;
            Assert.IsTrue(pool.TryReturn(item));
            Assert.AreEqual(1, item.ReturnCount);
            Assert.AreEqual(0, item.DirtyCounter);
            Assert.AreEqual(0, pool.ActiveCount);
            Assert.AreEqual(1, pool.IdleCount);

            // Double return must be ignored and logged, never duplicating idle stack entries.
            Assert.IsFalse(pool.TryReturn(item));
            Assert.AreEqual(1, pool.IdleCount);
            Assert.AreEqual(1, item.ReturnCount);
            Assert.AreEqual(1, logs.Entries.Count);

            // Strict policy throws on duplicate return.
            var strictPool = new ObjectPool<FakePoolItem>(
                createFunc: () => new FakePoolItem(++nextId),
                options: new PoolOptions { DuplicateReturnPolicy = PoolDuplicateReturnPolicy.ThrowException },
                logger: logger);
            FakePoolItem strictItem = strictPool.Rent();
            strictPool.Return(strictItem);
            Assert.Throws<InvalidOperationException>(() => strictPool.Return(strictItem));

            pool.Dispose();
            strictPool.Dispose();
        }

        [Test]
        public async Task AddressablesPrefabPool_DisposesActiveAndIdleInstancesStrictlyBeforeReleasingPrefabLease()
        {
            var timeline = new List<string>();
            var backend = new FakeAddressablesBackend();
            backend.OnKeyReleasedEvent = key => timeline.Add($"ReleaseAddressables:{key}");

            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var adapter = new FakePrefabInstanceAdapter { SharedTimeline = timeline };
            var pool = new AddressablesPrefabPool<FakePoolItem>(
                loader,
                "prefabs/bullet",
                adapter,
                options: new PoolOptions
                {
                    PoolName = "BulletPool",
                    CloseActivePolicy = PoolCloseActivePolicy.ForceReturnAndDestroy
                },
                logger: new FrameworkLogger(FrameworkLogLevel.None));

            // Coalesced concurrent load requests should issue only ONE Addressables load.
            Task prewarmTask = pool.PrewarmAsync(2);
            Task secondWaiter = pool.EnsurePrefabLoadedAsync();
            Assert.AreEqual(1, backend.CreatedOperations.Count);

            FakeAddressablesOperation<GameObject> op = backend.LastOperation<GameObject>();
            op.CompleteSuccess(new GameObject("BulletPrefab"));
            await Task.WhenAll(prewarmTask, secondWaiter);

            Assert.IsTrue(pool.IsPrefabLoaded);
            Assert.AreEqual(2, pool.IdleCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("prefabs/bullet"));

            // Rent one active instance while leaving one idle instance in the pool.
            FakePoolItem activeItem = pool.Rent();
            Assert.AreEqual(1, pool.ActiveCount);
            Assert.AreEqual(1, pool.IdleCount);
            Assert.IsTrue(activeItem.IsActive);

            // Clear timeline right before Dispose to prove exact teardown order:
            // ALL Destroy events (active + idle) MUST happen strictly BEFORE ReleaseAddressables.
            timeline.Clear();
            pool.Dispose();

            Assert.IsTrue(pool.IsDisposed);
            Assert.IsTrue(activeItem.IsDestroyed);
            Assert.AreEqual(1, activeItem.ReturnCount); // ForceReturnAndDestroy called OnReturnToPool.
            Assert.AreEqual(0, backend.GetActiveRefCount("prefabs/bullet"));
            Assert.AreEqual(0, loader.ActiveAssetLeaseCount);

            int releaseIndex = timeline.IndexOf("ReleaseAddressables:prefabs/bullet");
            Assert.IsTrue(releaseIndex >= 2, $"Expected ReleaseAddressables after both destroys, got timeline: {string.Join(", ", timeline)}");

            int destroysBeforeRelease = 0;
            for (int i = 0; i < releaseIndex; i++)
            {
                if (timeline[i].StartsWith("Destroy:", StringComparison.Ordinal))
                {
                    destroysBeforeRelease++;
                }
            }

            Assert.AreEqual(2, destroysBeforeRelease);
            Assert.AreEqual(releaseIndex, timeline.Count - 1);
        }

        [Test]
        public void AddressablesPrefabPool_DisposeWhilePrefabLoading_ReleasesHandleOnLateCompletion()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var adapter = new FakePrefabInstanceAdapter();
            var pool = new AddressablesPrefabPool<FakePoolItem>(
                loader,
                "prefabs/slow_vfx",
                adapter,
                logger: new FrameworkLogger(FrameworkLogLevel.None));

            Task loadTask = pool.PrewarmAsync(4);
            FakeAddressablesOperation<GameObject> op = backend.LastOperation<GameObject>();

            pool.Dispose();
            Assert.IsTrue(loadTask.IsCanceled);

            // Simulate late Addressables completion after pool closed.
            op.CompleteSuccess(new GameObject("SlowVfx"));
            Assert.AreEqual(1, op.ReleaseCallCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("prefabs/slow_vfx"));
            Assert.AreEqual(0, loader.ActiveAssetLeaseCount);
        }
    }
}
