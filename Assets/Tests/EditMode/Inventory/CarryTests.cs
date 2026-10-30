using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class CarryTests
    {
        [Test]
        public void Carry_BaseLimitsAndBands_MatchApprovedNumbers()
        {
            Assert.AreEqual(20f, CarryCapacity.BaseKg(1), 0.001f);
            Assert.AreEqual(45f, CarryCapacity.BaseKg(100), 0.001f);

            var previous = CarryCapacity.BaseKg(1);
            for (var strength = 2; strength <= 100; strength++)
            {
                var current = CarryCapacity.BaseKg(strength);
                Assert.GreaterOrEqual(current + 0.0001f, previous);
                previous = current;
            }

            var context = new CarryContext(50, 10f, 5f);
            Assert.AreEqual(
                CarryCapacity.BaseKg(50) + 10f,
                CarryCapacity.LimitKg(context),
                0.001f);
            Assert.AreEqual(
                CarryCapacity.LimitKg(context) - 5f,
                CarryCapacity.FreeKg(context),
                0.001f);
            Assert.AreEqual(0f, CarryCapacity.FreeKg(new CarryContext(1, 0f, 999f)), 0.001f);
        }

        [Test]
        public void Carry_BandBoundariesSpeedAndPickupRules()
        {
            Assert.AreEqual(CarryBand.Normal, CarryCapacity.Band(100f, 100f));
            Assert.AreEqual(CarryBand.Encumbered, CarryCapacity.Band(100.01f, 100f));
            Assert.AreEqual(CarryBand.Encumbered, CarryCapacity.Band(125f, 100f));
            Assert.AreEqual(CarryBand.Overloaded, CarryCapacity.Band(125.01f, 100f));
            Assert.AreEqual(CarryBand.Normal, CarryCapacity.Band(0f, 0f));
            Assert.AreEqual(CarryBand.Overloaded, CarryCapacity.Band(1f, 0f));

            Assert.AreEqual(1f, CarryCapacity.SpeedMultiplier(CarryBand.Normal), 0.001f);
            Assert.AreEqual(0.75f, CarryCapacity.SpeedMultiplier(CarryBand.Encumbered), 0.001f);
            Assert.AreEqual(0f, CarryCapacity.SpeedMultiplier(CarryBand.Overloaded), 0.001f);
            Assert.IsTrue(CarryCapacity.AllowsSprint(CarryBand.Normal));
            Assert.IsFalse(CarryCapacity.AllowsSprint(CarryBand.Encumbered));
            Assert.IsTrue(CarryCapacity.AllowsPickup(CarryBand.Normal));
            Assert.IsTrue(CarryCapacity.AllowsPickup(CarryBand.Encumbered));
            Assert.IsFalse(CarryCapacity.AllowsPickup(CarryBand.Overloaded));
        }

        [Test]
        public void Carry_OverloadedBag_RefusesTransferIn()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var limit = 20f;
            var bag = InventoryFixtures.NewWeightBag(
                "bag",
                ItemOwner.Player,
                () => limit,
                ids,
                catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.HeavyPlate, 4);
            Assert.AreEqual(20f, bag.UsedWeightKg, 0.001f);

            limit = 15f;
            var band = CarryCapacity.Band(bag.UsedWeightKg, limit);
            Assert.AreEqual(CarryBand.Overloaded, band);
            Assert.IsFalse(CarryCapacity.AllowsPickup(band));

            var source = InventoryFixtures.NewWeightBag(
                "source",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);
            InventoryFixtures.Add(source, InventoryFixtures.HeavyPlate, 1);

            var tx = new ItemTransaction().Add(
                source,
                bag,
                new ItemStackKey(InventoryFixtures.HeavyPlate, 1, 0L),
                1);
            var result = ItemTransactions.TryApply(tx, out var failedLine);

            Assert.AreEqual(ItemTransactionResult.TargetFull, result);
            Assert.AreEqual(0, failedLine);
            Assert.AreEqual(4, bag.Count(InventoryFixtures.HeavyPlate));
            Assert.AreEqual(1, source.Count(InventoryFixtures.HeavyPlate));
        }
    }
}
