using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    /// <summary>A unit's bag limit is its total limit minus equipped weight, as in UnitInventory.</summary>
    public sealed class UnitEquipmentCarryLimitTests
    {
        private const float MarginKg = 0.01f;

        private float _totalLimitKg;
        private ItemCatalog _catalog;
        private UnitEquipment _equipment;
        private ItemContainer _bag;

        [SetUp]
        public void SetUp()
        {
            _totalLimitKg = 100f;
            _catalog = InventoryFixtures.BuildCatalog();
            _equipment = new UnitEquipment(1, _catalog);
            _bag = InventoryFixtures.NewWeightBag(
                "unit",
                ItemOwner.Player,
                () => _totalLimitKg - _equipment.TotalWeightKg(_catalog),
                new ItemInstanceIdAllocator(),
                _catalog);
            InventoryFixtures.Add(_bag, InventoryFixtures.Sword, 1);
            InventoryFixtures.Add(_bag, InventoryFixtures.Knife, 1);
            Assert.AreEqual(EquipResult.Ok, _equipment.Equip(
                EquipSlot.Primary,
                InventoryFixtures.Single(_bag, InventoryFixtures.Sword),
                _bag));
        }

        [Test]
        public void Unequip_AtTheLimit_Succeeds_BecauseTotalCarriedIsUnchanged()
        {
            _totalLimitKg = Carried() + MarginKg;

            Assert.AreEqual(EquipResult.Ok, _equipment.Unequip(EquipSlot.Primary, _bag));
            Assert.AreEqual(0, _equipment.Count);
            Assert.AreEqual(1, _bag.Count(InventoryFixtures.Sword));
        }

        [Test]
        public void Swap_AtTheLimit_Succeeds()
        {
            _totalLimitKg = Carried() + MarginKg;
            var carried = Carried();

            Assert.AreEqual(EquipResult.Ok, _equipment.Unequip(EquipSlot.Primary, _bag));
            Assert.AreEqual(EquipResult.Ok, _equipment.Equip(
                EquipSlot.Melee,
                InventoryFixtures.Single(_bag, InventoryFixtures.Knife),
                _bag));
            Assert.AreEqual(carried, Carried(), 0.001f);
        }

        [Test]
        public void Unequip_ReallyOverTheLimit_IsRejected_AndLeavesEverythingInPlace()
        {
            _equipment.TryGet(EquipSlot.Primary, out var sword);
            var unequipped = 0;
            _equipment.OnUnequipped += (_, __) => unequipped++;
            _totalLimitKg = _bag.UsedWeightKg + MarginKg;

            Assert.AreEqual(EquipResult.BagRejected, _equipment.Unequip(EquipSlot.Primary, _bag));
            Assert.IsTrue(_equipment.TryGet(EquipSlot.Primary, out var held));
            Assert.AreSame(sword, held);
            Assert.AreEqual(0, _bag.Count(InventoryFixtures.Sword));
            Assert.AreEqual(0, unequipped);
        }

        private float Carried()
        {
            return _bag.UsedWeightKg + _equipment.TotalWeightKg(_catalog);
        }
    }
}
