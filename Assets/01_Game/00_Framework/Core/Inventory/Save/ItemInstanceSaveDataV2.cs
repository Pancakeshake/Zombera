using System;

namespace Zombera.Inventory
{
    /// <summary>JsonUtility-compatible snapshot of one <see cref="ItemInstance"/> (fields only).</summary>
    [Serializable]
    public sealed class ItemInstanceSaveDataV2
    {
        public long id;
        public string defId = string.Empty;
        public int qty;
        public byte quality;
        public float condition;
        public float maxCondition;
        public int loadedRounds;
        public long stolenFrom;
        public int flags;
    }
}
