using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        /// <summary>Drops a building footprint the final ground no longer pads; the block and street stay.</summary>
        public static void PruneUnflatFootprints(LandformField field, IReadOnlyList<CityGroundLot> lots,
            bool inclusiveEdge = false)
        {
            if (field?.WorldHeights == null)
                return;
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                if (lot.Building == null || lot.Building.Length < 3 || !(lot.Pad > -1e8f))
                    continue;
                var footprint = FootprintPoints(lot.Building);
                var flat = true;
                var min = new Vector2(lot.Building[0][0], lot.Building[0][1]);
                var max = min;
                for (var i = 1; i < lot.Building.Length; i++)
                {
                    var point = new Vector2(lot.Building[i][0], lot.Building[i][1]);
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                }
                var x0 = Mathf.Max(0, Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize));
                var z0 = Mathf.Max(0, Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize));
                var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize));
                var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize));
                for (var z = z0; z <= z1 && flat; z++)
                for (var x = x0; x <= x1; x++)
                    if (Inside(field.CellCenterXZ(x, z), footprint, inclusiveEdge ? 1e-4f : 0f) &&
                        Mathf.Abs(field.WorldHeights[z * field.Width + x] - lot.Pad) > 0.25f)
                    {
                        flat = false;
                        break;
                    }
                if (flat)
                    continue;
                // Only each building's own footprint is level. A footprint the final ground does not pad is
                // dropped; it keeps the block, the street and the rest of the town.
                lot.Building = null;
                lot.Pad = -1e8f;
                lot.FootDrop = 0f;
                lot.Use = "vacant";
                lot.Floors = 0;
                lot.HeightMeters = 0f;
            }
        }

        /// <summary>
        ///     Drops a building whose settled pad would lie more than one terrace step below the
        ///     cut reference under its footprint. The pad settles to the lowest ground cell, so
        ///     that is the whole cut; one 4 m step is allowed.
        /// </summary>
        public static void PruneDeepFootprints(LandformField cut, LandformField ground,
            IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots, float maxCutMeters)
        {
            if (cut?.WorldHeights == null || ground?.WorldHeights == null)
                return;
            var nearStreet = NearStreetMask(cut, roads);
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                if (lot.Building == null || lot.Building.Length < 3 || !(lot.Pad > -1e8f))
                    continue;
                var footprint = FootprintPoints(lot.Building);
                var min = new Vector2(lot.Building[0][0], lot.Building[0][1]);
                var max = min;
                for (var i = 1; i < lot.Building.Length; i++)
                {
                    var point = new Vector2(lot.Building[i][0], lot.Building[i][1]);
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                }

                var x0 = Mathf.Max(0, Mathf.FloorToInt((min.x - cut.OriginXZ.x) / cut.CellSize));
                var z0 = Mathf.Max(0, Mathf.FloorToInt((min.y - cut.OriginXZ.y) / cut.CellSize));
                var x1 = Mathf.Min(cut.Width - 1,
                    Mathf.CeilToInt((max.x - cut.OriginXZ.x) / cut.CellSize));
                var z1 = Mathf.Min(cut.Height - 1,
                    Mathf.CeilToInt((max.y - cut.OriginXZ.y) / cut.CellSize));
                var highestCut = float.MinValue;
                var lowestGround = float.MaxValue;
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                    if (Inside(cut.CellCenterXZ(x, z), footprint))
                    {
                        var index = z * cut.Width + x;
                        lowestGround = Mathf.Min(lowestGround, ground.WorldHeights[index]);
                        if (nearStreet[index])
                            continue;
                        highestCut = Mathf.Max(highestCut, cut.WorldHeights[index]);
                    }
                if (!(highestCut - lowestGround > maxCutMeters))
                    continue;
                Drop(lot);
            }
        }

        /// <summary>
        ///     Drops a building whose settled pad stands above the natural ground under it by more
        ///     than the pad-lift limit. Runs after the pads settle, so it reads the real pad.
        /// </summary>
        public static void PruneLiftedFootprints(LandformField natural, IReadOnlyList<CityGroundLot> lots,
            float maxLiftMeters, bool fromHighest = false)
        {
            if (natural?.WorldHeights == null)
                return;
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                if (lot.Building == null || lot.Building.Length < 3 || !(lot.Pad > -1e8f))
                    continue;
                var footprint = FootprintPoints(lot.Building);
                var min = new Vector2(lot.Building[0][0], lot.Building[0][1]);
                var max = min;
                for (var i = 1; i < lot.Building.Length; i++)
                {
                    var point = new Vector2(lot.Building[i][0], lot.Building[i][1]);
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                }

                var x0 = Mathf.Max(0, Mathf.FloorToInt((min.x - natural.OriginXZ.x) / natural.CellSize));
                var z0 = Mathf.Max(0, Mathf.FloorToInt((min.y - natural.OriginXZ.y) / natural.CellSize));
                var x1 = Mathf.Min(natural.Width - 1,
                    Mathf.CeilToInt((max.x - natural.OriginXZ.x) / natural.CellSize));
                var z1 = Mathf.Min(natural.Height - 1,
                    Mathf.CeilToInt((max.y - natural.OriginXZ.y) / natural.CellSize));
                var low = float.MaxValue;
                var high = float.MinValue;
                var edgeHigh = float.MinValue;
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var centre = natural.CellCenterXZ(x, z);
                    if (!Inside(centre, footprint, fromHighest ? 0.01f : 0f))
                        continue;
                    var height = natural.WorldHeights[z * natural.Width + x];
                    // A cell outside the natural raster is a sentinel, not ground.
                    if (height <= -1e6f)
                        continue;
                    low = Mathf.Min(low, height);
                    if (fromHighest && NearEdge(centre, footprint, 0.01f))
                        edgeHigh = Mathf.Max(edgeHigh, height);
                    else
                        high = Mathf.Max(high, height);
                }
                // R5f (P15): fromHighest measures as the review's padLift does, over the highest ground under the
                // house. A centre within 1 cm of the edge may fall either side there, so it counts only when no
                // centre is clearly inside (s3 City_5: 0.15 mm outside, review lift 2.03 m).
                var floor = fromHighest ? (high > float.MinValue ? high : edgeHigh) : low;
                if (floor == float.MinValue || !(lot.Pad - floor > maxLiftMeters))
                    continue;
                Drop(lot);
            }
        }

        private static bool NearEdge(Vector2 point, IReadOnlyList<Vector2> polygon, float tolerance)
        {
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
                if (DistanceToSegment(point, polygon[i], polygon[j]) <= tolerance)
                    return true;
            return false;
        }

        /// <summary>Drops a building that the street passes after the pads left on ground steeper than the chooser allows.</summary>
        public static void PruneSteepFootprints(LandformField field, IReadOnlyList<CityGroundLot> lots)
        {
            if (field?.WorldHeights == null)
                return;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (lot.Building != null && lot.Building.Length >= 3 &&
                    FootprintSlopePercent(field, FootprintPoints(lot.Building)) > MaxFootSlopePercent)
                    Drop(lot);
            }
        }

        // The terrace review ignores cuts within 20 m of a street centreline, where the shoulder
        // bench belongs. Match that so the prune never drops a lot the review would not flag.
        private static bool[] NearStreetMask(LandformField field, IReadOnlyList<RoadPolyline> roads)
        {
            // One pass over the segments: testing every cell against every segment was the layout's hottest loop.
            var mask = new bool[field.Width * field.Height];
            if (roads == null)
                return mask;
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r]?.pointsXZ;
                if (points == null)
                    continue;
                for (var i = 1; i < points.Count; i++)
                    MarkNearSegment(field, mask, points[i - 1], points[i]);
            }
            return mask;
        }

        private static void MarkNearSegment(LandformField field, bool[] mask, Vector2 a, Vector2 b)
        {
            var min = Vector2.Min(a, b) - field.OriginXZ;
            var max = Vector2.Max(a, b) - field.OriginXZ;
            var x0 = Mathf.Max(0, Mathf.FloorToInt((min.x - 20f) / field.CellSize) - 1);
            var z0 = Mathf.Max(0, Mathf.FloorToInt((min.y - 20f) / field.CellSize) - 1);
            var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((max.x + 20f) / field.CellSize));
            var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((max.y + 20f) / field.CellSize));
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
                if (StreetPlacementGrid.DistanceToSegmentSquared(field.CellCenterXZ(x, z), a, b) < 20f * 20f)
                    mask[z * field.Width + x] = true;
        }

        private static void Drop(CityGroundLot lot)
        {
            lot.Building = null;
            lot.Pad = -1e8f;
            lot.FootDrop = 0f;
            lot.Use = "vacant";
            lot.Floors = 0;
            lot.HeightMeters = 0f;
        }

        private const float LinkWetEndMeters = 16f;

        /// <summary>A join link starts on its shore run, and the run lies on waterline cells: a link
        /// that is wet only near an end is a street. Wet further in, it is over water and is cut.</summary>
        private static bool IsShoreEndLink(RoadPolyline road, HydrologyPlan water) =>
            road.id >= 580000 && road.id < 590000 && WetOnlyNearEnds(road.pointsXZ, water);

        /// <summary>Whether the water trim keeps a join link leg from one point to the other whole.</summary>
        public static bool KeepsLink(Vector2 from, Vector2 to, HydrologyPlan water) =>
            water?.WaterClass == null || WetOnlyNearEnds(new[] { from, to }, water);

        private static bool WetOnlyNearEnds(IReadOnlyList<Vector2> points, HydrologyPlan water)
        {
            var total = 0f;
            for (var i = 1; i < points.Count; i++)
                total += Vector2.Distance(points[i - 1], points[i]);
            var done = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var length = Vector2.Distance(points[i - 1], points[i]);
                var steps = Mathf.Max(1, Mathf.CeilToInt(length / 2f));
                for (var s = 0; s <= steps; s++)
                {
                    var along = done + length * s / steps;
                    if (Mathf.Min(along, total - along) > LinkWetEndMeters &&
                        IsWaterCell(water, IndexAt(water, Vector2.Lerp(points[i - 1], points[i], s / (float)steps))))
                        return false;
                }

                done += length;
            }

            return true;
        }
    }
}
