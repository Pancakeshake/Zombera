// HouseIdentityData.cs — Pure identity fields read by HouseOwnershipStore.BuildStableKey without pulling
// UnityEngine Quaternion/Bounds/HousePlanData into Zombera.Sim.

using System;

namespace Zombera.Interiors
{
    [Serializable]
    public readonly struct HouseIdentityData
    {
        public readonly bool HasHouse;
        public readonly string LotId;
        public readonly int Slot;
        public readonly string AreaId;
        public readonly int AreaOrdinal;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly string ArchetypeKey;

        public HouseIdentityData(
            string lotId,
            int slot,
            string areaId,
            int areaOrdinal,
            float x,
            float y,
            float z,
            string archetypeKey)
        {
            HasHouse = true;
            LotId = lotId;
            Slot = slot;
            AreaId = areaId;
            AreaOrdinal = areaOrdinal;
            X = x;
            Y = y;
            Z = z;
            ArchetypeKey = archetypeKey;
        }
    }
}
