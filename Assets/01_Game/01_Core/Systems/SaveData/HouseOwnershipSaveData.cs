// Versioned player-home + door block. Version 1 had only playerHomeKey; a v1 save deserialises with an empty door
// list, so every door loads closed. Version 3 adds barricades; a v2 save has no barricade list, so nothing is
// barricaded. Version 4 marks a block that a load-time key migration has remapped (migratedFrom/migratedAt) and is
// what makes the pre-migration .bak mandatory before its first write. Doors and barricades are keyed by the house's
// stable key, like ownership, so they survive streaming and re-registration.

using System;
using System.Collections.Generic;

namespace Zombera.Core
{
    [Serializable]
    public sealed class HouseDoorSaveEntry
    {
        public string houseKey = string.Empty;
        public int doorIndex;
        public bool open;
    }

    [Serializable]
    public sealed class HouseOwnershipSaveData
    {
        public const int CurrentVersion = 4;

        public int version = CurrentVersion;
        public string playerHomeKey = string.Empty;

        /// <summary>The old key a migrated home was remapped from; empty for a save that never needed a remap.</summary>
        public string migratedFrom = string.Empty;

        /// <summary>UTC ISO timestamp of that one-way remap; empty when <see cref="migratedFrom"/> is empty.</summary>
        public string migratedAt = string.Empty;

        /// <summary>Only opened doors are written; absence means closed.</summary>
        public List<HouseDoorSaveEntry> doors = new();

        /// <summary>Only barricaded doors are written; absence means not barricaded. Added in v3.</summary>
        public List<HouseDoorSaveEntry> barricades = new();

        public bool TryGetPlayerHomeKey(out string key)
        {
            key = playerHomeKey ?? string.Empty;
            return key.Length > 0;
        }

        /// <summary>True for a save written before doors existed; such a save loads all doors closed.</summary>
        public bool IsLegacyWithoutDoors => version < 2;

        /// <summary>True for a v2 save; it has no barricades, so every door loads un-barricaded.</summary>
        public bool IsLegacyWithoutBarricades => version < 3;
    }
}
