using System;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class TransactionPoolTests
    {
        [Test]
        public void Clear_EmptiesLinesAndAllowsTheInstanceToBeReused()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var a = Bag("a", catalog, ids);
            var b = Bag("b", catalog, ids);
            var tx = new ItemTransaction()
                .Add(a, b, InventoryFixtures.Bandage, 1)
                .Add(a, b, InventoryFixtures.Food, 1);

            Assert.AreEqual(2, tx.Lines.Count);
            tx.Clear();
            Assert.AreEqual(0, tx.Lines.Count);

            tx.Add(a, b, InventoryFixtures.Wood, 1);
            Assert.AreEqual(1, tx.Lines.Count);
        }

        [Test]
        public void TryApply_ReusedTransaction_DoesNotAllocateInSteadyState()
        {
            var read = TryGetAllocatedBytesReader();
            if (read == null)
            {
                Assert.Ignore("GC.GetAllocatedBytesForCurrentThread is unavailable.");
                return;
            }

            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var a = Bag("a", catalog, ids);
            var b = Bag("b", catalog, ids);
            InventoryFixtures.Add(a, InventoryFixtures.Sword, 1);
            InventoryFixtures.Add(b, InventoryFixtures.Sword, 1);

            var tx = new ItemTransaction()
                .Add(a, b, InventoryFixtures.Sword, 1)
                .Add(b, a, InventoryFixtures.Sword, 1);

            for (var i = 0; i < 16; i++)
            {
                Assert.AreEqual(ItemTransactionResult.Ok, ItemTransactions.TryApply(tx));
            }

            var before = read();
            for (var i = 0; i < 1000; i++)
            {
                ItemTransactions.TryApply(tx);
            }

            var allocated = read() - before;

            Assert.AreEqual(1, a.Count(InventoryFixtures.Sword));
            Assert.AreEqual(1, b.Count(InventoryFixtures.Sword));
            Assert.AreEqual(
                0L,
                allocated,
                "TryApply allocated " + allocated + " bytes on the warmed-up path.");
        }

        private static Func<long> TryGetAllocatedBytesReader()
        {
            var method = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            if (method == null || method.ReturnType != typeof(long))
            {
                return null;
            }

            return (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), method);
        }

        private static ItemContainer Bag(
            string id,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids)
        {
            return InventoryFixtures.NewWeightBag(
                id,
                ItemOwner.Player,
                () => 1000f,
                ids,
                catalog);
        }
    }
}
