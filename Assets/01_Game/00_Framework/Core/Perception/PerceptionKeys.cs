// Stable 64-bit keys for unit / person / house ids used by the witness ledger.
//
// One packing for every kind, so the three kinds can never collide: the high 32 bits are the kind, the low 32 the id.
// Keys are compare-and-store values only; the ledger never parses one back.
namespace Zombera.Perception
{
    public static class PerceptionKeys
    {
        private const long UnitKind = 0L;
        private const long PersonKind = 1L;
        private const long HouseKind = 2L;
        private const long VehicleKind = 3L;

        public static long Unit(int id) => Key(UnitKind, id);

        public static long Person(int personId) => Key(PersonKind, personId);

        /// <summary>Key of a registered house, for property crimes (burglary / trespass / vandalism).</summary>
        public static long House(int houseId) => Key(HouseKind, houseId);

        /// <summary>Key of a vehicle (the host's stable VehicleKey), the victim of a vehicle theft.</summary>
        public static long Vehicle(int vehicleKey) => Key(VehicleKind, vehicleKey);

        private static long Key(long kind, int id) => (kind << 32) | (uint)id;
    }
}
