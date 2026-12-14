using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Tests
{
    public sealed class AddressablesAssetLoaderTests
    {
        [Test]
        public async Task LoadAndRelease_UpdatesRefCountAndIsIdempotentOnDoubleRelease()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            AudioClip clip = TestAssetFactory.CreateAudioClip("SwordSwing");

            Task<AssetLease<AudioClip>> loadTask = loader.LoadAssetAsync<AudioClip>("sfx/sword");
            FakeAddressablesOperation<AudioClip> op = backend.LastOperation<AudioClip>();
            Assert.AreEqual(1, loader.InFlightOperationCount);

            op.CompleteSuccess(clip);
            AssetLease<AudioClip> lease = await loadTask;

            Assert.IsTrue(lease.IsValid);
            Assert.AreSame(clip, lease.Asset);
            Assert.AreEqual(1, loader.ActiveAssetLeaseCount);
            Assert.AreEqual(0, loader.InFlightOperationCount);
            Assert.AreEqual(1, backend.GetActiveRefCount("sfx/sword"));

            lease.Release();
            lease.Release(); // Double release must be safe and must not release handle twice.

            Assert.IsTrue(lease.IsReleased);
            Assert.IsFalse(lease.IsValid);
            Assert.IsNull(lease.Asset);
            Assert.AreEqual(0, loader.ActiveAssetLeaseCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("sfx/sword"));
            Assert.AreEqual(1, op.ReleaseCallCount);
        }

        [Test]
        public async Task LoadFailure_ReleasesFailedHandleAndReportsError()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));

            Task<AssetLoadResult<AudioClip>> loadTask = loader.TryLoadAssetAsync<AudioClip>("missing/key");
            FakeAddressablesOperation<AudioClip> op = backend.LastOperation<AudioClip>();
            op.CompleteFailure(new InvalidOperationException("Not found"));

            AssetLoadResult<AudioClip> result = await loadTask;

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(result.IsCanceled);
            Assert.IsNull(result.Lease);
            Assert.IsInstanceOf<AddressablesLoadException>(result.Error);
            Assert.AreEqual(0, loader.ActiveAssetLeaseCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("missing/key"));
            Assert.AreEqual(1, op.ReleaseCallCount);
        }

        [Test]
        public void CancelMidLoad_ReleasesHandleImmediatelyWhenOperationFinishes()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            using var cts = new CancellationTokenSource();

            Task<AssetLease<AudioClip>> loadTask = loader.LoadAssetAsync<AudioClip>("bgm/level1", cts.Token);
            FakeAddressablesOperation<AudioClip> op = backend.LastOperation<AudioClip>();

            // Caller leaves scene / destroys object before Addressables finishes loading.
            cts.Cancel();

            Assert.IsTrue(loadTask.IsCanceled);
            Assert.AreEqual(0, loader.InFlightOperationCount);
            Assert.AreEqual(0, op.ReleaseCallCount); // Underlying op not done yet.

            // Later, Addressables completes the load -> loader must release it immediately.
            op.CompleteSuccess(TestAssetFactory.CreateAudioClip("Level1Bgm"));

            Assert.AreEqual(0, loader.ActiveAssetLeaseCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("bgm/level1"));
            Assert.AreEqual(1, op.ReleaseCallCount);
        }

        [Test]
        public async Task MultipleCallersSameAsset_KeepIndependentLeasesUntilAllRelease()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            AudioClip sharedClip = TestAssetFactory.CreateAudioClip("SharedExplosion");

            Task<AssetLease<AudioClip>> taskA = loader.LoadAssetAsync<AudioClip>("sfx/explosion");
            FakeAddressablesOperation<AudioClip> opA = backend.LastOperation<AudioClip>();

            Task<AssetLease<AudioClip>> taskB = loader.LoadAssetAsync<AudioClip>("sfx/explosion");
            FakeAddressablesOperation<AudioClip> opB = backend.LastOperation<AudioClip>();

            opA.CompleteSuccess(sharedClip);
            opB.CompleteSuccess(sharedClip);

            AssetLease<AudioClip> leaseA = await taskA;
            AssetLease<AudioClip> leaseB = await taskB;

            Assert.AreEqual(2, loader.ActiveAssetLeaseCount);
            Assert.AreEqual(2, backend.GetActiveRefCount("sfx/explosion"));

            leaseA.Release();
            Assert.IsFalse(leaseA.IsValid);
            Assert.IsTrue(leaseB.IsValid);
            Assert.AreSame(sharedClip, leaseB.Asset);
            Assert.AreEqual(1, backend.GetActiveRefCount("sfx/explosion"));

            leaseB.Release();
            Assert.AreEqual(0, loader.ActiveAssetLeaseCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("sfx/explosion"));
        }

        [Test]
        public async Task InstantiateAndDisposeLoader_ReleasesActiveAndAbandonsInFlight()
        {
            var backend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(backend, new FrameworkLogger(FrameworkLogLevel.None));
            var go1 = new GameObject("Enemy1");
            var go2 = new GameObject("Enemy2");

            Task<InstanceLease> task1 = loader.InstantiateAsync("prefabs/enemy");
            FakeAddressablesOperation<GameObject> op1 = backend.LastOperation<GameObject>();
            op1.CompleteSuccess(go1);
            InstanceLease lease1 = await task1;

            Task<InstanceLease> task2 = loader.InstantiateAsync("prefabs/enemy");
            FakeAddressablesOperation<GameObject> op2 = backend.LastOperation<GameObject>();

            Assert.AreEqual(1, loader.ActiveInstanceLeaseCount);
            Assert.AreEqual(1, loader.InFlightOperationCount);

            loader.Dispose();

            Assert.IsTrue(lease1.IsReleased);
            Assert.IsTrue(task2.IsCanceled);
            Assert.AreEqual(1, op1.ReleaseCallCount);

            // Late completion of op2 after loader disposal must still release the handle.
            op2.CompleteSuccess(go2);
            Assert.AreEqual(1, op2.ReleaseCallCount);
            Assert.AreEqual(0, backend.GetActiveRefCount("prefabs/enemy"));
        }
    }
}
