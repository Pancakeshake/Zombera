// Versioned player-home + door block. Version 1 had only playerHomeKey; a v1 save deserialises with an empty door
// list, so every door loads closed. Version 3 adds barricades; a v2 save has no barricade list, so nothing is
// barricaded. Doors and barricades are keyed by the house's stable key, like ownership, so they survive streaming
// and re-registration.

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
        public const int CurrentVersion = 3;

        public int version = CurrentVersion;
        public string playerHomeKey = string.Empty;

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
