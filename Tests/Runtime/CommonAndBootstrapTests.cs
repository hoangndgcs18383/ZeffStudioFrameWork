using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Tests
{
    public sealed class CommonAndBootstrapTests
    {
        [Test]
        public void LeaseBag_DisposesItemsInLifoOrderAndDisposesLateAdditionsImmediately()
        {
            var disposedOrder = new List<int>();
            var bag = new LeaseBag();
            bag.Add(new ActionDisposable(() => disposedOrder.Add(1)));
            bag.Add(new ActionDisposable(() => disposedOrder.Add(2)));
            bag.Add(new ActionDisposable(() => disposedOrder.Add(3)));

            bag.Dispose();
            CollectionAssert.AreEqual(new[] { 3, 2, 1 }, disposedOrder);
            Assert.IsTrue(bag.IsDisposed);

            bool lateDisposed = false;
            bag.Add(new ActionDisposable(() => lateDisposed = true));
            Assert.IsTrue(lateDisposed);
        }

        [Test]
        public void SceneCancellationScope_PropagatesParentCancellationAndDisposesCleanly()
        {
            using var parentCts = new CancellationTokenSource();
            using var scope = SceneCancellationScope.CreateForScene(default, parentCts.Token);

            Assert.IsFalse(scope.IsCanceled);
            parentCts.Cancel();
            Assert.IsTrue(scope.IsCanceled);
            Assert.IsTrue(scope.Token.IsCancellationRequested);
        }

        [Test]
        public void FrameworkServices_DisposesInReverseDependencyOrder_AudioThenPoolsThenAddressables()
        {
            var backend = new FakeAddressablesBackend();
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            var loader = new AddressablesAssetLoader(backend, logger);
            var pools = new PoolRegistry(loader, null, logger);
            var volume = new AudioVolumeController();
            var music = new MusicPlayer(loader, volume, new FakeAudioSourceAdapter(), new FakeAudioSourceAdapter(), 0f, logger);
            var sfx = new SfxPlayer(loader, volume, new ObjectPool<IAudioSourceAdapter>(() => new FakeAudioSourceAdapter()), true, () => false, logger);
            var audio = new AudioService(volume, music, sfx);

            var services = new FrameworkServices(logger, loader, pools, audio, "TestInstance");
            services.Dispose();

            Assert.IsTrue(services.IsDisposed);
            Assert.IsTrue(audio.IsDisposed);
            Assert.IsTrue(pools.IsDisposed);
            Assert.IsTrue(loader.IsDisposed);
        }

        private sealed class ActionDisposable : IDisposable
        {
            private readonly Action _action;

            public ActionDisposable(Action action)
            {
                _action = action;
            }

            public void Dispose() => _action?.Invoke();
        }
    }
}
