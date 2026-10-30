using System;

namespace Zombera.Inventory
{
    /// <summary>One equipped instance; the slot is the numeric <see cref="EquipSlot"/> value.</summary>
    [Serializable]
    public sealed class EquippedSaveData
    {
        public int slot;
        public ItemInstanceSaveDataV2 item;
    }
}
