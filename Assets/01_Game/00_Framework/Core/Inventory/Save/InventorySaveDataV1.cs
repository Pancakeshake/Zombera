using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    /// Faithful field-name mirror of the live v1 <c>Zombera.Core.InventorySaveData</c>
    /// (<c>01_Core/Systems/SaveData/InventorySaveData.cs</c>): parallel id/qty lists, the unused
    /// weight, and the itemInstances list that wins when non-empty.
    /// </summary>
    [Serializable]
    public sealed class InventorySaveDataV1
    {
        public List<string> itemIds = new List<string>();
        public List<int> quantities = new List<int>();
        public float currentWeight;
        public List<ItemInstanceSaveDataV1> itemInstances = new List<ItemInstanceSaveDataV1>();
    }
}
