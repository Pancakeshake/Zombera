using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Every block with lots is bounded: a side the trim or a water drop left without a street gets
    // one at the design setback, in the margin the trim opened, joined at both ends to the grid.
    public static partial class CityLotFlow
    {
        private const float SideStreetOffsetMeters = 8f;
        private const float SideStreetCoverMeters = 14f;
        private const float ShoreStreetCoverMeters = 45f;
        private const float SideStreetReachMeters = 120f;
        private const float SideStreetShoreGuardMeters = 150f;
        private const int SideStreetIdBase = 930000;
        private const float IndustrialSideStreetMinMeters = 60f;
        private const int SideStreetJoinIdBase = 910000;

        public static void AddBlockSideStreets(List<CityNamedArea> blocks, List<RoadPolyline> roads,
            LandformField field, InlandWaterFootprintPlan water, float seaLevel, bool majorOnly)
        {
            if (!majorOnly)
                return;
            var id = NextId(roads, SideStreetIdBase);
            var joinId = NextId(roads, SideStreetJoinIdBase);
            for (var b = 0; b < blocks.Count; b++)
            {
                if (blocks[b].lotScaleExplicit)
                    continue;
                var outline = blocks[b].outlineXZ;
                if (outline == null || outline.Length < 3)
                    continue;
                for (var side = 0; side < outline.Length; side++)
                {
                    var a = outline[side];
                    var c = outline[(side + 1) % outline.Length];
                    // A side on the water is the block's front; each short shoreline facet would grow its own spur.
                    // P16 R4: an industrial yard is reached from its long sides; short-side spurs comb the estate.
                    if (blocks[b].districtType == CityDistrictType.Industrial && (c - a).magnitude < IndustrialSideStreetMinMeters)
                        continue;
                    if (SideHasStreet(roads, a, c) ||
                        ((c - a).magnitude < 30f && FacesWater(water?.SourcePlan, Vector2.Lerp(a, c, 0.5f))))
                        continue;
                    if (!DrySide(field, water, seaLevel, blocks[b], a, c, out var start, out var end,
                            out var normal))
                        continue;
                    // P16 R17: an end may join the side streets and joins already added; with only the old grid as a target, the
                    // ends of neighbouring side streets all ran to its one nearest point and fanned into wedge blocks.
                    var first = ConnectEnd(roads, roads.Count, blocks, blocks[b], field, water, seaLevel, start);
                    var last = ConnectEnd(roads, roads.Count, blocks, blocks[b], field, water, seaLevel, end);
                    first ??= CastToRoad(roads, roads.Count, field, water, seaLevel, start, normal);
                    last ??= CastToRoad(roads, roads.Count, field, water, seaLevel, end, normal);
                    if (first == null || last == null)
                        continue;
                    if (first.pointsXZ.Count > 0)
                    {
                        first.id = joinId++;
                        roads.Add(first);
                    }

                    if (last.pointsXZ.Count > 0)
                    {
                        last.id = joinId++;
                        roads.Add(last);
                    }

                    var street = new RoadPolyline { id = id++, roadClass = RoadClass.Local, widthMeters = 7f };
                    street.pointsXZ.Add(start);
                    street.pointsXZ.Add(end);
                    roads.Add(street);
                }
            }
        }

        private static bool FacesWater(HydrologyPlan water, Vector2 middle) => water != null &&
            CityRiverBelt.Overlaps(water, new Rect(middle.x, middle.y, 0.01f, 0.01f), 20f, allowOcean: true);

        /// <summary>A block whose side still has no street after the pass is a frame, not a block.</summary>
        public static int DropUnborderedBlocks(List<CityNamedArea> blocks,
            List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned, List<RoadPolyline> roads,
            HydrologyPlan water = null)
        {
            var removed = 0;
            for (var b = blocks.Count - 1; b >= 0; b--)
            {
                // A hillside bench is fronted by its own street and back lane; it never meets the
                // grid's four-street rule and must not be dropped as a frame. A suburb ring block
                // is fronted by its loop and radial collectors, not by a fourth grid edge.
                if (blocks[b].displayName == "Hillside" || blocks[b].lotScaleExplicit)
                    continue;
                var outline = blocks[b].outlineXZ;
                if (outline == null || outline.Length < 3)
                    continue;
                // A bank block has no street on its river side: the water is the edge, not a missing
                // front. Any other side without a street still makes the block a frame.
                var missing = false;
                for (var side = 0; side < outline.Length && !missing; side++)
                {
                    var covered = 0;
                    var middle = Vector2.Lerp(outline[side], outline[(side + 1) % outline.Length], 0.5f);
                    for (var sample = 0; sample < 9; sample++)
                    {
                        var point = Vector2.Lerp(outline[side], outline[(side + 1) % outline.Length],
                            (sample + 0.5f) / 9f);
                        if (PointHasStreetWithin(roads, point, 12f))
                            covered++;
                    }

                    // The sea is a front too: a waterfront block has no street on its seaward side.
                    missing = covered < 5 && !FacesWater(water, middle);
                }

                if (!missing)
                    continue;
                for (var p = planned.Count - 1; p >= 0; p--)
                    if (ReferenceEquals(planned[p].Block, blocks[b]))
                        planned.RemoveAt(p);
                blocks.RemoveAt(b);
                removed++;
            }

            return removed;
        }

        /// <summary>A block with no grid neighbour shares no street edge and hangs off one stub.</summary>
        public static int DropIsolatedBlocks(List<CityNamedArea> blocks,
            List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned)
        {
            DropOverlappingLots(planned); // P16 R21: before the caller re-syncs the ground lots to the planned ones
            if (blocks.Count <= 2)
                return 0;
            var removed = 0;
            for (var b = blocks.Count - 1; b >= 0; b--)
            {
                if (blocks[b].displayName == "Hillside" || blocks[b].lotScaleExplicit)
                    continue;
                var joined = false;
                for (var o = 0; o < blocks.Count && !joined; o++)
                    joined = o != b && SharesStreetEdge(blocks[b], blocks[o]);
                if (joined)
                    continue;
                for (var p = planned.Count - 1; p >= 0; p--)
                    if (ReferenceEquals(planned[p].Block, blocks[b]))
                        planned.RemoveAt(p);
                blocks.RemoveAt(b);
                removed++;
            }

            return removed;
        }

        private static bool SharesStreetEdge(CityNamedArea a, CityNamedArea b)
        {
            var oa = a.outlineXZ;
            var ob = b.outlineXZ;
            if (oa == null || ob == null)
                return false;
            for (var i = 0; i < oa.Length; i++)
            for (var j = 0; j < ob.Length; j++)
            {
                var a0 = oa[i];
                var a1 = oa[(i + 1) % oa.Length];
                var b0 = ob[j];
                var b1 = ob[(j + 1) % ob.Length];
                var distance = Mathf.Min(
                    Mathf.Min(PointSegmentDistance(a0, b0, b1), PointSegmentDistance(a1, b0, b1)),
                    Mathf.Min(PointSegmentDistance(b0, a0, a1), PointSegmentDistance(b1, a0, a1)));
                if (distance > 20f)
                    continue;
                var length = Vector2.Distance(a0, a1);
                if (length > 0.1f && SideOverlap(a0, a1, b0, b1) >= Mathf.Min(20f, length * 0.5f))
                    return true;
            }

            return false;
        }

        private static float SideOverlap(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1)
        {
            var axis = (a1 - a0).normalized;
            var pa0 = Vector2.Dot(a0, axis);
            var pa1 = Vector2.Dot(a1, axis);
            var pb0 = Vector2.Dot(b0, axis);
            var pb1 = Vector2.Dot(b1, axis);
            return Mathf.Max(0f, Mathf.Min(Mathf.Max(pa0, pa1), Mathf.Max(pb0, pb1)) -
                                 Mathf.Max(Mathf.Min(pa0, pa1), Mathf.Min(pb0, pb1)));
        }

        private static bool PointHasStreetWithin(List<RoadPolyline> roads, Vector2 point, float reach)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                    if (PointSegmentDistance(point, points[i - 1], points[i]) <= reach)
                        return true;
            }

            return false;
        }

        private static bool SideHasStreet(List<RoadPolyline> roads, Vector2 a, Vector2 c)
        {
            var covered = 0;
            for (var sample = 0; sample < 3; sample++)
                if (SidePointHasStreet(roads, Vector2.Lerp(a, c, (sample + 0.5f) / 3f)))
                    covered++;
            return covered >= 2;
        }

        private static bool SidePointHasStreet(List<RoadPolyline> roads, Vector2 point)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var reach = roads[r].isShoreAccess ? ShoreStreetCoverMeters : SideStreetCoverMeters;
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                    if (PointSegmentDistance(point, points[i - 1], points[i]) <= reach)
                        return true;
            }

            return false;
        }

        private static bool NearMajorWater(LandformField field, InlandWaterFootprintPlan water, Vector2 center)
        {
            var plan = water?.SourcePlan;
            if (plan?.WaterClass == null || field?.WorldHeights == null)
                return false;
            var reach = Mathf.CeilToInt(SideStreetShoreGuardMeters / field.CellSize);
            var cx = Mathf.FloorToInt((center.x - field.OriginXZ.x) / field.CellSize);
            var cz = Mathf.FloorToInt((center.y - field.OriginXZ.y) / field.CellSize);
            for (var dz = -reach; dz <= reach; dz++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var x = cx + dx;
                var z = cz + dz;
                if (!InGrid(field, x, z))
                    continue;
                var index = z * field.Width + x;
                if (index >= plan.WaterClass.Length)
                    continue;
                var cls = plan.WaterClass[index];
                if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                    return true;
            }

            return false;
        }

        /// <summary>The longest dry stretch of the side, offset outward; a wet corner belongs to the connector.</summary>
        private static bool DrySide(LandformField field, InlandWaterFootprintPlan water, float seaLevel,
            CityNamedArea block, Vector2 a, Vector2 c, out Vector2 start, out Vector2 end, out Vector2 normal)
        {
            start = a;
            end = c;
            normal = Vector2.zero;
            var along = c - a;
            if (along.sqrMagnitude < 1f)
                return false;
            var outward = new Vector2(-along.y, along.x).normalized;
            if (Vector2.Dot(outward, (a + c) * 0.5f - block.centerXZ) < 0f)
                outward = -outward;
            normal = outward;
            var bestCount = 0;
            var bestStart = 0;
            var bestEnd = 0;
            var bestOffset = 0f;
            for (var offset = SideStreetOffsetMeters; offset >= 0f; offset -= SideStreetOffsetMeters)
            {
                var runStart = -1;
                for (var sample = 0; sample <= 8; sample++)
                {
                    var point = Vector2.Lerp(a, c, sample / 8f) + outward * offset;
                    if (!DryPoint(field, water, seaLevel, point))
                    {
                        runStart = -1;
                        continue;
                    }

                    if (runStart < 0)
                        runStart = sample;
                    var count = sample - runStart + 1;
                    if (count <= bestCount)
                        continue;
                    bestCount = count;
                    bestStart = runStart;
                    bestEnd = sample;
                    bestOffset = offset;
                }
            }

            if (bestCount < 5)
                return false;
            start = Vector2.Lerp(a, c, bestStart / 8f) + outward * bestOffset;
            end = Vector2.Lerp(a, c, bestEnd / 8f) + outward * bestOffset;
            return true;
        }

        /// <summary>An empty road means the end already sits on a street; null means there is no clean join.</summary>
        private static RoadPolyline ConnectEnd(List<RoadPolyline> roads, int existing, List<CityNamedArea> blocks,
            CityNamedArea owner, LandformField field, InlandWaterFootprintPlan water, float seaLevel, Vector2 end)
        {
            var candidates = new List<(float Distance, Vector2 Point)>(existing * 2);
            for (var r = 0; r < existing; r++)
            {
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                {
                    var closest = ClosestPointOnRoad(end, points[i - 1], points[i]);
                    var distance = Vector2.Distance(end, closest);
                    if (distance <= SideStreetReachMeters)
                        candidates.Add((distance, closest));
                }
            }

            candidates.Sort((left, right) => left.Distance.CompareTo(right.Distance));
            for (var c = 0; c < candidates.Count && c < 24; c++)
            {
                if (candidates[c].Distance <= 1f)
                    return new RoadPolyline();
                if (!ConnectorClear(end, candidates[c].Point, blocks, owner, field, water, seaLevel))
                    continue;
                var road = new RoadPolyline { roadClass = RoadClass.Local, widthMeters = 7f };
                road.pointsXZ.Add(end);
                road.pointsXZ.Add(candidates[c].Point);
                return road;
            }

            return null;
        }

        /// <summary>A street behind the margin is reached by going straight out from the side, not across a block.</summary>
        private static RoadPolyline CastToRoad(List<RoadPolyline> roads, int existing, LandformField field,
            InlandWaterFootprintPlan water, float seaLevel, Vector2 end, Vector2 normal)
        {
            for (var distance = 2f; distance <= SideStreetReachMeters; distance += 2f)
            {
                var probe = end + normal * distance;
                if (!DryPoint(field, water, seaLevel, probe))
                    return null;
                for (var r = 0; r < existing; r++)
                {
                    var points = roads[r].pointsXZ;
                    for (var i = 1; i < points.Count; i++)
                    {
                        var closest = ClosestPointOnRoad(probe, points[i - 1], points[i]);
                        if (Vector2.Distance(probe, closest) > 1.5f)
                            continue;
                        var road = new RoadPolyline { roadClass = RoadClass.Local, widthMeters = 7f };
                        road.pointsXZ.Add(end);
                        road.pointsXZ.Add(closest);
                        return road;
                    }
                }
            }

            return null;
        }

        private static bool ConnectorClear(Vector2 start, Vector2 end, List<CityNamedArea> blocks,
            CityNamedArea owner, LandformField field, InlandWaterFootprintPlan water, float seaLevel)
        {
            const int steps = 8;
            for (var s = 1; s < steps; s++)
            {
                var point = Vector2.Lerp(start, end, s / (float)steps);
                if (!DryPoint(field, water, seaLevel, point))
                    return false;
                var leaveOwner = Vector2.Distance(start, point) > 2.5f;
                for (var b = 0; b < blocks.Count; b++)
                    if (!IsShoreBlock(blocks[b]) && (leaveOwner || blocks[b] != owner) &&
                        InsideOutline(point, blocks[b].outlineXZ) &&
                        OutlineDistance(point, blocks[b].outlineXZ) > 2f)
                        return false;
            }

            return true;
        }

        /// <summary>A street may run along a block edge; only a connector crossing the lot is rejected.</summary>
        private static float OutlineDistance(Vector2 point, IReadOnlyList<Vector2> outline)
        {
            var best = float.MaxValue;
            for (var i = 0; i < outline.Count; i++)
                best = Mathf.Min(best,
                    PointSegmentDistance(point, outline[i], outline[(i + 1) % outline.Count]));
            return best;
        }

        private static bool DryPoint(LandformField field, InlandWaterFootprintPlan water, float seaLevel,
            Vector2 point)
        {
            if (field?.WorldHeights == null)
                return true;
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (!InGrid(field, x, z))
                return false;
            var index = z * field.Width + x;
            if (field.WorldHeights[index] <= seaLevel + 0.1f)
                return false;
            var plan = water?.SourcePlan;
            return plan?.WaterClass == null || index >= plan.WaterClass.Length ||
                   plan.WaterClass[index] == WorldWaterClass.None;
        }

        /// <summary>The pass runs before and after grading; the second run continues the first one's ids.</summary>
        private static int NextId(List<RoadPolyline> roads, int idBase)
        {
            var next = idBase;
            foreach (var road in roads)
                if (road.id >= next && road.id < idBase + 10000)
                    next = road.id + 1;
            return next;
        }
    }
}
