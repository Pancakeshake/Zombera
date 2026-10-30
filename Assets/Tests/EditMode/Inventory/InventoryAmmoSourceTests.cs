using NUnit.Framework;
using Zombera.Combat;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;

namespace Zombera.Tests.Inventory
{
    public sealed class InventoryAmmoSourceTests
    {
        [Test]
        public void CountAvailable_ReadsBagAndReturnsZeroForMissingBagOrId()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Ammo, 7);
            var source = new InventoryAmmoSource(() => bag);

            Assert.AreEqual(7, source.CountAvailable(InventoryFixtures.Ammo));
            Assert.AreEqual(0, source.CountAvailable(string.Empty));
            Assert.AreEqual(0, source.CountAvailable(null));

            var noBag = new InventoryAmmoSource(() => null);
            Assert.AreEqual(0, noBag.CountAvailable(InventoryFixtures.Ammo));
        }

        [Test]
        public void Take_RemovesAndReturnsAmount_PartialWhenShort_ZeroWhenEmpty()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Ammo, 5);
            var source = new InventoryAmmoSource(() => bag);

            Assert.AreEqual(2, source.Take(InventoryFixtures.Ammo, 2));
            Assert.AreEqual(3, bag.Count(InventoryFixtures.Ammo));

            Assert.AreEqual(3, source.Take(InventoryFixtures.Ammo, 10));
            Assert.AreEqual(0, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(0, source.Take(InventoryFixtures.Ammo, 1));
            Assert.AreEqual(0, source.Take(string.Empty, 1));
        }

        [Test]
        public void Take_NonPositiveCountRemovesNothing()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Ammo, 3);
            var source = new InventoryAmmoSource(() => bag);

            Assert.AreEqual(0, source.Take(InventoryFixtures.Ammo, 0));
            Assert.AreEqual(0, source.Take(InventoryFixtures.Ammo, -2));
            Assert.AreEqual(3, bag.Count(InventoryFixtures.Ammo));
        }

        [Test]
        public void Reservation_ByAnotherOwnerIsNeitherCountedNorTaken()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Ammo, 10);
            bag.ReservationViewOwnerKey = 2L;
            Assert.IsTrue(bag.TryReserve(InventoryFixtures.Ammo, 4, 1L, out var reservationId));
            var source = new InventoryAmmoSource(() => bag);

            Assert.AreEqual(6, source.CountAvailable(InventoryFixtures.Ammo));
            Assert.AreEqual(6, source.Take(InventoryFixtures.Ammo, 10));

            // The other owner's 4 rounds were left in the bag, just hidden from this view.
            Assert.AreEqual(0, source.CountAvailable(InventoryFixtures.Ammo));
            bag.Release(reservationId);
            Assert.AreEqual(4, source.CountAvailable(InventoryFixtures.Ammo));
            Assert.AreEqual(4, bag.Count(InventoryFixtures.Ammo));
        }

        [Test]
        public void CountAvailable_ResolvesProviderPerCall()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var first = Bag("first", catalog, ids);
            var second = Bag("second", catalog, ids);
            InventoryFixtures.Add(first, InventoryFixtures.Ammo, 5);
            InventoryFixtures.Add(second, InventoryFixtures.Ammo, 9);
            ItemContainer current = first;
            var source = new InventoryAmmoSource(() => current);

            Assert.AreEqual(5, source.CountAvailable(InventoryFixtures.Ammo));

            current = second;
            Assert.AreEqual(9, source.CountAvailable(InventoryFixtures.Ammo));
        }

        [Test]
        public void SettleReserve_AddsRoundsAndClearsLedgerOnce()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            var source = new InventoryAmmoSource(() => bag);
            var ledger = new FakeLedger(InventoryFixtures.Ammo, 12);

            Assert.IsTrue(source.SettleReserve(ledger));
            Assert.AreEqual(12, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(1, ledger.ClearCount);
            Assert.AreEqual(0, ledger.Rounds);

            Assert.IsFalse(source.SettleReserve(ledger));
            Assert.AreEqual(12, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(1, ledger.ClearCount);
        }

        [Test]
        public void SettleReserve_ZeroRoundsAddsNothing()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            var source = new InventoryAmmoSource(() => bag);
            var ledger = new FakeLedger(InventoryFixtures.Ammo, 0);

            Assert.IsTrue(ledger.Active);
            Assert.IsFalse(source.SettleReserve(ledger));
            Assert.AreEqual(0, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(0, ledger.ClearCount);
        }

        [Test]
        public void SettleReserve_FullBagLeavesLedgerForLaterRetry()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var tight = Bag("tight", catalog, ids, 0.05f);
            var roomy = Bag("roomy", catalog, ids);
            ItemContainer current = tight;
            var source = new InventoryAmmoSource(() => current);
            var ledger = new FakeLedger(InventoryFixtures.Ammo, 10);

            Assert.IsFalse(source.SettleReserve(ledger));
            Assert.AreEqual(0, tight.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(10, ledger.Rounds);
            Assert.AreEqual(0, ledger.ClearCount);

            current = roomy;
            Assert.IsTrue(source.SettleReserve(ledger));
            Assert.AreEqual(10, roomy.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(0, ledger.Rounds);
        }

        [Test]
        public void SettleReserve_NullLedgerMissingBagOrNoActiveGunReturnsFalse()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            var source = new InventoryAmmoSource(() => bag);

            Assert.IsFalse(source.SettleReserve(null));
            Assert.IsFalse(new InventoryAmmoSource(() => null).SettleReserve(
                new FakeLedger(InventoryFixtures.Ammo, 5)));

            var inactive = new FakeLedger(InventoryFixtures.Ammo, 5) { Active = false };
            Assert.IsFalse(source.SettleReserve(inactive));
            Assert.AreEqual(0, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(0, inactive.ClearCount);

            var noId = new FakeLedger(string.Empty, 5);
            Assert.IsFalse(source.SettleReserve(noId));
            Assert.AreEqual(0, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(0, noId.ClearCount);
        }

        [Test]
        public void Control_SettledRoundsEqualOriginalLedgerRoundsExactly()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", catalog, ids);
            var source = new InventoryAmmoSource(() => bag);
            var ledger = new FakeLedger(InventoryFixtures.Ammo, 37);
            var originalRounds = ledger.Rounds;

            Assert.IsTrue(source.SettleReserve(ledger));

            Assert.AreEqual(originalRounds, source.CountAvailable(InventoryFixtures.Ammo));
            Assert.AreEqual(originalRounds, bag.Count(InventoryFixtures.Ammo));
        }

        private static ItemContainer Bag(
            string id,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            float volumeL = 2000f)
        {
            return InventoryFixtures.NewVolumeBag(
                id,
                ItemOwner.Player,
                volumeL,
                new string[0],
                ids,
                catalog);
        }

        private sealed class FakeLedger : IAmmoReserveLedger
        {
            public FakeLedger(string ammoId, int rounds)
            {
                AmmoId = ammoId;
                Rounds = rounds;
            }

            public string AmmoId { get; }
            public int Rounds { get; private set; }
            public int ClearCount { get; private set; }
            public bool Active { get; set; } = true;

            public bool TryGetActiveReserve(out string ammoId, out int rounds)
            {
                ammoId = AmmoId;
                rounds = Rounds;
                return Active;
            }

            public void ClearActiveReserve()
            {
                Rounds = 0;
                ClearCount++;
            }
        }
    }
}
