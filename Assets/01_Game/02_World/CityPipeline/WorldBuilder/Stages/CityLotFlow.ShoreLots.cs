using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        // One shore block: a 40 m frontage, 30 m deep, 2 m behind the kerb. Stations 44 m
        // apart keep the 2 m outline margin between two blocks of the same road.
        private const float ShoreBlockLength = 40f;
        private const float ShoreBlockDepth = 30f;
        private const float ShoreSetbackMeters = 2f;
        private const float ShoreStationSpacing = 44f;
        private const float ShoreNearTownMeters = 150f;
        private const float ShoreJoinReachMeters = 12f;
        private const float ShoreBlockMarginMeters = 2f;
        // A block on steeper ground keeps its front row but no house: the footprint fit stops at
        // 19.9%, above the review's 20% steep line. The natural ground under a block may rise at
        // most 20 m, and 50% between two 15 m cells, before the block is refused as too steep.
        private const float ShoreMaxNaturalRiseMeters = 20f;
        private const float ShoreMaxCellSlope = 0.5f;
        private const int ShoreFirstId = 800000;
        private const int ShoreLastId = 900000;

        private struct ShoreBlock
        {
            public Vector2[] Outline;
            public Rect Bounds;
            public Vector2 Center;
        }

        /// <summary>Residential blocks on the dry land side of a shore road that serves the town.</summary>
        public static void AddShoreLots(TownLotPlan plan, TownInput input, System.Random rng)
        {
            if (input.Field == null)
                return;
            // The 150 m test reads the blocks the town had before this step, not the new shore blocks.
            var townBlocks = new List<CityNamedArea>(plan.Blocks);
            for (var r = 0; r < plan.Roads.Count; r++)
            {
                var road = plan.Roads[r];
                if (!road.isShoreAccess || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                if (!ShoreRoadJoined(plan.Roads, road))
                    continue;
                var length = PolylineLength(road.pointsXZ);
                var half = ShoreBlockLength * 0.5f;
                for (var at = half; at <= length - half; at += ShoreStationSpacing)
                {
                    if (!TryChooseShoreBlock(input, road, at, townBlocks, plan.Blocks, plan.Roads,
                            out var block))
                        continue;
                    TryAddShoreBlock(plan, input, rng, block);
                }
            }
        }

        /// <summary>A shore block is a lot block, never a town block for a pass that decides roads.</summary>
        public static bool IsShoreBlock(CityNamedArea block) =>
            block != null && block.id >= ShoreFirstId && block.id < ShoreLastId;

        private static bool TryChooseShoreBlock(TownInput input, RoadPolyline road, float at,
            IReadOnlyList<CityNamedArea> townBlocks, IReadOnlyList<CityNamedArea> liveBlocks,
            IReadOnlyList<RoadPolyline> planRoads, out ShoreBlock block)
        {
            block = default;
            if (!ShoreStationAt(road.pointsXZ, at, out var point, out var tangent))
                return false;
            if (!ShoreNearTown(townBlocks, point))
                return false;

            var setback = Mathf.Max(1f, road.widthMeters * 0.5f) + ShoreSetbackMeters;
            var left = ShoreCandidate(point, tangent, 1f, setback);
            var right = ShoreCandidate(point, tangent, -1f, setback);
            var leftDry = ShoreGroundDry(input, left.Outline);
            var rightDry = ShoreGroundDry(input, right.Outline);
            if (!leftDry && !rightDry)
                return false;

            block = leftDry && rightDry
                ? ((left.Center - input.Center).sqrMagnitude <=
                   (right.Center - input.Center).sqrMagnitude ? left : right)
                : (leftDry ? left : right);
            if (!ShoreGroundFlat(input.Field, input.Natural, block.Outline))
                return false;
            if (ShoreOverlaps(block.Outline, liveBlocks))
                return false;
            if (ShoreRoadOrRailInside(block.Outline, planRoads, road, input.Rail))
                return false;

            return true;
        }

        private static bool TryAddShoreBlock(TownLotPlan plan, TownInput input, System.Random rng, ShoreBlock shore)
        {
            var block = new CityNamedArea
            {
                id = NextShoreId(plan.Blocks),
                displayName = "Residential",
                clusterName = string.Empty,
                districtType = CityDistrictType.Residential,
                boundsXZ = shore.Bounds,
                centerXZ = shore.Center,
                areaSquareMeters = ShoreBlockLength * ShoreBlockDepth,
                roundedCorners = CityBlockCornerMask.None,
                outlineXZ = shore.Outline,
                cityCenterXZ = input.Center,
                // OpenFrontage names the edges that are open land, not street frontage. The back and
                // both sides stay open, so only the road edge fronts a lot.
                OpenFrontage = new[] { shore.Outline[1], shore.Outline[2], shore.Outline[2],
                    shore.Outline[3], shore.Outline[3], shore.Outline[0] },
                // The shore road is the block's only street; later side-street passes leave it alone.
                lotScaleExplicit = true,
                // A rotated frontage lot row, planned in the block's own frame: clipping the
                // axis-aligned cells of a 40 x 30 rotated block leaves no buildable lot.
                streetFirst = true,
                frontageOnly = true
            };
            SetLotScale(block, 0.5f);
            var lots = CityLotSubdivision.Plan(block, rng, input.OnLot);
            if (lots.Count == 0)
                return false;
            var kept = new List<CityGroundLot>(CityRiverBelt.ReserveLots(
                lots, block, input.Field, input.Water, input.WaterMask, input.SeaLevel,
                input.Terrace, input.SiteIndex));
            if (kept.Count == 0)
                return false;
            kept = KeepLotsOutOfFloodplain(kept, input);
            kept = KeepLotsWithFrontStreet(kept, plan.Roads);
            if (kept.Count == 0)
                return false;
            lots = kept;
            plan.Blocks.Add(block);
            plan.Planned.Add((block, lots));
            plan.Lots.AddRange(lots);
            return true;
        }

        private static int NextShoreId(IReadOnlyList<CityNamedArea> blocks)
        {
            for (var id = ShoreFirstId; id < ShoreLastId; id++)
            {
                var used = false;
                for (var i = 0; i < blocks.Count; i++)
                    if (blocks[i].id == id)
                    {
                        used = true;
                        break;
                    }

                if (!used)
                    return id;
            }

            return ShoreFirstId;
        }

        private static bool ShoreRoadJoined(IReadOnlyList<RoadPolyline> roads, RoadPolyline shore)
        {
            for (var p = 0; p < shore.pointsXZ.Count; p++)
            {
                var point = shore.pointsXZ[p];
                for (var r = 0; r < roads.Count; r++)
                {
                    var other = roads[r];
                    if (ReferenceEquals(other, shore) || other.isShoreAccess ||
                        other.pointsXZ == null || other.pointsXZ.Count < 2 ||
                        !Expand(other.BoundsXZ, ShoreJoinReachMeters).Contains(point))
                        continue;
                    for (var i = 1; i < other.pointsXZ.Count; i++)
                        if (PointSegmentDistance(point, other.pointsXZ[i - 1], other.pointsXZ[i]) <=
                            ShoreJoinReachMeters)
                            return true;
                }
            }

            return false;
        }

        private static bool ShoreStationAt(IReadOnlyList<Vector2> points, float at,
            out Vector2 point, out Vector2 tangent)
        {
            point = default;
            tangent = default;
            var walked = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var from = points[i - 1];
                var to = points[i];
                var length = Vector2.Distance(from, to);
                if (length <= 0.001f)
                    continue;
                if (walked + length < at)
                {
                    walked += length;
                    continue;
                }

                var t = Mathf.Clamp01((at - walked) / length);
                point = Vector2.Lerp(from, to, t);
                tangent = (to - from) / length;
                return true;
            }

            return false;
        }

        private static ShoreBlock ShoreCandidate(Vector2 point, Vector2 tangent, float side, float setback)
        {
            var outward = side > 0f
                ? new Vector2(-tangent.y, tangent.x)
                : new Vector2(tangent.y, -tangent.x);
            var along = side > 0f ? tangent : -tangent;
            var half = ShoreBlockLength * 0.5f;
            var front = point + outward * setback;
            var a = front - along * half;
            var b = front + along * half;
            var c = b + outward * ShoreBlockDepth;
            var d = a + outward * ShoreBlockDepth;
            var outline = new[] { a, b, c, d };
            return new ShoreBlock
            {
                Outline = outline,
                Bounds = OutlineBounds(outline),
                Center = (a + c) * 0.5f
            };
        }

        private static Rect OutlineBounds(IReadOnlyList<Vector2> outline)
        {
            var min = outline[0];
            var max = outline[0];
            for (var i = 1; i < outline.Count; i++)
            {
                min = Vector2.Min(min, outline[i]);
                max = Vector2.Max(max, outline[i]);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static bool ShoreNearTown(IReadOnlyList<CityNamedArea> blocks, Vector2 point)
        {
            for (var b = 0; b < blocks.Count; b++)
            {
                var block = blocks[b];
                if (!Expand(block.boundsXZ, ShoreNearTownMeters).Contains(point))
                    continue;
                var outline = block.outlineXZ;
                if (outline == null || outline.Length < 3)
                    return true;
                for (var i = 0; i < outline.Length; i++)
                    if (PointSegmentDistance(point, outline[i], outline[(i + 1) % outline.Length]) <=
                        ShoreNearTownMeters)
                        return true;
            }

            return false;
        }

        private static bool ShoreGroundDry(TownInput input, Vector2[] outline)
        {
            var field = input.Field;
            if (!OutlineInGrid(field, outline))
                return false;
            var bounds = OutlineBounds(outline);
            var x0 = Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize);
            var x1 = Mathf.FloorToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize);
            var z0 = Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize);
            var z1 = Mathf.FloorToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize);
            var plan = input.Water?.SourcePlan;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                if (!ShoreInside(outline, field.CellCenterXZ(x, z)))
                    continue;
                var index = z * field.Width + x;
                if (field.WorldHeights[index] <= input.SeaLevel + 0.1f)
                    return false;
                if (input.WaterMask != null && input.WaterMask[index] != 0)
                    return false;
                if (plan?.WaterClass != null && plan.WaterClass[index] != WorldWaterClass.None)
                    return false;
            }

            return true;
        }

        private static bool OutlineInGrid(LandformField field, IReadOnlyList<Vector2> outline)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var x = Mathf.FloorToInt((outline[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((outline[i].y - field.OriginXZ.y) / field.CellSize);
                if (!InGrid(field, x, z))
                    return false;
            }

            return true;
        }

        private static bool ShoreGroundFlat(LandformField field, LandformField natural, Vector2[] outline)
        {
            var source = natural != null ? natural : field;
            if (source?.WorldHeights == null || !OutlineInGrid(field, outline))
                return false;
            var bounds = OutlineBounds(outline);
            var x0 = Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize);
            var x1 = Mathf.FloorToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize);
            var z0 = Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize);
            var z1 = Mathf.FloorToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize);
            var low = float.MaxValue;
            var high = float.MinValue;
            var slope = 0f;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                if (!ShoreInside(outline, field.CellCenterXZ(x, z)))
                    continue;
                var index = z * field.Width + x;
                var height = source.WorldHeights[index];
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
                if (x + 1 <= x1)
                    slope = Mathf.Max(slope,
                        Mathf.Abs(source.WorldHeights[index + 1] - height) / field.CellSize);
                if (z + 1 <= z1)
                    slope = Mathf.Max(slope,
                        Mathf.Abs(source.WorldHeights[index + field.Width] - height) / field.CellSize);
            }

            return low <= high && high - low <= ShoreMaxNaturalRiseMeters && slope <= ShoreMaxCellSlope;
        }

        private static bool ShoreOverlaps(Vector2[] outline, IReadOnlyList<CityNamedArea> blocks)
        {
            for (var i = 0; i < blocks.Count; i++)
            {
                var other = blocks[i].outlineXZ;
                if (other == null || other.Length < 3)
                {
                    var bounds = blocks[i].boundsXZ;
                    other = new[]
                    {
                        new Vector2(bounds.xMin, bounds.yMin), new Vector2(bounds.xMax, bounds.yMin),
                        new Vector2(bounds.xMax, bounds.yMax), new Vector2(bounds.xMin, bounds.yMax)
                    };
                }

                if (ShoreOutlinesWithin(outline, other, ShoreBlockMarginMeters))
                    return true;
            }

            return false;
        }

        private static bool ShoreOutlinesWithin(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b, float margin)
        {
            for (var i = 0; i < a.Count; i++)
            {
                var a0 = a[i];
                var a1 = a[(i + 1) % a.Count];
                for (var j = 0; j < b.Count; j++)
                {
                    var b0 = b[j];
                    var b1 = b[(j + 1) % b.Count];
                    if (SegmentsCross(a0, a1, b0, b1))
                        return true;
                    if (PointSegmentDistance(a0, b0, b1) <= margin || PointSegmentDistance(b0, a0, a1) <= margin)
                        return true;
                }
            }

            // One block fully inside another crosses no edge and keeps its corners far from it.
            if (a.Count > 0 && b.Count > 0 &&
                (OutlineContainsPoint(b, a[0]) || OutlineContainsPoint(a, b[0])))
                return true;
            return false;
        }

        private static bool OutlineContainsPoint(IReadOnlyList<Vector2> outline, Vector2 point)
        {
            var inside = false;
            for (var i = 0; i < outline.Count; i++)
            {
                var j = i == 0 ? outline.Count - 1 : i - 1;
                var a = outline[i];
                var b = outline[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var d1 = Cross(b - a, c - a);
            var d2 = Cross(b - a, d - a);
            var d3 = Cross(d - c, a - c);
            var d4 = Cross(d - c, b - c);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
                   ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static bool ShoreRoadOrRailInside(Vector2[] outline, IReadOnlyList<RoadPolyline> roads,
            RoadPolyline own, IReadOnlyList<(Vector2 A, Vector2 B)> rail)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (ReferenceEquals(road, own) || road.pointsXZ == null)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    if (ShoreSegmentInside(outline, road.pointsXZ[i - 1], road.pointsXZ[i]))
                        return true;
            }

            if (rail == null)
                return false;
            for (var i = 0; i < rail.Count; i++)
                if (ShoreSegmentInside(outline, rail[i].A, rail[i].B))
                    return true;
            return false;
        }

        private static bool ShoreSegmentInside(Vector2[] outline, Vector2 a, Vector2 b)
        {
            if (ShoreInside(outline, a) || ShoreInside(outline, b))
                return true;
            for (var i = 0; i < outline.Length; i++)
                if (SegmentsCross(a, b, outline[i], outline[(i + 1) % outline.Length]))
                    return true;
            return false;
        }

        private static bool ShoreInside(IReadOnlyList<Vector2> outline, Vector2 point)
        {
            for (var i = 0; i < outline.Count; i++)
                if (Cross(outline[(i + 1) % outline.Count] - outline[i], point - outline[i]) < -0.001f)
                    return false;
            return true;
        }
    }
}
