// Catalogue lookups: known rows, unknown ids, null id and ordinal case sensitivity.
namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerCatalogTests
    {
        [Test]
        public void SourceRows_MatchTheStartingValues()
        {
            PowerSourceDef generator;
            PowerSourceDef large;

            Assert.IsTrue(PowerCatalog.TryGetSource(PowerPieceIds.Generator, out generator));
            Assert.AreEqual("generator", generator.Id);
            Assert.AreEqual(2000f, generator.RatedWatts);
            Assert.AreEqual(12f, generator.RangeMeters);

            Assert.IsTrue(PowerCatalog.TryGetSource(PowerPieceIds.GeneratorLarge, out large));
            Assert.AreEqual("generator_large", large.Id);
            Assert.AreEqual(6000f, large.RatedWatts);
            Assert.AreEqual(12f, large.RangeMeters);
        }

        [Test]
        public void LoadRows_MatchTheStartingValues()
        {
            AssertLoad(PowerPieceIds.WaterPump, "water_pump", 800f, 0);
            AssertLoad(PowerPieceIds.Floodlight, "floodlight", 500f, 1);
            AssertLoad(PowerPieceIds.Lamp, "lamp", 60f, 2);
        }

        [Test]
        public void UnknownIds_ReturnFalse()
        {
            PowerSourceDef source;
            PowerLoadDef load;

            Assert.IsFalse(PowerCatalog.TryGetSource("nope", out source));
            Assert.IsNull(source);
            Assert.IsFalse(PowerCatalog.TryGetSource(null, out source));
            Assert.IsFalse(PowerCatalog.TryGetSource("Generator", out source));

            Assert.IsFalse(PowerCatalog.TryGetLoad("nope", out load));
            Assert.IsNull(load);
            Assert.IsFalse(PowerCatalog.TryGetLoad(null, out load));
            Assert.IsFalse(PowerCatalog.TryGetLoad("Lamp", out load));
        }

        [Test]
        public void PieceIdConstants_HoldTheCatalogKeys()
        {
            Assert.AreEqual("generator", PowerPieceIds.Generator);
            Assert.AreEqual("generator_large", PowerPieceIds.GeneratorLarge);
            Assert.AreEqual("power_pole", PowerPieceIds.PowerPole);
            Assert.AreEqual("water_pump", PowerPieceIds.WaterPump);
            Assert.AreEqual("floodlight", PowerPieceIds.Floodlight);
            Assert.AreEqual("lamp", PowerPieceIds.Lamp);
        }

        private static void AssertLoad(string id, string expectedId, float watts, int shedRank)
        {
            PowerLoadDef def;
            Assert.IsTrue(PowerCatalog.TryGetLoad(id, out def));
            Assert.AreEqual(expectedId, def.Id);
            Assert.AreEqual(watts, def.Watts);
            Assert.AreEqual(shedRank, def.ShedRank);
        }
    }
}
