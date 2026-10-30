using System;

namespace Zombera.Inventory
{
    /// <summary>One unit to capture: its save id, bag and equipment.</summary>
    public sealed class InventorySaveSource
    {
        public InventorySaveSource(string unitSaveId, ItemContainer bag, UnitEquipment equipment)
        {
            UnitSaveId = unitSaveId ?? string.Empty;
            Bag = bag;
            Equipment = equipment;
        }

        public string UnitSaveId { get; }
        public ItemContainer Bag { get; }
        public UnitEquipment Equipment { get; }
    }
}
