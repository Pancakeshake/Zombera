using System;

namespace Zombera.Inventory
{
    /// <summary>
    /// Faithful field-name mirror of the live v1 <c>Zombera.Core.ItemInstanceSaveData</c>
    /// (<c>01_Core/Systems/SaveData/InventorySaveData.cs</c>). The old id is a string and was
    /// written empty; <c>durability</c> was written 1f and read nowhere.
    /// </summary>
    [Serializable]
    public sealed class ItemInstanceSaveDataV1
    {
        public string instanceId = string.Empty;
        public string itemId = string.Empty;
        public int quantity;
        public float durability = 1f;
        public string customDataJson = string.Empty;
    }
}
