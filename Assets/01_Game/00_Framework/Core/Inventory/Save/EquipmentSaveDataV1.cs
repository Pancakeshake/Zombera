using System;

namespace Zombera.Inventory
{
    /// <summary>
    /// Faithful field-name mirror of the live v1 <c>Zombera.Core.EquipmentSaveData</c>
    /// (<c>01_Core/Systems/SaveData/PlayerSaveData.cs</c>). <c>slot</c> is the old
    /// <c>EquipmentSlot</c> int and <c>itemInstanceId</c> was written empty.
    /// </summary>
    [Serializable]
    public sealed class EquipmentSaveDataV1
    {
        public int slot;
        public string itemInstanceId = string.Empty;
        public string itemId = string.Empty;
    }
}
