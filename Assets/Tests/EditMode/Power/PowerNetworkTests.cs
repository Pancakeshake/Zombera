// Network rules: separation, merging, range choice and the fact that loads never join two networks.
namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerNetworkTests
    {
        [Test]
        public void TwoSeparateNetworks()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("b", 100f, 0f, 2000f, 12f),
                PowerTestSupport.Source("a", 0f, 0f, 1000f, 12f)
            };

            PowerGridState state = PowerTestSupport.Build(sources, null, null);

            Assert.AreEqual(2, state.Networks.Count);
            Assert.AreEqual("a", state.Networks[0].Id);
            Assert.AreEqual("b", state.Networks[1].Id);
            Assert.AreEqual(1000.0, state.Networks[0].AvailableWatts);
            Assert.AreEqual(2000.0, state.Networks[1].AvailableWatts);
        }

        [Test]
        public void TwoSourcesInRangeMergeAndAddWatts()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("a", 0f, 0f, 500f, 12f),
                PowerTestSupport.Source("b", 10f, 0f, 500f, 12f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 5f, 0f, 900f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual(1, state.Networks.Count);
            Assert.AreEqual("a", state.Networks[0].Id);
            CollectionAssert.AreEqual(new[] { "a", "b" }, state.Networks[0].SourceIds);
            Assert.AreEqual(1000.0, state.Networks[0].AvailableWatts);
            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
        }

        [Test]
        public void SourceToSource_UsesTheLargerRange()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("a", 0f, 0f, 1000f, 4f),
                PowerTestSupport.Source("b", 10f, 0f, 1000f, 12f)
            };

            PowerGridState state = PowerTestSupport.Build(sources, null, null);

            Assert.AreEqual(1, state.Networks.Count);
            Assert.AreEqual(2000.0, state.Networks[0].AvailableWatts);
        }

        [Test]
        public void SourceToPole_UsesTheLargerRange()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 2f) };
            var poles = new[] { PowerTestSupport.Pole("p", 12f, 0f) };
            var loads = new[] { PowerTestSupport.Load("l", 20f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, poles, loads);

            Assert.AreEqual(0, state.DeadPoleIds.Count);
            Assert.AreEqual(1, state.Networks[0].PoleIds.Count);
            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
            Assert.AreEqual("s", state.Loads[0].NetworkId);
        }

        [Test]
        public void LoadBetweenTwoNetworks_DoesNotMergeThem()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("a", 0f, 0f, 1000f, 12f),
                PowerTestSupport.Source("c", 20f, 0f, 1000f, 14f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 12f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual(2, state.Networks.Count);
            Assert.AreEqual(1, state.Networks[0].SourceIds.Count);
            Assert.AreEqual(1, state.Networks[1].SourceIds.Count);
            Assert.AreEqual("c", state.Loads[0].NetworkId);
            Assert.AreEqual(1, state.Networks[1].LoadIds.Count);
            Assert.AreEqual(0, state.Networks[0].LoadIds.Count);
        }

        [Test]
        public void LoneSource_IsItsOwnNetwork()
        {
            var sources = new[] { PowerTestSupport.Source("s", 5f, 5f, 2000f, 12f) };

            PowerGridState state = PowerTestSupport.Build(sources, null, null);

            Assert.AreEqual(1, state.Networks.Count);
            Assert.AreEqual("s", state.Networks[0].Id);
            CollectionAssert.AreEqual(new[] { "s" }, state.Networks[0].SourceIds);
            Assert.AreEqual(2000.0, state.Networks[0].AvailableWatts);
        }
    }
}
