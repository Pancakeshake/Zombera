// P16 L3: lots, buildings and fences clear the final regional roads (after RegionalRoadTakeover).
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        private const float MinClippedLotDepthMeters = 9f;
        private const float FencePieceMinMeters = 1f;
        private const float FenceSampleMeters = 0.5f;

        /// <summary>Cuts the lots a final regional road crosses back to their building's side and reports the cuts
        /// that leave a sliver. Returns the number of cut lots; dropped lots stay in <paramref name="lots"/>.</summary>
        public static int ClipLotsToFinalRoads(List<CityGroundLot> lots, List<RoadPolyline> roads,
            ICollection<CityGroundLot> dropped)
        {
            // P16 L3f: a Bounds-only lot (cemeteries on rotated blocks) would get its axis box as outline and overlap its neighbours.
            lots = lots.FindAll(lot => lot.Outline is { Length: >= 3 });
            var before = new Dictionary<CityGroundLot, float>();
            foreach (var lot in lots)
                before[lot] = MinDepth(LotOutline(lot));
            var cut = ClipLotsToStreets(lots, roads);
            foreach (var lot in lots)
            {
                var key = (lot.Bounds[0], lot.Bounds[1], lot.Bounds[2], lot.Bounds[3]);
                if (!cut.TryGetValue(key, out var outline))
                    continue;
                if (MinDepth(outline) < Mathf.Min(MinClippedLotDepthMeters, before[lot]) - 0.01f)
                    dropped.Add(lot);
            }
            DropCrossedEmptyLots(lots, roads, dropped);
            return cut.Count;
        }

        // P16 L3d: the clip only trims corners near the road, so an empty lot a final road crosses mid-lot stays crossed.
        private static void DropCrossedEmptyLots(List<CityGroundLot> lots, List<RoadPolyline> roads,
            ICollection<CityGroundLot> dropped)
        {
            foreach (var lot in lots)
                if (lot.Building is not { Length: >= 3 } && !dropped.Contains(lot) && StillCrossed(LotOutline(lot), roads))
                    dropped.Add(lot);
        }

        private static bool StillCrossed(List<Vector2> outline, List<RoadPolyline> roads)
        {
            var box = RoadBounds(outline);
            foreach (var road in roads)
            {
                if (road.pointsXZ == null || road.pointsXZ.Count < 2 || !box.Overlaps(RoadBounds(road.pointsXZ)))
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var a = road.pointsXZ[i - 1];
                    var b = road.pointsXZ[i];
                    var segment = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
                    if (box.Overlaps(segment) && RunsThrough(outline, a, b))
                        return true;
                }
            }
            return false;
        }

        /// <summary>The smallest extent of the outline perpendicular to any of its edges (its narrow width).</summary>
        public static float MinDepth(IReadOnlyList<Vector2> outline)
        {
            if (outline == null || outline.Count < 3)
                return 0f;
            var narrowest = float.MaxValue;
            for (var i = 0; i < outline.Count; i++)
            {
                var edge = outline[(i + 1) % outline.Count] - outline[i];
                var length = edge.magnitude;
                if (length <= 1e-6f)
                    continue;
                var normal = new Vector2(-edge.y, edge.x) / length;
                narrowest = Mathf.Min(narrowest, WidthAlong(outline, normal));
            }
            return narrowest == float.MaxValue ? 0f : narrowest;
        }

        private static float WidthAlong(IReadOnlyList<Vector2> outline, Vector2 normal)
        {
            var min = float.MaxValue;
            var max = float.MinValue;
            foreach (var point in outline)
            {
                var offset = Vector2.Dot(point, normal);
                min = Mathf.Min(min, offset);
                max = Mathf.Max(max, offset);
            }
            return max - min;
        }

        /// <summary>Trims fence runs off the final regional roads; a run with no piece left is dropped.</summary>
        public static (int trimmed, int dropped) TrimFenceRuns(List<float[][]> runs, List<RoadPolyline> roads)
        {
            var trimmed = 0;
            var dropped = 0;
            var rebuilt = new List<float[][]>(runs.Count);
            foreach (var run in runs)
            {
                var pieces = Trimmed(run, roads);
                if (pieces == null)
                {
                    rebuilt.Add(run);
                    continue;
                }
                if (pieces.Count > 0)
                    trimmed++;
                else
                    dropped++;
                rebuilt.AddRange(pieces);
            }
            runs.Clear();
            runs.AddRange(rebuilt);
            return (trimmed, dropped);
        }

        // null keeps the run unchanged: it is not near a road or no sample of it is on pavement.
        private static List<float[][]> Trimmed(float[][] run, List<RoadPolyline> roads)
        {
            if (run == null || run.Length < 2 || run[0] == null || run[^1] == null)
                return null;
            var a = new Vector2(run[0][0], run[0][1]);
            var b = new Vector2(run[^1][0], run[^1][1]);
            var nearby = Nearby(a, b, roads);
            if (nearby.Count == 0)
                return null;
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / FenceSampleMeters));
            var onPavement = new bool[steps + 1];
            var anyOnPavement = false;
            for (var step = 0; step <= steps; step++)
            {
                onPavement[step] = OnPavement(Vector2.Lerp(a, b, step / (float)steps), nearby);
                anyOnPavement |= onPavement[step];
            }
            return anyOnPavement ? Pieces(a, b, steps, onPavement) : null;
        }

        private static List<RoadPolyline> Nearby(Vector2 a, Vector2 b, List<RoadPolyline> roads)
        {
            var box = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y),
                Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            var nearby = new List<RoadPolyline>();
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                if (Expanded(box, road.widthMeters * 0.5f).Overlaps(RoadBounds(road.pointsXZ)))
                    nearby.Add(road);
            }
            return nearby;
        }

        private static bool OnPavement(Vector2 point, List<RoadPolyline> roads)
        {
            foreach (var road in roads)
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    if (PointSegmentDistance(point, road.pointsXZ[i - 1], road.pointsXZ[i]) < road.widthMeters * 0.5f)
                        return true;
            return false;
        }

        private static List<float[][]> Pieces(Vector2 a, Vector2 b, int steps, bool[] onPavement)
        {
            var pieces = new List<float[][]>();
            for (var step = 0; step <= steps;)
            {
                if (onPavement[step])
                {
                    step++;
                    continue;
                }
                var start = step;
                while (step <= steps && !onPavement[step])
                    step++;
                var first = Vector2.Lerp(a, b, start / (float)steps);
                var last = Vector2.Lerp(a, b, (step - 1) / (float)steps);
                if (Vector2.Distance(first, last) >= FencePieceMinMeters)
                    pieces.Add(new[] { new[] { first.x, first.y }, new[] { last.x, last.y } });
            }
            return pieces;
        }
    }
}
