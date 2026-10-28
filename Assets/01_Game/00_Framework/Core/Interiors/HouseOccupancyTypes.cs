// Occupancy vocabulary: which kind of occupant a house holds, and the immutable event raised when that changes.
// Pure data only, so the occupancy tracker can be driven and asserted offline.

namespace Zombera.Interiors
{
    public enum HouseOccupantKind : byte
    {
        Squad,
        Civilian,
        Zombie,
    }

    public readonly struct HouseOccupancyEvent
    {
        public readonly int OccupantId;
        public readonly HouseOccupantKind Kind;
        public readonly int HouseId;
        public readonly int Storey;
        public readonly bool Entered;

        public HouseOccupancyEvent(int occupantId, HouseOccupantKind kind, int houseId, int storey, bool entered)
        {
            OccupantId = occupantId;
            Kind = kind;
            HouseId = houseId;
            Storey = storey;
            Entered = entered;
        }
    }
}
