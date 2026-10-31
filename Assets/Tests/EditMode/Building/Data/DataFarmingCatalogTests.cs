// B3 approved farming rows: ids, categories, footprints, costs, and the deliberate null station/container.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataFarmingCatalogTests
    {
        [TestCase("farm_plot", BuildCategory.Farm, 3f, 0.1f, 3f)]
        [TestCase("rain_barrel", BuildCategory.Storage, 0.8f, 1.1f, 0.8f)]
        [TestCase("rain_tank", BuildCategory.Storage, 2f, 2.2f, 2f)]
        [TestCase("generator", BuildCategory.Station, 1f, 0.9f, 0.7f)]
        public void FarmingRows_HaveTheApprovedCategoryAndFootprint(
            string id, BuildCategory category, float x, float y, float z)
        {
            var def = BuildCatalog.Get(id);

            Assert.That(def.Category, Is.EqualTo(category));
            DataTestAssert.Near(x, def.FootprintMeters.X);
            DataTestAssert.Near(y, def.FootprintMeters.Y);
            DataTestAssert.Near(z, def.FootprintMeters.Z);
            Assert.That(def.MinTier, Is.EqualTo(1));
            Assert.That(def.MaxTier, Is.EqualTo(1));
        }

        [Test]
        public void FarmPlot_CostsTwoPlanksAndIsWalkable()
        {
            var def = BuildCatalog.Get("farm_plot");
            var cost = def.CostAt(1);

            Assert.That(cost.Length, Is.EqualTo(1));
            Assert.That(cost[0].ItemId, Is.EqualTo(BuildItemIds.WoodPlank));
            Assert.That(cost[0].Count, Is.EqualTo(2));
            Assert.That(def.Occluder.IsOpen, Is.True);
            Assert.That(def.SnapKind, Is.EqualTo(SnapKind.Free15));
        }

        [Test]
        public void RainBarrel_CostsFourPlanksAndTwoNails_WithNoContainer()
        {
            var def = BuildCatalog.Get("rain_barrel");
            var cost = def.CostAt(1);

            Assert.That(cost.Length, Is.EqualTo(2));
            Assert.That(DataTestAssert.CountOf(cost, BuildItemIds.WoodPlank), Is.EqualTo(4));
            Assert.That(DataTestAssert.CountOf(cost, BuildItemIds.Nails), Is.EqualTo(2));
            Assert.That(def.ContainerTypeId, Is.Null);
            Assert.That(def.Occluder.IsOpen, Is.False);
        }

        [Test]
        public void RainTank_CostsEightSheetMetalAndFourNails_WithNoContainer()
        {
            var def = BuildCatalog.Get("rain_tank");
            var cost = def.CostAt(1);

            Assert.That(cost.Length, Is.EqualTo(2));
            Assert.That(DataTestAssert.CountOf(cost, BuildItemIds.SheetMetal), Is.EqualTo(8));
            Assert.That(DataTestAssert.CountOf(cost, BuildItemIds.Nails), Is.EqualTo(4));
            Assert.That(def.ContainerTypeId, Is.Null);
        }

        [Test]
        public void Generator_CostsScrapSheetAndNails_WithNoStationType()
        {
            var def = BuildCatalog.Get("generator");
            var cost = def.CostAt(1);

            Assert.That(cost.Length, Is.EqualTo(3));
            Assert.That(DataTestAssert.CountOf(cost, BuildItemIds.ScrapMetal), Is.EqualTo(10));
            Assert.That(DataTestAssert.CountOf(cost, BuildItemIds.SheetMetal), Is.EqualTo(4));
            Assert.That(DataTestAssert.CountOf(cost, BuildItemIds.Nails), Is.EqualTo(4));
            Assert.That(def.StationTypeId, Is.Null);
        }

        [Test]
        public void FarmingRows_HaveNoStationOrContainerIndexEntry()
        {
            Assert.That(BuildCatalog.TryGetByStationType("generator", out _), Is.False);
            Assert.That(BuildCatalog.TryGetByContainerType("rain_barrel", out _), Is.False);
            Assert.That(BuildCatalog.TryGetByContainerType("rain_tank", out _), Is.False);
        }
    }
}
