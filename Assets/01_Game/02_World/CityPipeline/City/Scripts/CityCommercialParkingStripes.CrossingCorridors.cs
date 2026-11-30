using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Commercial carpark pedestrian crossing / ADA transfer corridor reservation and light-pole
    ///     clearance rules. Corridors are reserved BEFORE parking stalls and light poles are placed so
    ///     no bay divider, parked vehicle, or lamp post can obstruct a zebra crossing or walkway join.
    /// </summary>
    public static partial class CityCommercialParkingStripes
    {
        /// <summary>Reserved width of a pedestrian zebra / ADA transfer corridor through a carpark.</summary>
        public const float PedestrianCrossingWidthMeters = 3.2f;
        /// <summary>Minimum clearance required between a carpark light pole and any painted parking stall.</summary>
        public const float LightPoleStallClearanceMeters = 0.45f;
        /// <summary>Minimum parking frontage span before inserting a centred pedestrian crossing corridor.</summary>
        private const float MinFrontageForCrossingMeters = 16.0f;
        private const float ZebraBarWidthMeters = 0.45f;
        private const float ZebraBarPitchMeters = 0.90f;

        /// <summary>
        ///     Computes the reserved pedestrian crossing corridor linking a commercial parking zone's
        ///     storefront walkway to the opposite perimeter / park walkway, when the zone is wide enough.
        /// </summary>
        public static bool TryBuildDefaultCrossingCorridor(
            Rect parking, BlockFace carFacing, out Rect corridor)
        {
            corridor = default;
            if (parking.width < MinParkingSpanMeters || parking.height < MinParkingSpanMeters)
                return false;

            var faceNS = IsNorthSouth(carFacing);
            var frontage = faceNS ? parking.width : parking.height;
            if (frontage < MinFrontageForCrossingMeters)
                return false;

            var halfW = PedestrianCrossingWidthMeters * 0.5f;
            if (faceNS)
            {
                var cx = parking.center.x;
                corridor = Rect.MinMaxRect(cx - halfW, parking.yMin, cx + halfW, parking.yMax);
            }
            else
            {
                var cz = parking.center.y;
                corridor = Rect.MinMaxRect(parking.xMin, cz - halfW, parking.xMax, cz + halfW);
            }
            return true;
        }

        /// <summary>
        ///     Collects all default pedestrian crossing corridors for a set of commercial parking rects.
        ///     Consumed by both bay painting and <c>CityParkedCarPlacer.PlaceInCommercialCarParks</c>.
        /// </summary>
        public static void CollectReservedCrossingCorridors(
            IReadOnlyList<Rect> parkingRects, BlockFace carFacing, List<Rect> corridorsOut)
        {
            if (parkingRects == null || corridorsOut == null)
                return;

            for (var i = 0; i < parkingRects.Count; i++)
            {
                if (TryBuildDefaultCrossingCorridor(parkingRects[i], carFacing, out var corridor))
                    corridorsOut.Add(corridor);
            }
        }

        /// <summary>
        ///     Appends white zebra-crossing bar rects along a reserved pedestrian crossing corridor.
        /// </summary>
        public static void AppendCrossingZebraRects(Rect corridor, BlockFace carFacing, List<Rect> rects)
        {
            if (rects == null || corridor.width < 1f || corridor.height < 1f)
                return;

            var faceNS = IsNorthSouth(carFacing);
            var inset = 0.25f;
            var halfBar = ZebraBarWidthMeters * 0.5f;
            if (faceNS)
            {
                var minZ = corridor.yMin + 0.6f;
                var maxZ = corridor.yMax - 0.6f;
                for (var z = minZ; z <= maxZ; z += ZebraBarPitchMeters)
                    AddStripe(Rect.MinMaxRect(corridor.xMin + inset, z - halfBar, corridor.xMax - inset, z + halfBar), rects);
            }
            else
            {
                var minX = corridor.xMin + 0.6f;
                var maxX = corridor.xMax - 0.6f;
                for (var x = minX; x <= maxX; x += ZebraBarPitchMeters)
                    AddStripe(Rect.MinMaxRect(x - halfBar, corridor.yMin + inset, x + halfBar, corridor.yMax - inset), rects);
            }
        }

        /// <summary>
        ///     Returns true when <paramref name="polePosXZ"/> is at least <paramref name="minClearanceMeters"/>
        ///     (&gt;= 0.45 m) outside every painted parking stall AND outside every reserved pedestrian
        ///     crossing corridor of <paramref name="parkingRects"/>.
        /// </summary>
        public static bool IsLightPoleClearOfStallsAndCrossings(
            Vector2 polePosXZ,
            IReadOnlyList<Rect> parkingRects,
            BlockFace carFacing,
            IReadOnlyList<Rect> extraExcludedCorridors = null,
            float minClearanceMeters = LightPoleStallClearanceMeters)
        {
            if (parkingRects == null || parkingRects.Count == 0)
                return true;

            var clear = Mathf.Max(0.45f, minClearanceMeters);
            var corridors = new List<Rect>(4);
            CollectReservedCrossingCorridors(parkingRects, carFacing, corridors);
            if (extraExcludedCorridors != null)
                corridors.AddRange(extraExcludedCorridors);

            for (var c = 0; c < corridors.Count; c++)
                if (ExpandRect(corridors[c], clear).Contains(polePosXZ))
                    return false;

            var stalls = new List<ParkingStall>(64);
            for (var p = 0; p < parkingRects.Count; p++)
                AppendStallSlots(parkingRects[p], carFacing, stalls, extraExcludedCorridors);

            for (var s = 0; s < stalls.Count; s++)
            {
                var bay = BuildStallBayRect(stalls[s]);
                if (ExpandRect(bay, clear).Contains(polePosXZ))
                    return false;
            }
            return true;
        }

        private static Rect BuildStallBayRect(ParkingStall stall)
        {
            var ns = Mathf.Abs(stall.NoseXZ.y) >= Mathf.Abs(stall.NoseXZ.x);
            var halfW = (ns ? StallWidthMeters : StallDepthMeters) * 0.5f;
            var halfH = (ns ? StallDepthMeters : StallWidthMeters) * 0.5f;
            return Rect.MinMaxRect(
                stall.CenterXZ.x - halfW, stall.CenterXZ.y - halfH,
                stall.CenterXZ.x + halfW, stall.CenterXZ.y + halfH);
        }

        private static bool StallOverlapsAnyCorridor(Rect stallRect, List<Rect> corridors)
        {
            if (corridors == null || corridors.Count == 0)
                return false;

            for (var i = 0; i < corridors.Count; i++)
                if (stallRect.Overlaps(corridors[i]))
                    return true;
            return false;
        }

        private static List<Rect> ResolveExcludedCorridors(
            Rect parking, BlockFace carFacing, IReadOnlyList<Rect> extraExcludedCorridors)
        {
            var list = new List<Rect>(extraExcludedCorridors != null ? extraExcludedCorridors.Count + 1 : 1);
            if (TryBuildDefaultCrossingCorridor(parking, carFacing, out var def))
                list.Add(def);
            if (extraExcludedCorridors != null)
            {
                for (var i = 0; i < extraExcludedCorridors.Count; i++)
                    if (extraExcludedCorridors[i].Overlaps(parking))
                        list.Add(extraExcludedCorridors[i]);
            }
            return list;
        }

        private static Rect ExpandRect(Rect r, float pad) =>
            Rect.MinMaxRect(r.xMin - pad, r.yMin - pad, r.xMax + pad, r.yMax + pad);
    }
}
