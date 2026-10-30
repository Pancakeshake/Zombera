// Candidate index encoding for one interaction TargetIndex: parked/owned entries stay >= 0, traffic packs below -1.
namespace Zombera.Driving
{
    /// <summary>
    ///     One <c>int</c> carries either a parked/owned index (&gt;= 0) or a traffic car id encoded as
    ///     <c>-2 - carId</c>, so <c>-1</c> keeps meaning "none" and a traffic id can never collide with a parked
    ///     index. Pure and Unity-free so the offline Driving tests can prove the round trip.
    /// </summary>
    public static class VehicleCandidateIndex
    {
        private const int TrafficBase = -2;

        /// <summary>Packs a traffic car id; 0 becomes -2, 1 becomes -3, and so on.</summary>
        public static int EncodeTraffic(int carId)
        {
            return TrafficBase - carId;
        }

        /// <summary>True for an encoded traffic id; false for -1 and every parked/owned index.</summary>
        public static bool IsTraffic(int targetIndex)
        {
            return targetIndex <= TrafficBase;
        }

        /// <summary>Unpacks a traffic car id produced by <see cref="EncodeTraffic" />.</summary>
        public static int DecodeTraffic(int targetIndex)
        {
            return TrafficBase - targetIndex;
        }
    }
}
