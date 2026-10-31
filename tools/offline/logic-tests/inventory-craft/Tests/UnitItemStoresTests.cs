using System;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The unit-to-bag resolver. Its contract is deliberate: a unit with no inventory throws rather
    ///     than returning a detached store that would silently swallow every transfer.
    /// </summary>
    [TestFixture]
    public sealed class UnitItemStoresTests
    {
        private ItemContainer _bag;
        private UnitInventory _inventory;

        [SetUp]
        public void SetUp()
        {
            var catalog = Support.Catalog(Support.CoreDef("wood"));
            _bag = Support.Container("unit:1", ItemOwner.None, catalog);
            _inventory = new UnitInventory { Bag = _bag };
        }

        [Test]
        public void For_NullUnit_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => UnitItemStores.For(null));
        }

        [Test]
        public void For_UnitWithoutInventory_ThrowsAndNamesTheUnit()
        {
            var unit = new Unit { UnitId = "u1", name = "Bob" };

            var error = Assert.Throws<InvalidOperationException>(() => UnitItemStores.For(unit));

            Assert.That(error.Message, Does.Contain("Bob"),
                "the throw must identify which unit is missing its inventory");
        }

        [Test]
        public void For_ValidUnit_ReturnsItsBag()
        {
            var unit = new Unit { UnitId = "u1", Inventory = _inventory };

            Assert.That(UnitItemStores.For(unit), Is.SameAs(_bag));
        }

        [Test]
        public void TryGet_NullUnit_IsFalseWithNoBag()
        {
            Assert.That(UnitItemStores.TryGet(null, out var bag), Is.False);
            Assert.That(bag, Is.Null);
        }

        [Test]
        public void TryGet_UnitWithoutInventory_IsFalseWithNoBag()
        {
            var unit = new Unit { UnitId = "u1" };

            Assert.That(UnitItemStores.TryGet(unit, out var bag), Is.False);
            Assert.That(bag, Is.Null);
        }

        [Test]
        public void TryGet_ValidUnit_IsTrueWithItsBag()
        {
            var unit = new Unit { UnitId = "u1", Inventory = _inventory };

            Assert.That(UnitItemStores.TryGet(unit, out var bag), Is.True);
            Assert.That(bag, Is.SameAs(_bag));
        }
    }
}
