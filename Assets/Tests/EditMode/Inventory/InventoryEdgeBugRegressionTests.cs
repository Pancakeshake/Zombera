using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class InventoryEdgeBugRegressionTests
    {
        [Test]
        public void OverflowStacksKeepIncomingCondition()
        {
            var rig = SaveFixtures.NewRig();
            var stack = SaveFixtures.Item(2, InventoryFixtures.Bandage, 21, ItemQuality.Good,
                0.25f, 0.75f, 0, 0L, 0);
            var save = new InventorySaveDataV2
            {
                nextInstanceId = 3,
                units = new[]
                {
                    new UnitInventorySaveData { unitSaveId = SaveFixtures.UnitId, bag = new[] { stack } }
                }
            };

            InventorySaveRestore.Apply(save, rig.Context());

            Assert.AreEqual(3, rig.Bag.Contents.Count);
            foreach (var item in rig.Bag.Contents)
            {
                Assert.AreEqual(stack.condition, item.Condition);
                Assert.AreEqual(stack.maxCondition, item.MaxCondition);
            }
        }

        [Test]
        public void SaturatedReservationsReleaseIndependently()
        {
            var bag = SaveFixtures.NewRig().Bag;
            var key = InventoryFixtures.Key(InventoryFixtures.Bandage);
            Assert.IsTrue(bag.TryAdd(key, 3));
            var state = bag.CaptureState();
            state.NextReservationId = long.MaxValue - 1;
            bag.RestoreState(state);
            Assert.IsTrue(bag.TryReserve(key, 0, 1, 1, out _));
            Assert.IsTrue(bag.TryReserve(key.DefId, 1, 2, out _));
            Assert.IsTrue(bag.TryReserve(key, 0, 1, 3, out var last));

            bag.Release(last);
            bag.ReservationViewOwnerKey = 4;
            Assert.AreEqual(1, bag.Count(key));
        }

        [Test]
        public void KeyReservationSkipsFullyReservedStack()
        {
            var bag = SaveFixtures.NewRig().Bag;
            var key = InventoryFixtures.Key(InventoryFixtures.Bandage);
            Assert.IsTrue(bag.TryAdd(key, 12));
            Assert.IsTrue(bag.TryReserve(key, bag.Contents[0].InstanceId, 10, 1, out _));

            Assert.IsTrue(bag.TryReserve(key, 0, 2, 2, out var second));
            bag.ReservationViewOwnerKey = 3;
            Assert.AreEqual(0, bag.Count(key));
            bag.Release(second);
            Assert.AreEqual(2, bag.Count(key));
        }

        [Test]
        public void TransferMovesTwoNonStackablesByDefinition()
        {
            var rig = SaveFixtures.NewRig();
            var target = InventoryFixtures.NewWeightBag("target", ItemOwner.Player,
                () => 10f, rig.Ids, rig.Catalog);
            InventoryFixtures.Add(rig.Bag, InventoryFixtures.HeavyPlate, 2);
            var first = rig.Bag.Contents[0];
            var second = rig.Bag.Contents[1];
            var tx = new ItemTransaction().Add(rig.Bag, target, InventoryFixtures.HeavyPlate, 2);

            Assert.AreEqual(ItemTransactionResult.Ok, ItemTransactions.TryApply(tx));
            Assert.IsEmpty(rig.Bag.Contents);
            CollectionAssert.AreEqual(new[] { first, second }, target.Contents);
        }
    }
}
