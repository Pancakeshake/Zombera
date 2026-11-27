using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Fits organic streets and block edges to the ocean cells shared with terrain grading.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float HarborReachMeters = 460f;
        private const float CoastBoundaryTolerance = 0.05f;
        private const int OrganicHarborRow = 107;
        private static readonly Vector2[] CoastalInwardAxes =
            { Vector2.left, Vector2.right, Vector2.down, Vector2.up };

        private static void ApplyOrganicCoast(OrganicStreetLayout streets, CityMathRoadLayout layout,
            CityMathRoadLayoutResolved resolved, RoadNetworkSettings settings, InlandWaterFootprintPlan water)
        {
            var coast = water.SourcePlan;
            if (coast == null)
                return;

            var half = new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters);
            var bounds = new Rect(layout.centerXZ - half, half * 2f);
            var focus = ResolveOrganicHarborFocus(water, bounds);
            var nearShore = TryFindOrganicHarborShore(coast, bounds, focus, out var shore, out var seaward);
            if (!nearShore && !OrganicCoastBoundsContainsOcean(coast, bounds))
                return;

            streets.Coast = coast;
            var width = ResolveUnifiedCityRoadWidthMeters(settings);
            TrimOrganicCoastalStreets(streets, coast, width);
            TrimOrganicCoastalBlocks(streets, coast, width * 0.5f);
            if (nearShore)
                AddOrganicHarbor(streets, coast, shore, seaward, bounds, width, water);
        }

        private static bool TryFindOrganicHarborShore(HydrologyPlan plan, Rect bounds,
            Vector2 focus, out Vector2 shore, out Vector2 seaward)
        {
            shore = seaward = default;
            var search = ExpandCoastBounds(bounds, HarborReachMeters);
            var cells = OrganicCoastCells(plan, search);
            var best = float.PositiveInfinity;
            for (var z = cells.yMin; z < cells.yMax; z++)
            for (var x = cells.xMin; x < cells.xMax; x++)
            {
                if (!IsOrganicOceanCell(plan, x, z))
                    continue;
                var point = OrganicCoastCellBounds(plan, x, z, 0f).center;
                var delta = point - focus;
                var score = delta.sqrMagnitude;
                if (score >= best || !TryGetOrganicShoreDirection(plan, x, z, point - bounds.center, out var direction))
                    continue;
                best = score;
                shore = point;
                seaward = direction;
            }
            return best < float.PositiveInfinity;
        }

        private static Vector2 ResolveOrganicHarborFocus(InlandWaterFootprintPlan water, Rect bounds)
        {
            var closest = bounds.center;
            var best = HarborReachMeters * HarborReachMeters;
            foreach (var river in water.SourcePlan.Rivers)
                if (river.HasOceanMouth)
                    ConsiderMouth(river.OceanMouthXZ);
            foreach (var feature in water.Features)
                if (feature.IsRiver)
                    ConsiderFittedMouth(feature.Points);
            return closest;

            void ConsiderFittedMouth(List<InlandWaterFootprintPlan.Point> points)
            {
                foreach (var point in points)
                {
                    if (!point.InOceanOverlap)
                        continue;
                    ConsiderMouth(point.CenterXZ);
                    return;
                }
            }

            void ConsiderMouth(Vector2 point)
            {
                var gap = point - new Vector2(Mathf.Clamp(point.x, bounds.xMin, bounds.xMax),
                    Mathf.Clamp(point.y, bounds.yMin, bounds.yMax));
                var score = gap.sqrMagnitude + (point - bounds.center).sqrMagnitude * 0.025f;
                if (score >= best)
                    return;
                best = score;
                closest = point;
            }
        }

        private static bool TryGetOrganicShoreDirection(HydrologyPlan plan, int x, int z,
            Vector2 outward, out Vector2 seaward)
        {
            seaward = default;
            if (x <= 0 || z <= 0 || x + 1 >= plan.Width || z + 1 >= plan.Height)
                return false;

            var dryLeft = !IsOrganicOceanCell(plan, x - 1, z);
            var dryRight = !IsOrganicOceanCell(plan, x + 1, z);
            var dryBelow = !IsOrganicOceanCell(plan, x, z - 1);
            var dryAbove = !IsOrganicOceanCell(plan, x, z + 1);
            seaward = new Vector2((dryLeft ? 1 : 0) - (dryRight ? 1 : 0),
                (dryBelow ? 1 : 0) - (dryAbove ? 1 : 0));
            if (seaward.sqrMagnitude > 0f)
            {
                seaward.Normalize();
                return true;
            }
            if (!dryLeft && !dryRight && !dryBelow && !dryAbove)
                return false;

            seaward = outward.normalized;
            return seaward.sqrMagnitude > 0f;
        }

        private static void TrimOrganicCoastalStreets(OrganicStreetLayout streets, HydrologyPlan coast, float width)
        {
            var roads = ReadOrganicRiverRoads(streets);
            streets.Streets.Clear();
            streets.DetailStreets.Clear();
            foreach (var road in roads)
                WriteOrganicCoastalRoad(streets, coast, road, width);
        }

        private static void WriteOrganicCoastalRoad(OrganicStreetLayout streets, HydrologyPlan coast,
            OrganicRiverRoad road, float width)
        {
            var radius = road.Source?.turnaroundRadiusMeters ?? 0f;
            if (OrganicCoastPathIsDry(coast, road.Points, width * 0.5f))
            {
                if (road.Source == null)
                    streets.Streets.Add((road.Points[0], road.Points[1]));
                else if (radius > 0f && !OrganicCoastSegmentIsDry(coast, road.Points[^1], road.Points[^1], radius))
                    WriteOrganicRiverRoad(streets, road.Points, new RoadPolyline { curvedMarkers = road.Source.curvedMarkers },
                        road.Source.isOrganicRiverBridge, width);
                else
                    streets.DetailStreets.Add(road.Source);
                return;
            }

            var spans = SplitOrganicCoastPath(coast, road.Points, width * 0.5f);
            foreach (var span in spans)
            {
                if ((span[^1] - span[0]).sqrMagnitude < width * width)
                    continue;
                var end = span[^1];
                var keepsBulb = radius > 0f && end.Equals(road.Points[^1]) &&
                                OrganicCoastSegmentIsDry(coast, end, end, radius);
                var source = road.Source == null ? null : new RoadPolyline
                {
                    curvedMarkers = road.Source.curvedMarkers,
                    turnaroundRadiusMeters = keepsBulb ? radius : 0f
                };
                WriteOrganicRiverRoad(streets, span, source,
                    road.Source?.isOrganicRiverBridge == true, width);
            }
        }

        private static List<List<Vector2>> SplitOrganicCoastPath(
            HydrologyPlan coast, List<Vector2> points, float clearance)
        {
            var result = new List<List<Vector2>>();
            var current = new List<Vector2>();
            var hits = new List<(float Enter, float Exit)>();
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                CollectOrganicCoastHits(coast, a, b, clearance, hits);
                var t = 0f;
                foreach (var (enter, exit) in hits)
                {
                    if (enter > t)
                    {
                        AppendDistinctPointXZ(current, Vector2.Lerp(a, b, t));
                        AppendDistinctPointXZ(current, Vector2.Lerp(a, b, enter));
                        result.Add(current);
                        current = new List<Vector2>();
                    }
                    t = Mathf.Max(t, exit);
                }
                if (t >= 1f)
                    continue;
                AppendDistinctPointXZ(current, Vector2.Lerp(a, b, t));
                AppendDistinctPointXZ(current, b);
            }
            if (current.Count >= 2)
                result.Add(current);
            result.RemoveAll(span => span.Count < 2);
            return result;
        }

        private static void CollectOrganicCoastHits(HydrologyPlan coast, Vector2 a, Vector2 b, float margin,
            List<(float Enter, float Exit)> hits)
        {
            hits.Clear();
            var clearance = margin + CoastBoundaryTolerance;
            var cells = OrganicCoastCells(coast, ExpandCoastBounds(OrganicCoastSegmentBounds(a, b), clearance));
            for (var z = cells.yMin; z < cells.yMax; z++)
            for (var x = cells.xMin; x < cells.xMax; x++)
            {
                if (!IsOrganicOceanCell(coast, x, z))
                    continue;
                var box = OrganicCoastCellBounds(coast, x, z, clearance);
                if (TryGetOrganicCoastCellHit(a, b, box, out var enter, out var exit))
                    hits.Add((enter, exit));
            }
            hits.Sort((a, b) => a.Enter.CompareTo(b.Enter));
        }

        private static bool OrganicCoastPathIsDry(HydrologyPlan coast, List<Vector2> points, float clearance)
        {
            for (var i = 1; i < points.Count; i++)
                if (!OrganicCoastSegmentIsDry(coast, points[i - 1], points[i], clearance))
                    return false;
            return true;
        }

        private static bool OrganicCoastSegmentIsDry(HydrologyPlan coast, Vector2 a, Vector2 b, float margin)
        {
            if (coast == null)
                return true;
            var cells = OrganicCoastCells(coast, ExpandCoastBounds(OrganicCoastSegmentBounds(a, b), margin));
            for (var z = cells.yMin; z < cells.yMax; z++)
            for (var x = cells.xMin; x < cells.xMax; x++)
                if (IsOrganicOceanCell(coast, x, z) &&
                    TryGetOrganicCoastCellHit(a, b, OrganicCoastCellBounds(coast, x, z, margin), out _, out _))
                    return false;
            return true;
        }

        private static bool TryGetOrganicCoastCellHit(Vector2 a, Vector2 b, Rect cell, out float enter, out float exit)
        {
            enter = 0f;
            exit = 1f;
            return ClipOrganicCoastAxis(a.x, b.x - a.x, cell.xMin, cell.xMax, ref enter, ref exit) &&
                   ClipOrganicCoastAxis(a.y, b.y - a.y, cell.yMin, cell.yMax, ref enter, ref exit);
        }

        private static bool ClipOrganicCoastAxis(float origin, float delta, float low, float high,
            ref float enter, ref float exit)
        {
            if (Mathf.Abs(delta) < 0.0001f)
                return origin >= low && origin <= high;

            var first = (low - origin) / delta;
            var last = (high - origin) / delta;
            enter = Mathf.Max(enter, Mathf.Min(first, last));
            exit = Mathf.Min(exit, Mathf.Max(first, last));
            return enter <= exit;
        }

        private static void TrimOrganicCoastalBlocks(
            OrganicStreetLayout streets, HydrologyPlan coast, float clearance)
        {
            var result = new List<OrganicStreetBlock>(streets.Blocks.Count);
            foreach (var block in streets.Blocks)
            {
                var clipped = ClipOrganicCoastBlock(block, coast, clearance);
                if (clipped != null)
                    result.Add(clipped);
            }
            streets.Blocks.Clear();
            streets.Blocks.AddRange(result);
        }

        private static OrganicStreetBlock ClipOrganicCoastBlock(
            OrganicStreetBlock block, HydrologyPlan coast, float clearance)
        {
            var outline = block.Outline;
            var bounds = CityNamedAreaPolygonUtility.ComputeBounds(outline);
            var cells = OrganicCoastCells(coast, ExpandCoastBounds(bounds, clearance));
            for (var z = cells.yMin; z < cells.yMax; z++)
            for (var x = cells.xMin; x < cells.xMax; x++)
            {
                if (!IsOrganicOceanCell(coast, x, z))
                    continue;
                var cell = OrganicCoastCellBounds(coast, x, z, clearance);
                if (!OrganicCoastCellOverlapsOutline(cell, outline))
                    continue;
                TryGetOrganicShoreDirection(coast, x, z, cell.center - bounds.center, out var seaward);
                outline = ClipOrganicCoastCell(block, outline, cell, -seaward);
                if (outline == null)
                    return null;
            }
            return ReferenceEquals(outline, block.Outline) ? block : BuildClippedOrganicRiverBlock(block, outline);
        }

        private static List<Vector2> ClipOrganicCoastCell(
            OrganicStreetBlock block, List<Vector2> outline, Rect cell, Vector2 inward)
        {
            // shortcut: keep one convex fragment per block, split when the lot planner supports multipart frontage.
            var local = ClipOrganicCoastHalfPlane(block, outline, cell, inward);
            if (local != null)
                return local;

            List<Vector2> largest = null;
            var bestArea = 0f;
            foreach (var axis in CoastalInwardAxes)
            {
                var clipped = ClipOrganicCoastHalfPlane(block, outline, cell, axis);
                if (clipped == null)
                    continue;
                var area = CityNamedAreaPolygonUtility.ComputePolygonArea(clipped);
                if (area <= bestArea)
                    continue;
                largest = clipped;
                bestArea = area;
            }
            return largest;
        }

        private static List<Vector2> ClipOrganicCoastHalfPlane(
            OrganicStreetBlock block, List<Vector2> outline, Rect cell, Vector2 inward)
        {
            if (inward.sqrMagnitude < 0.5f)
                return null;

            var support = (Mathf.Abs(inward.x) + Mathf.Abs(inward.y)) * cell.width * 0.5f;
            var threshold = Vector2.Dot(inward, cell.center) + support + CoastBoundaryTolerance;
            var clipped = ClipOrganicRiverPolygon(outline, inward, threshold);
            return clipped.Count >= 3 && BuildClippedOrganicRiverBlock(block, clipped) != null
                ? clipped : null;
        }

        private static bool OrganicCoastOutlineIsDry(HydrologyPlan coast, List<Vector2> outline, float clearance)
        {
            var cells = OrganicCoastCells(coast, ExpandCoastBounds(
                CityNamedAreaPolygonUtility.ComputeBounds(outline), clearance));
            for (var z = cells.yMin; z < cells.yMax; z++)
            for (var x = cells.xMin; x < cells.xMax; x++)
                if (IsOrganicOceanCell(coast, x, z) &&
                    OrganicCoastCellOverlapsOutline(OrganicCoastCellBounds(coast, x, z, clearance), outline))
                    return false;
            return true;
        }

        private static bool OrganicCoastCellOverlapsOutline(Rect cell, List<Vector2> outline)
        {
            if (CityNamedAreaPolygonUtility.ContainsPoint(outline, cell.center))
                return true;
            for (var i = 0; i < outline.Count; i++)
                if (TryGetOrganicCoastCellHit(outline[i], outline[(i + 1) % outline.Count], cell, out _, out _))
                    return true;
            return false;
        }

        private static bool IsOrganicOceanCell(HydrologyPlan coast, int x, int z) =>
            coast.WaterClass[coast.Index(x, z)] == WorldWaterClass.Ocean;

        private static bool OrganicCoastBoundsContainsOcean(HydrologyPlan coast, Rect bounds)
        {
            var cells = OrganicCoastCells(coast, bounds);
            for (var z = cells.yMin; z < cells.yMax; z++)
            for (var x = cells.xMin; x < cells.xMax; x++)
                if (IsOrganicOceanCell(coast, x, z))
                    return true;
            return false;
        }

        private static RectInt OrganicCoastCells(HydrologyPlan grid, Rect bounds)
        {
            var min = (bounds.min - grid.OriginXZ) / grid.CellSizeMeters;
            var max = (bounds.max - grid.OriginXZ) / grid.CellSizeMeters;
            var x = Mathf.Clamp(Mathf.FloorToInt(min.x), 0, grid.Width);
            var z = Mathf.Clamp(Mathf.FloorToInt(min.y), 0, grid.Height);
            return new RectInt(x, z, Mathf.Clamp(Mathf.FloorToInt(max.x) + 1, x, grid.Width) - x,
                Mathf.Clamp(Mathf.FloorToInt(max.y) + 1, z, grid.Height) - z);
        }

        private static Rect OrganicCoastCellBounds(HydrologyPlan grid, int x, int z, float margin)
        {
            var origin = grid.OriginXZ + new Vector2(x, z) * grid.CellSizeMeters;
            var span = grid.CellSizeMeters + 2f * margin;
            return new Rect(origin - Vector2.one * margin, Vector2.one * span);
        }

        private static Rect OrganicCoastSegmentBounds(Vector2 a, Vector2 b)
        {
            var min = Vector2.Min(a, b);
            var max = Vector2.Max(a, b);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect ExpandCoastBounds(Rect bounds, float margin) =>
            Rect.MinMaxRect(bounds.xMin - margin, bounds.yMin - margin, bounds.xMax + margin, bounds.yMax + margin);
    }
}
