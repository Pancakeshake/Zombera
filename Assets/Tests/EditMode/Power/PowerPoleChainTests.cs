// Pole rules: chains extend reach, dead poles relay nothing, the hop cap is inclusive and zero kills all poles.
namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerPoleChainTests
    {
        [Test]
        public void PoleChain_ExtendsReachBeyondSourceRange()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 2000f, 12f) };
            var poles = new[]
            {
                PowerTestSupport.Pole("p1", 12f, 0f),
                PowerTestSupport.Pole("p2", 24f, 0f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 30f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, poles, loads);

            Assert.AreEqual(0, state.DeadPoleIds.Count);
            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
            Assert.AreEqual("s", state.Loads[0].NetworkId);
            Assert.AreEqual(2, state.Networks[0].PoleIds.Count);
        }

        [Test]
        public void PoleWithoutSource_IsDeadAndRelaysNothing()
        {
            var poles = new[] { PowerTestSupport.Pole("q", 100f, 0f) };
            var loads = new[] { PowerTestSupport.Load("l", 102f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(null, poles, loads);

            Assert.AreEqual(1, state.DeadPoleIds.Count);
            Assert.AreEqual("q", state.DeadPoleIds[0]);
            Assert.AreEqual(PowerLoadState.Unlinked, state.Loads[0].State);
            Assert.AreEqual(0, state.Networks.Count);
        }

        [Test]
        public void ChainCap_AtMaxHopsIsLive_OnePastIsDead()
        {
            var poles = new[]
            {
                PowerTestSupport.Pole("p12", 12f, 0f),
                PowerTestSupport.Pole("p24", 24f, 0f),
                PowerTestSupport.Pole("p36", 36f, 0f),
                PowerTestSupport.Pole("p48", 48f, 0f),
                PowerTestSupport.Pole("p60", 60f, 0f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 70f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 2000f, 12f) },
                poles,
                loads);

            CollectionAssert.DoesNotContain(state.DeadPoleIds, "p48");
            CollectionAssert.Contains(state.DeadPoleIds, "p60");
            Assert.AreEqual(PowerLoadState.Unlinked, state.Loads[0].State);
        }

        [Test]
        public void ShortestRoute_WinsWhenTwoSourcesFeedOneChain()
        {
            var poles = new[]
            {
                PowerTestSupport.Pole("p12", 12f, 0f),
                PowerTestSupport.Pole("p24", 24f, 0f),
                PowerTestSupport.Pole("p36", 36f, 0f),
                PowerTestSupport.Pole("p48", 48f, 0f),
                PowerTestSupport.Pole("p60", 60f, 0f),
                PowerTestSupport.Pole("p72", 72f, 0f)
            };
            var loads = new[] { PowerTestSupport.Load("l", 66f, 0f, 60f, 0) };
            var sourceA = PowerTestSupport.Source("a", 0f, 0f, 2000f, 12f);

            PowerGridState longRoute = PowerTestSupport.Build(new[] { sourceA }, poles, loads);
            PowerGridState shortRoute = PowerTestSupport.Build(
                new[] { sourceA, PowerTestSupport.Source("b", 84f, 0f, 1500f, 12f) },
                poles,
                loads);

            Assert.AreEqual(PowerLoadState.Unlinked, longRoute.Loads[0].State);
            Assert.AreEqual(PowerLoadState.Powered, shortRoute.Loads[0].State);
            Assert.AreEqual("a", shortRoute.Loads[0].NetworkId);
            Assert.AreEqual(1, shortRoute.Networks.Count);
            Assert.AreEqual(3500.0, shortRoute.Networks[0].AvailableWatts);
            Assert.AreEqual(0, shortRoute.DeadPoleIds.Count);
        }

        [Test]
        public void MaxPoleHopsZero_MakesEveryPoleDead()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 2000f, 12f) };
            var poles = new[] { PowerTestSupport.Pole("p", 12f, 0f) };
            var loads = new[] { PowerTestSupport.Load("l", 22f, 0f, 60f, 0) };

            PowerGridState state = PowerNetworkBuilder.Build(
                sources,
                poles,
                loads,
                new PowerTuning(12.0, 0));

            Assert.AreEqual(1, state.DeadPoleIds.Count);
            Assert.AreEqual("p", state.DeadPoleIds[0]);
            Assert.AreEqual(PowerLoadState.Unlinked, state.Loads[0].State);
            Assert.AreEqual(1, state.Networks.Count);
            Assert.AreEqual(0, state.Networks[0].PoleIds.Count);
        }
    }
}
