// Minimal shim for the real HouseInstance (Assets/01_Game/00_Framework/Core/Interiors/HouseInstance.cs).
// HouseOwnershipStore.BuildStableKey is the only member that touches HouseInstance, and it reads only Position
// (x/y/z) and ArchetypeKey. Linking the real 488-line, Unity-heavy class would drag in HousePlanData, colliders
// and bounds the ownership rules never touch - and a UnityEngine reference the rest of this pure project does
// not need. This file exists only in the offline harness and is never compiled into Unity; the tests do not
// exercise BuildStableKey, only the pending-key restore path.

namespace Zombera.Interiors
{
    public struct HouseSpawnPositionShim
    {
        public float x;
        public float y;
        public float z;
    }

    public sealed class HouseInstance
    {
        public HouseSpawnPositionShim Position;
        public string ArchetypeKey;
        public string LotId;
        public int Slot;
        public string AreaId;
        public int AreaOrdinal = -1;
    }
}
