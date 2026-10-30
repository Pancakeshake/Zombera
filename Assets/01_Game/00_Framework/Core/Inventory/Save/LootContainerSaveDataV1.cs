using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    /// Faithful field-name mirror of the live v1 <c>Zombera.Core.LootContainerSaveData</c>
    /// (<c>01_Core/Systems/SaveData/EntitySaveData.cs</c>): <c>lootGenerated</c> plus parallel
    /// item/qty lists and a Vector3-shaped position.
    /// </summary>
    [Serializable]
    public sealed class LootContainerSaveDataV1
    {
        public string containerId = string.Empty;
        public V1Position position = new V1Position();
        public bool lootGenerated;
        public List<string> itemIds = new List<string>();
        public List<int> quantities = new List<int>();
    }
}
