using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Saved shelters retain their original travel timetable without inventing physical bus bays.
    public sealed partial class RegionalBusService
    {
        internal static RegionalBusService RestoreLegacy(ulong from, ulong to, List<Vector2> path,
            List<int> roads, List<int> segmentRoads, float distance)
        {
            var reverse = new List<Vector2>(path);
            reverse.Reverse();
            var reverseRoads = new List<int>(segmentRoads);
            reverseRoads.Reverse();
            return new RegionalBusService(from, to,
                new VehiclePath(new[] { path[0] }, path, segmentRoads, new[] { path[^1] }),
                new VehiclePath(new[] { reverse[0] }, reverse, reverseRoads, new[] { reverse[^1] }),
                roads, distance, urban: false, physical: false);
        }
    }
}
