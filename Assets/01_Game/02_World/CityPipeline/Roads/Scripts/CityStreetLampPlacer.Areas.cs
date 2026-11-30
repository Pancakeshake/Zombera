using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Named-area-driven street lamp placement for the city hub. Walks each
    ///     district block's street-facing outline edges and places lamps at a fixed
    ///     offset outside the block boundary — on the footpath between the block and
    ///     the road — so placement never depends on road widths or centerlines.
    ///     Mirrors <see cref="CityPowerLinePlacer"/>: grid-aligned spacing slots along
    ///     the street axis plus a defensive road-surface clearance check.
    /// </summary>
    public static partial class CityStreetLampPlacer
    {
        private const float AxisAlignedEdgeEpsilonMeters = 0.05f;
        private const float MinEdgeRunMeters = 2f;
        private const float DefaultRoadGuardMeters = 4f;

        /// <summary>One candidate lamp slot, before the prefab is instantiated.</summary>
        internal readonly struct LampSlot
        {
            internal readonly Vector2 Position;
            internal readonly float YawDeg;
            internal readonly bool PassedGuard;
            internal readonly int EdgeIndex;

            internal readonly RoadClass Road;

            internal LampSlot(Vector2 position, float yawDeg, bool passedGuard, int edgeIndex, RoadClass road = RoadClass.Local)
            {
                Road = road;
                Position = position;
                YawDeg = yawDeg;
                PassedGuard = passedGuard;
                EdgeIndex = edgeIndex;
            }
        }

        /// <summary>
        ///     Places street lamps around every named area in <paramref name="areasRoot"/>.
        ///     Each axis-aligned street-facing outline edge contributes one lamp line
        ///     (offset outward toward the road), so every street receives lamps on
        ///     both sides from its two neighbouring blocks.
        /// </summary>
        /// <returns>Total number of lamp instances created.</returns>
        public static int PlaceStreetLampsForAreas(
            Transform parent,
            Transform areasRoot,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            GameObject lampPrefab,
            Func<Vector2, float> resolveHeight,
            StreetPlacementGrid placementGrid = null)
        {
            if (parent == null || areasRoot == null || settings == null || resolveHeight == null)
                return 0;
            if (!settings.spawnStreetLamps || lampPrefab == null)
                return 0;

            var roadIndex = RoadSegmentGridIndex.Build(roads, Mathf.Max(0f, settings.kerbWidthMeters));
            var lampIndex = 0;
            var placed = 0;

            for (var a = 0; a < areasRoot.childCount; a++)
            {
                var marker = areasRoot.GetChild(a).GetComponent<CityNamedAreaMarker>();
                if (marker == null)
                    continue;

                var outline = marker.GetHubShiftedOutlineXZ();
                if (outline == null || outline.Count < 4)
                    continue;

                var slots = PlanAreaLamps(outline, roads, settings, roadIndex, placementGrid);
                IReadOnlyList<Rect> commParking = null;
                var commFacing = BlockFace.South;
                var hasCommercialParking = marker.DistrictType == CityDistrictType.Commercial &&
                    TryCollectCommercialParkingZones(areasRoot.GetChild(a), out commParking, out commFacing);
                for (var s = 0; s < slots.Count; s++)
                {
                    var pos = slots[s].Position;
                    if (hasCommercialParking &&
                        !CityCommercialParkingStripes.IsLightPoleClearOfStallsAndCrossings(pos, commParking, commFacing))
                        continue;

                    var world = new Vector3(pos.x, resolveHeight(pos), pos.y);
                    var rotation = Quaternion.Euler(0f, slots[s].YawDeg, 0f);
                    var instance = UnityEngine.Object.Instantiate(lampPrefab, world, rotation, parent);
                    instance.name = $"Lamp_A{marker.AreaId}_e{slots[s].EdgeIndex}_{lampIndex++}";
                    CityGeneratedUndo.RegisterChild(instance, "Place Street Lamp");
                    placed++;
                }
            }

            return placed;
        }

        private static bool TryCollectCommercialParkingZones(
            Transform area, out IReadOnlyList<Rect> parkingRects, out BlockFace carFacing)
        {
            parkingRects = null;
            carFacing = BlockFace.South;
            var lotsRoot = area.Find(CityPrefabResidentialLotBuilder.DistrictLotsContainerName)
                ?? area.Find("ResidentialLots");
            if (lotsRoot == null)
                return false;

            var blockLayout = lotsRoot.GetComponent<CityCommercialBlockLayout>();
            if (blockLayout == null || blockLayout.ParkingZones == null || blockLayout.ParkingZones.Count == 0)
                return false;

            parkingRects = blockLayout.ParkingZones;
            carFacing = blockLayout.ParkingCarFacing;
            return true;
        }

        /// <summary>
        ///     The pure per-area decision: every candidate slot that passes the road guard and, when a
        ///     placement grid is supplied, reserves its lamp footprint on the sidewalk layer.
        /// </summary>
        internal static List<LampSlot> PlanAreaLamps(
            IReadOnlyList<Vector2> outline,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            RoadSegmentGridIndex roadIndex,
            StreetPlacementGrid placementGrid)
        {
            var accepted = new List<LampSlot>();
            if (outline == null || outline.Count < 4 || settings == null)
                return accepted;

            var spacing = Mathf.Max(1f, settings.streetLampSpacingMeters);
            var offsetMeters = Mathf.Max(0.1f, settings.streetLampNamedAreaOffsetMeters);
            var cornerSetback = Mathf.Max(0f, settings.markerSnapDistanceMeters);
            var kerbWidth = Mathf.Max(0f, settings.kerbWidthMeters);
            var slots = ComputeAreaLampSlots(outline, roads, offsetMeters, cornerSetback, spacing,
                kerbWidth, roadIndex, placementGrid);
            for (var s = 0; s < slots.Count; s++)
            {
                if (!slots[s].PassedGuard)
                    continue;
                if (placementGrid != null &&
                    !StreetPlacementRules.Reserve(placementGrid, slots[s].Position,
                        StreetPlacementRules.LampRadiusMeters))
                    continue;
                accepted.Add(slots[s]);
            }

            return accepted;
        }

        /// <summary>
        ///     Every candidate lamp slot on one outline. Rejected slots are returned with
        ///     <see cref="LampSlot.PassedGuard"/> false so a check can measure both the guard's
        ///     decisions and the placed set. Lamps face outward: local +X is the outward normal for
        ///     either outline winding (the previous yaw from the edge direction only did that for
        ///     clockwise outlines).
        /// </summary>
        internal static List<LampSlot> ComputeAreaLampSlots(
            IReadOnlyList<Vector2> outline,
            IReadOnlyList<RoadPolyline> roads,
            float offsetMeters,
            float cornerSetback,
            float spacing,
            float kerbWidth)
        {
            return ComputeAreaLampSlots(
                outline, roads, offsetMeters, cornerSetback, spacing, kerbWidth, null);
        }

        /// <summary>As above, with the once-per-call road index; a null index keeps the linear scan.</summary>
        internal static List<LampSlot> ComputeAreaLampSlots(
            IReadOnlyList<Vector2> outline,
            IReadOnlyList<RoadPolyline> roads,
            float offsetMeters,
            float cornerSetback,
            float spacing,
            float kerbWidth,
            RoadSegmentGridIndex roadIndex)
        {
            return ComputeAreaLampSlots(outline, roads, offsetMeters, cornerSetback, spacing, kerbWidth,
                roadIndex, null);
        }

        /// <summary>
        ///     As above, with the layered placement grid: a slot must stand on the SIDEWALK layer,
        ///     clear of a junction mouth and of every earlier item's occupancy. A null grid keeps the
        ///     P8 road-edge guard, so overlays built without a grid are unchanged.
        /// </summary>
        internal static List<LampSlot> ComputeAreaLampSlots(
            IReadOnlyList<Vector2> outline,
            IReadOnlyList<RoadPolyline> roads,
            float offsetMeters,
            float cornerSetback,
            float spacing,
            float kerbWidth,
            RoadSegmentGridIndex roadIndex,
            StreetPlacementGrid placementGrid)
        {
            var slots = new List<LampSlot>();
            if (outline == null || outline.Count < 4)
                return slots;

            var centroid = ComputeCentroid(outline);
            for (var e = 0; e < outline.Count; e++)
            {
                var edgeStart = outline[e];
                var edgeEnd = outline[(e + 1) % outline.Count];
                if (!IsAxisAlignedEdge(edgeStart, edgeEnd))
                    continue;

                PlaceEdgeSlots(edgeStart, edgeEnd, centroid, offsetMeters, cornerSetback,
                    spacing, kerbWidth, roads, roadIndex, placementGrid, e, slots);
            }

            return slots;
        }

        private static void PlaceEdgeSlots(
            Vector2 edgeStart,
            Vector2 edgeEnd,
            Vector2 centroid,
            float offsetMeters,
            float cornerSetback,
            float spacing,
            float kerbWidth,
            IReadOnlyList<RoadPolyline> roads,
            RoadSegmentGridIndex roadIndex,
            StreetPlacementGrid placementGrid,
            int edgeIndex,
            List<LampSlot> slots)
        {
            var dir = edgeEnd - edgeStart;
            var edgeLen = dir.magnitude;
            if (edgeLen < MinEdgeRunMeters)
                return;

            dir /= edgeLen;
            var outward = -ResolveInwardNormal(edgeStart, edgeEnd, centroid);

            // Trim both ends so lamps stay clear of junction crossing surfaces.
            var setback = Mathf.Min(cornerSetback, edgeLen * 0.45f);
            var segMinXZ = edgeStart + dir * setback;
            var segMaxXZ = edgeEnd - dir * setback;

            var isHorizontal = Mathf.Abs(dir.x) > Mathf.Abs(dir.y);
            var deepCoord = isHorizontal
                ? segMinXZ.y + outward.y * offsetMeters
                : segMinXZ.x + outward.x * offsetMeters;
            var alongMin = isHorizontal ? segMinXZ.x : segMinXZ.y;
            var alongMax = isHorizontal ? segMaxXZ.x : segMaxXZ.y;
            if (alongMax < alongMin)
                (alongMin, alongMax) = (alongMax, alongMin);

            // +X = outward in world XZ: yaw maps local +X to (cos yaw, -sin yaw).
            var yaw = Mathf.Atan2(-outward.y, outward.x) * Mathf.Rad2Deg;

            // Grid-aligned slots (multiples of the spacing along the world axis) so
            // lamps on neighbouring blocks line up into one uniform street run.
            var road = FacingRoadClass((edgeStart + edgeEnd) * 0.5f + outward * (offsetMeters + 4f), roads);
            var step = road == RoadClass.Local ? spacing * LocalSpacingFactor : spacing;
            var first = Mathf.Ceil(alongMin / step) * step;
            for (var t = first; t <= alongMax + 0.01f; t += step)
            {
                var pos = isHorizontal
                    ? new Vector2(t, deepCoord)
                    : new Vector2(deepCoord, t);

                // Cell query: the lamp's centre must sit on the SIDEWALK layer, clear of a junction
                // mouth, a door path and every item placed earlier. The centre cell is the test, not
                // a 0.35 m disc: on a 0.5 m grid the disc also samples the lot cell behind the lamp,
                // which rejected 20 of 124 lamps that stand wholly on the footpath. The refill grid
                // knows all of them at once; without it the P8 per-road edge guard runs.
                var passed = placementGrid != null
                    ? StreetPlacementRules.AllowsCell(placementGrid, pos,
                        StreetLayer.Sidewalk, StreetLayer.None, StreetPlacementRules.BlockedStreetFlags)
                    : !TooCloseToRoadEdge(pos, roads, roadIndex, kerbWidth);
                slots.Add(new LampSlot(pos, yaw, passed, edgeIndex, road));
            }
        }

        private static bool IsAxisAlignedEdge(Vector2 a, Vector2 b)
        {
            return Mathf.Abs(a.x - b.x) < AxisAlignedEdgeEpsilonMeters
                   || Mathf.Abs(a.y - b.y) < AxisAlignedEdgeEpsilonMeters;
        }

        private static Vector2 ResolveInwardNormal(Vector2 edgeStart, Vector2 edgeEnd, Vector2 centroid)
        {
            var tangent = (edgeEnd - edgeStart).normalized;
            if (tangent.sqrMagnitude < 0.0001f)
                return Vector2.up;

            var left = new Vector2(-tangent.y, tangent.x);
            var right = new Vector2(tangent.y, -tangent.x);
            var mid = (edgeStart + edgeEnd) * 0.5f;
            var toCentroid = centroid - mid;
            if (toCentroid.sqrMagnitude < 0.0001f)
                return left;

            return Vector2.Dot(left, toCentroid) >= Vector2.Dot(right, toCentroid) ? left : right;
        }

        private static Vector2 ComputeCentroid(IReadOnlyList<Vector2> outline)
        {
            var sum = Vector2.zero;
            for (var i = 0; i < outline.Count; i++)
                sum += outline[i];

            return sum / outline.Count;
        }

        /// <summary>Guard for one road: its own half width plus the kerb; 4 m when the width is unknown.</summary>
        private static float ResolveRoadGuardMeters(RoadPolyline road, float kerbWidth)
        {
            if (road == null || road.widthMeters <= 0.5f)
                return DefaultRoadGuardMeters;
            return road.widthMeters * 0.5f + Mathf.Max(0f, kerbWidth);
        }

        /// <summary>
        ///     Guard query. An index built for the same roads and kerb answers the identical exact
        ///     predicate while visiting only the segments that can be within range; without one the
        ///     original linear scan runs.
        /// </summary>
        private static bool TooCloseToRoadEdge(
            Vector2 point,
            IReadOnlyList<RoadPolyline> roads,
            RoadSegmentGridIndex roadIndex,
            float kerbWidth)
        {
            return roadIndex != null
                ? roadIndex.TooClose(point)
                : TooCloseToRoadEdge(point, roads, kerbWidth);
        }

        private static bool TooCloseToRoadEdge(
            Vector2 point,
            IReadOnlyList<RoadPolyline> roads,
            float kerbWidth)
        {
            if (roads == null || roads.Count == 0)
                return false;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var minDist = ResolveRoadGuardMeters(road, kerbWidth);
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var a = road.pointsXZ[i - 1];
                    var b = road.pointsXZ[i];
                    var ab = b - a;
                    var t = Vector2.Dot(point - a, ab) / Mathf.Max(0.0001f, Vector2.Dot(ab, ab));
                    t = Mathf.Clamp01(t);
                    if (Vector2.Distance(point, a + t * ab) < minDist)
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     Pre-existing fixed-clearance road test, kept unchanged: the part-A lamp mirror and the perf
        ///     kernel bind this exact signature to transcribe the baseline guard.
        /// </summary>
        private static bool TooCloseToAnyRoad(
            Vector2 point,
            IReadOnlyList<RoadPolyline> roads,
            float minDist)
        {
            if (roads == null || roads.Count == 0)
                return false;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var a = road.pointsXZ[i - 1];
                    var b = road.pointsXZ[i];
                    var ab = b - a;
                    var t = Vector2.Dot(point - a, ab) / Mathf.Max(0.0001f, Vector2.Dot(ab, ab));
                    t = Mathf.Clamp01(t);
                    if (Vector2.Distance(point, a + t * ab) < minDist)
                        return true;
                }
            }

            return false;
        }
    }
}
