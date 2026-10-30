using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    ///     JsonUtility DTOs for the one authored loot source. FIELD NAMES ARE THE JSON KEYS on purpose:
    ///     Unity's <see cref="UnityEngine.JsonUtility" /> is case-sensitive and matches field names
    ///     exactly, so renaming these to PascalCase would require rewriting both JSON files and the
    ///     offline lab's DTOs. They are data carriers only; no behaviour lives here.
    /// </summary>
    [Serializable]
    internal sealed class LootKindFileDto
    {
        public LootKindDto[] kinds;
    }

    [Serializable]
    internal sealed class LootKindDto
    {
        public string kind;
        public float volumeL;
        public float baseSearchSeconds;
        public float noiseRadiusM;
        public string defaultLootTable;
        public string[] filterTags;
    }

    [Serializable]
    internal sealed class LootTableFileDto
    {
        public LootModifierDto[] stageModifiers;
        public LootTableDto[] tables;
    }

    [Serializable]
    internal sealed class LootTableDto
    {
        public string id;
        public string kind;
        public string roomType;
        public string archetypeKey;
        public int rolls = 1;
        public int version = 1;
        public LootEntryDto[] entries;
        public LootModifierDto[] modifiers;
    }

    [Serializable]
    internal sealed class LootEntryDto
    {
        public string defId;
        public string tag;
        public int weight = 1;
        public int minQty = 1;
        public int maxQty = 1;
        public float chance = 1f;
        public string minQuality;
        public string maxQuality;
    }

    [Serializable]
    internal sealed class LootModifierDto
    {
        public string stage;
        public string category;
        public string tag;
        public float quantity = 1f;
        public float chance = 1f;
        public int qualityShift;
    }

    /// <summary>What the last load did about loot entries the real item catalog does not know.</summary>
    public readonly struct LootDataLoadReport
    {
        private readonly string[] _firstDroppedIds;

        public LootDataLoadReport(int droppedEntries, string[] firstDroppedIds)
        {
            DroppedEntries = droppedEntries;
            _firstDroppedIds = firstDroppedIds ?? Array.Empty<string>();
        }

        /// <summary>Number of dropped entry rows, counting an id that appears in several tables.</summary>
        public int DroppedEntries { get; }

        /// <summary>The first ten distinct unknown ids, in first-seen order.</summary>
        public IReadOnlyList<string> FirstDroppedIds { get { return _firstDroppedIds; } }
    }
}
