// Load attachment: nearest reachable node, ordinal id tie-break and running-network preference.
namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerLoadAttachmentTests
    {
        [Test]
        public void NearestNodeWins()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("a", 0f, 0f, 1000f, 12f),
                PowerTestSupport.Source("c", 20f, 0f, 1000f, 14f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 7f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual("a", state.Loads[0].NetworkId);
            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
        }

        [Test]
        public void EqualDistance_TieBreaksByOrdinalId()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("z", 0f, 0f, 1000f, 12f),
                PowerTestSupport.Source("a", 20f, 0f, 1000f, 14f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 10f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual("a", state.Loads[0].NetworkId);
            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
        }

        [Test]
        public void RunningNetwork_BeatsANearerStoppedOne()
        {
            var sources = new[]
            {
                PowerTestSupport.StoppedSource("stop", 0f, 0f, 1000f, 8f),
                PowerTestSupport.Source("run", 12f, 0f, 1000f, 8f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 4f, 0f, 700f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual(2, state.Networks.Count);
            Assert.AreEqual("run", state.Loads[0].NetworkId);
            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
        }

        [Test]
        public void OnlyAStoppedNetwork_GivesNoSource()
        {
            var sources = new[] { PowerTestSupport.StoppedSource("stop", 0f, 0f, 1000f, 12f) };
            var loads = new[] { PowerTestSupport.Load("pump", 1f, 0f, 800f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual("stop", state.Loads[0].NetworkId);
            Assert.AreEqual(PowerLoadState.NoSource, state.Loads[0].State);
            Assert.AreEqual(0.0, state.Networks[0].AvailableWatts);
            Assert.AreEqual(800.0, state.Networks[0].DemandWatts);
            Assert.AreEqual(0.0, state.Networks[0].UsedWatts);
            Assert.IsFalse(state.Networks[0].Overloaded);
            Assert.IsFalse(state.AnyOverload);
        }

        [Test]
        public void NearestNode_CanBeALivePole()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 20f) };
            var poles = new[] { PowerTestSupport.Pole("p", 10f, 0f) };
            var loads = new[] { PowerTestSupport.Load("l", 11f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, poles, loads);

            Assert.AreEqual("s", state.Loads[0].NetworkId);
            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
        }
    }
}
