using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: unbuilt lots a street still runs through after the street clip are dropped (P12 R105).
    public static partial class CityLotFlow
    {
        public static HashSet<CityGroundLot> CrossedVacantLots(IEnumerable<CityGroundLot> lots, List<RoadPolyline> roads)
        {
            var crossed = new HashSet<CityGroundLot>();
            if (lots == null || roads == null)
                return crossed;
            foreach (var lot in lots)
                if (lot != null && lot.Building == null && lot.Use != "park" && lot.Bounds is { Length: 4 } &&
                    StillCrossed(lot, roads))
                    crossed.Add(lot);
            return crossed;
        }

        public static HashSet<(float, float, float, float)> LotBoundsKeys(IEnumerable<CityGroundLot> lots)
        {
            var keys = new HashSet<(float, float, float, float)>();
            foreach (var lot in lots)
                keys.Add((lot.Bounds[0], lot.Bounds[1], lot.Bounds[2], lot.Bounds[3]));
            return keys;
        }

        // Clips a copy the way ClipLotsToStreets will, then asks whether any street still runs through what is left.
        private static bool StillCrossed(CityGroundLot lot, List<RoadPolyline> roads)
        {
            var outline = LotOutline(lot);
            ClipLot(ref outline, lot, roads);
            var box = RoadBounds(outline);
            foreach (var road in roads)
                if (!road.isOrganicRiverBridge && road.pointsXZ != null && road.pointsXZ.Count >= 2 &&
                    box.Overlaps(RoadBounds(road.pointsXZ)) && RoadRunsThrough(outline, road.pointsXZ))
                    return true;
            return false;
        }

        private static bool RoadRunsThrough(List<Vector2> outline, List<Vector2> points)
        {
            for (var i = 1; i < points.Count; i++)
                if (RunsThrough(outline, points[i - 1], points[i]))
                    return true;
            return false;
        }
    }
}
