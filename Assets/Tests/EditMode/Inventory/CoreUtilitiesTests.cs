using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class CoreUtilitiesTests
    {
        [Test]
        public void ContainerIds_BuildAndParseRoundTrip()
        {
            Assert.AreEqual("house:abc:3", ContainerIds.House("abc", 3));
            Assert.AreEqual("bld:7", ContainerIds.Base(7));
            Assert.AreEqual("corpse:2", ContainerIds.Corpse(2));
            Assert.AreEqual("drop:9", ContainerIds.Drop(9));
            Assert.AreEqual("evidence:station", ContainerIds.Evidence("station"));
            Assert.AreEqual("npc:42", ContainerIds.Npc(42));

            Assert.IsTrue(ContainerIds.TryParse(
                ContainerIds.House("abc", 3),
                out var prefix,
                out var tail));
            Assert.AreEqual("house", prefix);
            Assert.AreEqual("abc:3", tail);
            Assert.IsTrue(ContainerIds.TryParse("bld:7", out prefix, out tail));
            Assert.AreEqual("bld", prefix);
            Assert.AreEqual("7", tail);
            Assert.IsFalse(ContainerIds.TryParse("noseparator", out _, out _));
        }

        [Test]
        public void WorldPoint_DistanceAndEquality()
        {
            var origin = new WorldPoint(0f, 0f, 0f);
            var other = new WorldPoint(3f, 4f, 0f);
            Assert.AreEqual(5f, origin.DistanceTo(other), 0.001f);
            Assert.AreEqual(other, new WorldPoint(3f, 4f, 0f));
            Assert.AreNotEqual(other, origin);
        }

        [Test]
        public void ItemOwner_StolenKeysMatchStealthPersonPacking()
        {
            Assert.AreEqual(0L, ItemOwner.None.StolenKey);
            Assert.AreEqual(0L, ItemOwner.Player.StolenKey);
            Assert.AreEqual(OwnerKind.Person, ItemOwner.Person(7).Kind);
            Assert.AreEqual(1L << 32 | 7L, ItemOwner.Person(7).StolenKey);
            Assert.AreEqual("7", ItemOwner.Person(7).Key);

            var household = ItemOwner.Household("house-key");
            var faction = ItemOwner.Faction("law.police");
            Assert.AreNotEqual(0L, household.StolenKey);
            Assert.AreNotEqual(0L, faction.StolenKey);
            Assert.AreNotEqual(household.StolenKey, faction.StolenKey);

            var player = ItemOwner.Player;
            Assert.IsTrue(player == ItemOwner.Player);
            Assert.IsFalse(player == ItemOwner.None);
        }

        [Test]
        public void ConfiscateStolen_MovesOnlyStolenStacks_AndFlagsThem()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var source = InventoryFixtures.NewWeightBag(
                "source",
                ItemOwner.Household("h"),
                () => 100f,
                ids,
                catalog);
            var locker = InventoryFixtures.NewWeightBag(
                "locker",
                ItemOwner.Faction("law.police"),
                () => 100f,
                ids,
                catalog);

            InventoryFixtures.Add(source, InventoryFixtures.Bandage, 2, ItemQuality.Common, 42L);
            InventoryFixtures.Add(source, InventoryFixtures.Sword, 1);
            InventoryFixtures.Add(source, InventoryFixtures.Cash, 3);

            var moved = ItemStoreOps.ConfiscateStolen(source, locker);

            Assert.AreEqual(1, moved);
            Assert.AreEqual(0, source.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(1, source.Count(InventoryFixtures.Sword));
            Assert.AreEqual(3, source.Count(InventoryFixtures.Cash));
            Assert.AreEqual(2, locker.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(2, locker.CountStolen(InventoryFixtures.Bandage));
            var seized = InventoryFixtures.Single(locker, InventoryFixtures.Bandage);
            Assert.AreEqual(ItemFlags.Confiscated, seized.Flags & ItemFlags.Confiscated);
            Assert.AreEqual(42L, seized.StolenFromOwnerKey);
            Assert.AreEqual(0, ItemStoreOps.ConfiscateStolen(source, locker));
        }
    }
}
