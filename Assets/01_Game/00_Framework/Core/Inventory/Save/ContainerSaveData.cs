using System;

namespace Zombera.Inventory
{
    /// <summary>
    /// One touched container in full. Untouched containers are absent from the document, so a
    /// present entry means "touched": its generation record and complete contents are written even
    /// when the content array is empty (a touched-empty container must never regenerate).
    /// </summary>
    [Serializable]
    public sealed class ContainerSaveData
    {
        public string containerId = string.Empty;
        public int kind;
        public int ownerKind;
        public string ownerKey = string.Empty;
        public int ownerPersonId;
        public float x;
        public float y;
        public float z;
        public int baseId;
        public bool hasGeneration;
        public ulong generationSeed;
        public int generationStage;
        public int generationWealthTier;
        public string generationTableId = string.Empty;
        public int generationTableVersion;
        public ItemInstanceSaveDataV2[] items = Array.Empty<ItemInstanceSaveDataV2>();
    }
}
