// Shed rules: rank then id order, exact fit, stop as soon as it fits, no restore, switched-off loads draw nothing.
namespace Zombera.Tests.Power
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerShedTests
    {
        [Test]
        public void ShedsThePumpFirstAndTheLampLast()
        {
            var loads = new[]
            {
                CatalogLoad(PowerPieceIds.WaterPump, 1f, 0f),
                CatalogLoad(PowerPieceIds.Floodlight, 2f, 0f),
                CatalogLoad(PowerPieceIds.Lamp, 3f, 0f)
            };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 500f, 20f) },
                null,
                loads);

            PowerNetwork network = state.Networks[0];
            CollectionAssert.AreEqual(new[] { "water_pump", "floodlight" }, network.ShedLoadIds);
            Assert.AreEqual(1360.0, network.DemandWatts);
            Assert.AreEqual(60.0, network.UsedWatts);
            Assert.IsTrue(network.Overloaded);
            Assert.AreEqual(PowerLoadState.Shed, FindLoad(state, "water_pump").State);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "lamp").State);
        }

        [Test]
        public void ExactFit_ShedsNothing()
        {
            var loads = new[]
            {
                CatalogLoad(PowerPieceIds.WaterPump, 1f, 0f),
                CatalogLoad(PowerPieceIds.Lamp, 2f, 0f)
            };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 860f, 20f) },
                null,
                loads);

            Assert.AreEqual(0, state.Networks[0].ShedLoadIds.Count);
            Assert.AreEqual(860.0, state.Networks[0].UsedWatts);
            Assert.IsFalse(state.Networks[0].Overloaded);
            Assert.IsFalse(state.AnyOverload);
        }

        [Test]
        public void SheddingStopsAsSoonAsTheDemandFits()
        {
            var loads = new[]
            {
                CatalogLoad(PowerPieceIds.WaterPump, 1f, 0f),
                CatalogLoad(PowerPieceIds.Floodlight, 2f, 0f)
            };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 20f) },
                null,
                loads);

            CollectionAssert.AreEqual(new[] { "water_pump" }, state.Networks[0].ShedLoadIds);
            Assert.AreEqual(500.0, state.Networks[0].UsedWatts);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "floodlight").State);
        }

        [Test]
        public void AnEarlierSmallLoadIsNeverRestoredAfterALaterBigShed()
        {
            var loads = new[]
            {
                PowerTestSupport.Load("small", 1f, 0f, 100f, 0),
                PowerTestSupport.Load("big", 2f, 0f, 1000f, 1)
            };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 900f, 20f) },
                null,
                loads);

            CollectionAssert.AreEqual(new[] { "small", "big" }, state.Networks[0].ShedLoadIds);
            Assert.AreEqual(0.0, state.Networks[0].UsedWatts);
            Assert.AreEqual(PowerLoadState.Shed, state.Loads[0].State);
            Assert.AreEqual(PowerLoadState.Shed, state.Loads[1].State);
        }

        [Test]
        public void EqualRank_TieBreaksByOrdinalId()
        {
            var loads = new[]
            {
                PowerTestSupport.Load("b", 1f, 0f, 600f, 0),
                PowerTestSupport.Load("a", 2f, 0f, 600f, 0)
            };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 600f, 20f) },
                null,
                loads);

            CollectionAssert.AreEqual(new[] { "a" }, state.Networks[0].ShedLoadIds);
            Assert.AreEqual(600.0, state.Networks[0].UsedWatts);
            Assert.AreEqual(PowerLoadState.Shed, FindLoad(state, "a").State);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "b").State);
        }

        [Test]
        public void SwitchedOffLoadsDrawNothingAndAreNeverShed()
        {
            var loads = new[] { PowerTestSupport.OffLoad("lamp", 1f, 0f, 1000f, 0) };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 100f, 20f) },
                null,
                loads);

            Assert.AreEqual(PowerLoadState.SwitchedOff, state.Loads[0].State);
            Assert.AreEqual(0, state.Networks[0].DemandWatts);
            Assert.AreEqual(0, state.Networks[0].ShedLoadIds.Count);
            Assert.AreEqual(0, state.Networks[0].UsedWatts);
            Assert.IsFalse(state.AnyOverload);
        }

        [Test]
        public void ZeroWattLoad_IsPoweredWhenAvailableIsAboveZero()
        {
            var loads = new[] { PowerTestSupport.Load("zero", 1f, 0f, 0f, 0) };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 500f, 20f) },
                null,
                loads);

            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
            Assert.AreEqual(0, state.Networks[0].DemandWatts);
            Assert.IsTrue(state.HasPower("zero"));

            PowerGridState stopped = PowerTestSupport.Build(
                new[] { PowerTestSupport.StoppedSource("s", 0f, 0f, 500f, 20f) },
                null,
                loads);
            Assert.AreEqual(PowerLoadState.NoSource, stopped.Loads[0].State);
        }

        [Test]
        public void AnyOverload_ReportsWhenAnyNetworkSheds()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("a", 0f, 0f, 100f, 12f),
                PowerTestSupport.Source("b", 100f, 0f, 1000f, 12f)
            };
            var loads = new[]
            {
                PowerTestSupport.Load("over", 1f, 0f, 200f, 0),
                PowerTestSupport.Load("fine", 101f, 0f, 60f, 0)
            };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.IsTrue(state.AnyOverload);
            Assert.IsTrue(state.Networks[0].Overloaded);
            Assert.IsFalse(state.Networks[1].Overloaded);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "fine").State);
        }

        private static PowerLoadInput CatalogLoad(string id, float x, float z)
        {
            PowerLoadDef def;
            Assert.IsTrue(PowerCatalog.TryGetLoad(id, out def), "catalogue row missing for " + id);
            return new PowerLoadInput(id, x, z, def.Watts, def.ShedRank, true);
        }

        private static PowerLoadResult FindLoad(PowerGridState state, string id)
        {
            PowerLoadResult load;
            Assert.IsTrue(state.TryGetLoad(id, out load), "missing load " + id);
            return load;
        }
    }
}
