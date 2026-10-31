using NUnit.Framework;
using Zombera.Characters;
using Zombera.Inventory;
using Zombera.Wanted.Host;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The police-host adapter over the confiscation move: the unit's stolen, non-cash stacks go to
    ///     the evidence locker, clean items stay in the bag, and a locker that cannot hold everything
    ///     leaves both stores exactly as they were.
    /// </summary>
    [TestFixture]
    public sealed class InventoryStolenGoodsConfiscatorTests
    {
        private const long StolenKey = 4242L;

        private ItemDef _sword;
        private ItemDef _ring;
        private ItemDef _cash;
        private ItemDef _wood;
        private ItemCatalog _catalog;
        private ItemContainer _bag;
        private ItemContainer _locker;

        [SetUp]
        public void SetUp()
        {
            _sword = Support.CoreDef("sword", weightKg: 1f);
            _ring = Support.CoreDef("ring", weightKg: 1f);
            _cash = Support.CoreDef("currency_cash", weightKg: 1f);
            _wood = Support.CoreDef("wood", weightKg: 1f);
            _catalog = Support.Catalog(_sword, _ring, _cash, _wood);
            _bag = Support.Container("bag", ItemOwner.None, _catalog);
            _locker = Support.Container("locker", ItemOwner.None, _catalog);
        }

        private InventoryStolenGoodsConfiscator Confiscator(float lockerWeightKg)
        {
            _locker = Support.Container("locker", ItemOwner.None, _catalog, lockerWeightKg);
            return new InventoryStolenGoodsConfiscator(_locker);
        }

        private Unit UnitWithBag()
        {
            return new Unit { UnitId = "u1", Inventory = new UnitInventory { Bag = _bag } };
        }

        [Test]
        public void ConfiscateStolen_NullUnitOrNullLocker_ReturnsZero()
        {
            Assert.That(new InventoryStolenGoodsConfiscator(null).ConfiscateStolen(UnitWithBag(), "house:1"),
                Is.EqualTo(0));
            Assert.That(Confiscator(100f).ConfiscateStolen(null, "house:1"), Is.EqualTo(0));
        }

        [Test]
        public void ConfiscateStolen_UnitWithoutInventory_ReturnsZero()
        {
            Assert.That(Confiscator(100f).ConfiscateStolen(new Unit { UnitId = "u1" }, "house:1"),
                Is.EqualTo(0));
        }

        [Test]
        public void ConfiscateStolen_MovesOnlyStolenNonCashStacks()
        {
            _bag.TryAdd(_sword.Id, 2, ItemQuality.Common, StolenKey);
            _bag.TryAdd(_cash.Id, 5, ItemQuality.Common, StolenKey);
            _bag.TryAdd(_wood.Id, 3);
            var confiscator = Confiscator(100f);

            var moved = confiscator.ConfiscateStolen(UnitWithBag(), "house:1");

            Assert.That(moved, Is.EqualTo(1), "one stolen stack (an instance) moved");
            Assert.That(_locker.Count(_sword.Id), Is.EqualTo(2), "both stolen swords reached the locker");
            Assert.That(_bag.Count(_sword.Id), Is.EqualTo(0));
            Assert.That(_bag.Count(_cash.Id), Is.EqualTo(5), "stolen cash is not confiscated");
            Assert.That(_bag.Count(_wood.Id), Is.EqualTo(3), "clean goods stay with the unit");
        }

        [Test]
        public void ConfiscateStolen_FlagsWhatItMoves()
        {
            _bag.TryAdd(_sword.Id, 1, ItemQuality.Common, StolenKey);
            var confiscator = Confiscator(100f);

            confiscator.ConfiscateStolen(UnitWithBag(), "house:1");

            Assert.That(_locker.Contents[0].Flags & ItemFlags.Confiscated,
                Is.EqualTo(ItemFlags.Confiscated));
        }

        [Test]
        public void ConfiscateStolen_WhenNothingIsStolen_ReturnsZeroAndTouchesNothing()
        {
            _bag.TryAdd(_wood.Id, 2);

            Assert.That(Confiscator(100f).ConfiscateStolen(UnitWithBag(), "house:1"), Is.EqualTo(0));
            Assert.That(_bag.Count(_wood.Id), Is.EqualTo(2));
        }

        [Test]
        public void ConfiscateStolen_WhenTheLockerCannotHoldEverything_RollsBackEveryStore()
        {
            _bag.TryAdd(_sword.Id, 1, ItemQuality.Common, StolenKey);
            _bag.TryAdd(_ring.Id, 1, ItemQuality.Common, StolenKey);
            var confiscator = Confiscator(1f);

            var moved = confiscator.ConfiscateStolen(UnitWithBag(), "house:1");

            Assert.That(moved, Is.EqualTo(0), "an all-or-nothing move reports nothing moved");
            Assert.That(_bag.Count(_sword.Id), Is.EqualTo(1), "the first sword is back in the bag");
            Assert.That(_bag.Count(_ring.Id), Is.EqualTo(1), "the ring never left the bag");
            Assert.That(_locker.Contents, Is.Empty, "the locker's first item was taken back out");
        }
    }
}
