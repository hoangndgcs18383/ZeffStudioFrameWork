using System;
using System.Collections.Generic;
using NUnit.Framework;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Messaging;

namespace ZeffStudio.Framework.Tests
{
    public sealed class MessagingTests
    {
        private readonly struct DamageEvent
        {
            public readonly int Amount;
            public DamageEvent(int amount) => Amount = amount;
        }

        [Test]
        public void EventBus_PriorityOrderAndLeaseBagCleanup()
        {
            using var bus = new EventBus(new FrameworkLogger(FrameworkLogLevel.None));
            var order = new List<string>();
            var leases = new LeaseBag();

            leases.Add(bus.Subscribe<DamageEvent>(e => order.Add($"low:{e.Amount}"), priority: 0));
            leases.Add(bus.Subscribe<DamageEvent>(e => order.Add($"high:{e.Amount}"), priority: 10));
            leases.Add(bus.Subscribe<DamageEvent>(e => order.Add($"mid:{e.Amount}"), priority: 5));
            leases.Add(bus.Subscribe<DamageEvent>(e => order.Add($"high2:{e.Amount}"), priority: 10));

            Assert.AreEqual(4, bus.GetSubscriberCount<DamageEvent>());
            Assert.IsTrue(bus.HasSubscribers<DamageEvent>());

            bus.Publish(new DamageEvent(25));
            Assert.AreEqual(4, order.Count);
            Assert.AreEqual("high:25", order[0]);
            Assert.AreEqual("high2:25", order[1]);
            Assert.AreEqual("mid:25", order[2]);
            Assert.AreEqual("low:25", order[3]);

            leases.Dispose();
            Assert.AreEqual(0, bus.TotalSubscriberCount);
            Assert.IsFalse(bus.HasSubscribers<DamageEvent>());

            order.Clear();
            bus.Publish(new DamageEvent(99));
            Assert.AreEqual(0, order.Count);
        }

        [Test]
        public void EventBus_ReentrantSubscribeUnsubscribeAndExceptionIsolation()
        {
            using var bus = new EventBus(new FrameworkLogger(FrameworkLogLevel.None));
            var log = new List<string>();
            EventSubscription subToCancel = null;
            int lateCalls = 0;

            bus.Subscribe<DamageEvent>(e =>
            {
                log.Add("first");
                subToCancel?.Dispose();
                bus.Subscribe<DamageEvent>(_ => lateCalls++);
                throw new InvalidOperationException("Boom");
            }, priority: 10);

            subToCancel = bus.Subscribe<DamageEvent>(_ => log.Add("second"), priority: 5);
            bus.Subscribe<DamageEvent>(_ => log.Add("third"), priority: 1);

            bus.Publish(new DamageEvent(7));
            Assert.AreEqual(2, log.Count);
            Assert.AreEqual("first", log[0]);
            Assert.AreEqual("third", log[1]);
            Assert.AreEqual(0, lateCalls);

            bus.Publish(new DamageEvent(8));
            Assert.AreEqual(1, lateCalls);
        }

        [Test]
        public void EventBus_DisposeClearsSubscriptionsAndPreventsFutureDelivery()
        {
            var bus = new EventBus(new FrameworkLogger(FrameworkLogLevel.None));
            int calls = 0;
            EventSubscription sub = bus.Subscribe<DamageEvent>(_ => calls++);
            bus.Dispose();

            Assert.IsTrue(bus.IsDisposed);
            Assert.AreEqual(0, bus.TotalSubscriberCount);

            EventSubscription late = bus.Subscribe<DamageEvent>(_ => calls++);
            Assert.IsTrue(late.IsDisposed);

            bus.Publish(new DamageEvent(1));
            Assert.AreEqual(0, calls);

            // Idempotent dispose
            sub.Dispose();
            sub.Dispose();
        }
    }
}
