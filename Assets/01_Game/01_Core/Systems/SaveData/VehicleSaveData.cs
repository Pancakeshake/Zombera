// Saved-car payload: every car the player has entered, plus entries kept unresolved from an earlier load.
using System;
using System.Collections.Generic;

namespace Zombera.Core
{
    /// <summary>One serializable saved car. Public fields only, no properties, so JsonUtility round-trips it.</summary>
    [Serializable]
    public sealed class VehicleSaveEntry
    {
        /// <summary>The world the car was captured in; 0 means unknown and applies anywhere.</summary>
        public int worldSeed;
        public string kind = "Parked";
        public string sourceName = string.Empty;
        public float homeX;
        public float homeZ;
        public string modelKey = string.Empty;
        public float x;
        public float y;
        public float z;
        public float yaw;
        public float health;
        public int armourLevel;
        public bool wasSeated;
    }

    /// <summary>The vehicle payload on <see cref="GameSaveData"/>; a missing field in an old save reads as no data.</summary>
    [Serializable]
    public sealed class VehicleSaveData
    {
        public int worldSeed;
        public bool hasData;
        public List<VehicleSaveEntry> vehicles = new();
        public List<VehicleSaveEntry> unresolved = new();
    }
}
