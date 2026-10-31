using System;
using System.Collections.Generic;
using Zombera.Crafting;

namespace Zombera.Core
{
    [Serializable]
    public sealed class CraftingQueueEntrySaveData
    {
        public string queueEntryId;
        public string recipeId;
        public int quantityRemaining;
        public int totalQuantity;
        public string crafterUnitId;
        public string stationId;
        public double startedAtGameTime;
        public float progressSeconds;
        public float perItemDurationSeconds;
        public int status; // CraftingStatus enum cast to int
    }

    /// <summary>
    ///     Crafting save block. Version 1 was the retired queue only; v2 adds the bill/ledger/book world.
    ///     <see cref="version" /> deliberately has no initializer: JsonUtility leaves an absent field at
    ///     its default, so an initializer would make an old save look current.
    /// </summary>
    [Serializable]
    public sealed class CraftingSaveData
    {
        public const int CurrentVersion = 2;

        public int version;
        public CraftingWorldState world = new();

        /// <summary>Read-only legacy shape; v2 saves leave it empty. Never written by the new path.</summary>
        public List<CraftingQueueEntrySaveData> queueEntries = new();
    }
}
