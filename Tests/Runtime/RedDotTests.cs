using System;
using System.Collections.Generic;
using NUnit.Framework;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.RedDot;

namespace ZeffStudio.Framework.Tests
{
    public sealed class RedDotTests
    {
        [Test]
        public void RedDotService_PropagatesHierarchicalCountsIncrementally_ClearsSubtreesAndBindsCleanly()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            using var redDot = new RedDotService(logger);
            var bag = new LeaseBag();

            var menuCounts = new List<int>();
            var shopFlags = new List<bool>();

            // Binding BEFORE child leaf paths exist works and delivers initial zero state.
            bag.Add(redDot.Bind("Menu", c => menuCounts.Add(c), invokeImmediately: true));
            bag.Add(redDot.BindFlag("Menu/Shop", active => shopFlags.Add(active), invokeImmediately: true));

            CollectionAssert.AreEqual(new[] { 0 }, menuCounts);
            CollectionAssert.AreEqual(new[] { false }, shopFlags);

            // Setting leaf increments all ancestors incrementally.
            redDot.SetCount("Menu/Shop/Daily/FreePack", 2);
            Assert.AreEqual(2, redDot.GetCount("Menu/Shop/Daily"));
            Assert.AreEqual(2, redDot.GetCount("Menu/Shop"));
            Assert.AreEqual(2, redDot.GetCount("Menu"));
            Assert.AreEqual(0, redDot.GetDirectCount("Menu"));

            // Trailing/leading slashes map to same normalized path.
            redDot.Increment("/Menu/Shop/Featured/", 3);
            Assert.AreEqual(5, redDot.GetCount("Menu/Shop"));
            Assert.AreEqual(5, redDot.GetCount("Menu"));
            Assert.IsTrue(redDot.IsActive("Menu/Shop"));

            // Debug snapshot reports active nodes deterministically.
            var snapshot = new List<RedDotNodeDebugInfo>();
            redDot.CopyActiveNodesDebugInfo(snapshot);
            Assert.IsTrue(snapshot.Count >= 4);

            // Clearing intermediate subtree updates parent & ancestors accurately.
            redDot.ClearPath("Menu/Shop/Daily");
            Assert.AreEqual(0, redDot.GetCount("Menu/Shop/Daily"));
            Assert.AreEqual(0, redDot.GetCount("Menu/Shop/Daily/FreePack"));
            Assert.AreEqual(3, redDot.GetCount("Menu/Shop"));
            Assert.AreEqual(3, redDot.GetCount("Menu"));

            CollectionAssert.AreEqual(new[] { 0, 2, 5, 3 }, menuCounts);
            CollectionAssert.AreEqual(new[] { false, true }, shopFlags);

            // Invalid paths rejected cleanly.
            Assert.Throws<ArgumentException>(() => redDot.SetCount("Menu//Broken", 1));
            Assert.Throws<ArgumentException>(() => redDot.SetCount("   ", 1));

            bag.Dispose();
            Assert.AreEqual(0, redDot.TotalListenerCount);

            redDot.ClearAll();
            Assert.AreEqual(0, redDot.ActiveBadgeNodeCount);
            Assert.AreEqual(0, redDot.GetCount("Menu"));
        }
    }
}
