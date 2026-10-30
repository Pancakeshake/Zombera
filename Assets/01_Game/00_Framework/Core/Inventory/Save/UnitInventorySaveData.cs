using System;

namespace Zombera.Inventory
{
    /// <summary>A unit's bag plus equipped instances, keyed by the save-side unit id.</summary>
    [Serializable]
    public sealed class UnitInventorySaveData
    {
        public string unitSaveId = string.Empty;
        public ItemInstanceSaveDataV2[] bag = Array.Empty<ItemInstanceSaveDataV2>();
        public EquippedSaveData[] equipped = Array.Empty<EquippedSaveData>();
        public int activeSlot;
    }
}
