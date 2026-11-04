// C4 station choice: the nearest registered station of a recipe's type whose tier meets its minimum
// (PLAN.md section 8, C5 will replace this with a picker). Pure; the caller owns the NonAlloc buffer.
using System.Numerics;

namespace Zombera.Crafting
{
    public static class StationPicker
    {
        /// <summary>Stations a single pick may inspect in radius order; the nearest qualifying one wins.</summary>
        public const int DefaultBufferSize = 16;

        /// <summary>
        ///     Fills <paramref name="buffer"/> with in-radius stations of <paramref name="typeId"/> and returns
        ///     the nearest whose tier is at least <paramref name="minTier"/>. False when none qualifies.
        /// </summary>
        public static bool TryFindNearest(
            StationRegistry registry,
            Vector3 position,
            float radius,
            string typeId,
            int minTier,
            StationInfo[] buffer,
            out StationInfo station)
        {
            station = default;
            if (registry == null || buffer == null || buffer.Length == 0)
            {
                return false;
            }

            var count = registry.FindStationsNear(position, radius, typeId, buffer);
            for (var i = 0; i < count; i++)
            {
                if (buffer[i].Tier < minTier)
                {
                    continue;
                }

                station = buffer[i];
                return true;
            }

            return false;
        }
    }
}
