using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class DevSpawnCapacityTests
    {
        [Test]
        public void RequiredKg_MinimumWins_WhenNeededWeightIsBelowIt()
        {
            Assert.AreEqual(500f, DevSpawnCapacity.RequiredKg(0f, 100f, 500f), 0.001f);
        }

        [Test]
        public void RequiredKg_FitsNeededWeightAndStaysBelowHeavyCarryRatio()
        {
            var requiredKg = DevSpawnCapacity.RequiredKg(10f, 2800f, 500f);

            Assert.AreEqual(5620f, requiredKg, 0.001f);
            Assert.Less((10f + 2800f) / requiredKg, 0.7f);
        }

        [Test]
        public void RequiredKg_NegativeUsedAndNeededCountAsZero()
        {
            Assert.AreEqual(0f, DevSpawnCapacity.RequiredKg(-10f, -5f, 0f), 0.001f);
            Assert.AreEqual(500f, DevSpawnCapacity.RequiredKg(-10f, -5f, 500f), 0.001f);
        }

        [Test]
        public void BagFromRequiredKg_AcceptsWholeFillThenFiftyOneMoreRounds()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var neededKg = 2160 * 0.01f;
            var bag = InventoryFixtures.NewWeightBag(
                "dev-spawn",
                ItemOwner.Player,
                () => DevSpawnCapacity.RequiredKg(0f, neededKg, 0f),
                ids,
                catalog);

            Assert.IsTrue(bag.TryAdd(InventoryFixtures.Ammo, 2160));
            Assert.IsTrue(bag.TryAdd(InventoryFixtures.Ammo, 51));
            Assert.AreEqual(2211, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(22.11f, bag.UsedWeightKg, 0.001f);
        }

        [Test]
        public void FixedCapacityBag_RefusesFiftyOneRoundsOnceAtLimit()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = InventoryFixtures.NewWeightBag(
                "fixed-limit",
                ItemOwner.Player,
                () => 21.6f,
                ids,
                catalog);

            Assert.IsTrue(bag.TryAdd(InventoryFixtures.Ammo, 2160));
            Assert.AreEqual(21.6f, bag.UsedWeightKg, 0.001f);
            Assert.IsFalse(bag.TryAdd(InventoryFixtures.Ammo, 51));
            Assert.AreEqual(2160, bag.Count(InventoryFixtures.Ammo));
        }
    }
}
