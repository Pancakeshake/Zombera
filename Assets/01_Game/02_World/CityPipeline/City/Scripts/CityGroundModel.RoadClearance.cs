// CityGroundModel.RoadClearance: R49 (P15), after every town exists no building may stand on a road.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        public const float RoadClearanceMarginMeters = 1f;
        private const float ClearanceBucketMeters = 32f;
        private static readonly float[] ClearanceCuts = { 0.15f, 0.3f, 0.45f, 0.6f };
        public static int ClearRoadFootprints(IReadOnlyList<RoadPolyline> roads, IEnumerable<CityGroundLot> lots,
            out int dropped)
        {
            dropped = 0;
            if (roads == null || lots == null)
                return 0;
            var index = new ClearanceIndex(roads);
            var shrunk = 0;
            foreach (var lot in lots)
            {
                if (lot?.Building is not { Length: >= 3 } building)
                    continue;
                if (index.IsClear(FootprintPoints(building)))
                    continue;
                if (building.Length != 4 || !TryTrim(building, index, MinTrimCoverage * LotArea(lot), out var trimmed))
                {
                    Drop(lot);
                    dropped++;
                    continue;
                }
                lot.Building = trimmed;
                shrunk++;
            }
            return shrunk;
        }
        // A trimmed house under 10% of its lot is not a house lot (lotCoverage's floor): drop it instead.
        private const float MinTrimCoverage = 0.10f;

        private static float LotArea(CityGroundLot lot)
        {
            if (lot.Outline is { Length: >= 3 } outline)
                return OutlineArea(outline);
            var b = lot.Bounds;
            return b is { Length: 4 } ? Mathf.Abs((b[2] - b[0]) * (b[3] - b[1])) : 0f;
        }

        private static float OutlineArea(IReadOnlyList<float[]> polygon)
        {
            var sum = 0f;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
                sum += polygon[j][0] * polygon[i][1] - polygon[i][0] * polygon[j][1];
            return Mathf.Abs(sum) * 0.5f;
        }

        private static bool TryTrim(float[][] building, ClearanceIndex index, float minArea, out float[][] trimmed)
        {
            trimmed = null;
            var p0 = Point(building[0]);
            var p1 = Point(building[1]);
            var p3 = Point(building[3]);
            for (var c = 0; c < ClearanceCuts.Length; c++)
            for (var cut = 0; cut < 8; cut++)
            {
                var candidate = CutQuad(p0, p1, p3, ClearanceCuts[c], ClearanceCutSides[cut]);
                if (candidate == null || Vector2.Distance(candidate[0], candidate[1]) * Vector2.Distance(candidate[1], candidate[2]) < minArea || !index.IsClear(candidate))
                    continue;
                trimmed = new[] { Pack(candidate[0]), Pack(candidate[1]), Pack(candidate[2]), Pack(candidate[3]) };
                return true;
            }
            return false;
        }
        // Bits: 1 cuts u0, 2 cuts u1, 4 cuts v0, 8 cuts v1; one-side cuts first, then corner cuts.
        private static readonly int[] ClearanceCutSides = { 1, 2, 4, 8, 1 | 4, 1 | 8, 2 | 4, 2 | 8 };

        private static List<Vector2> CutQuad(Vector2 p0, Vector2 p1, Vector2 p3, float t, int sides)
        {
            var u0 = (sides & 1) != 0 ? t : 0f;
            var u1 = (sides & 2) != 0 ? 1f - t : 1f;
            var v0 = (sides & 4) != 0 ? t : 0f;
            var v1 = (sides & 8) != 0 ? 1f - t : 1f;
            var a = Map(p0, p1, p3, u0, v0);
            var b = Map(p0, p1, p3, u1, v0);
            var c = Map(p0, p1, p3, u1, v1);
            var d = Map(p0, p1, p3, u0, v1);
            var shortest = Mathf.Min(Mathf.Min(Vector2.Distance(a, b), Vector2.Distance(b, c)),
                Mathf.Min(Vector2.Distance(c, d), Vector2.Distance(d, a)));
            return shortest < MinFootprintSideMeters ? null : new List<Vector2>(4) { a, b, c, d };
        }

        private static Vector2 Map(Vector2 p0, Vector2 p1, Vector2 p3, float u, float v) =>
            p0 + (p1 - p0) * u + (p3 - p0) * v;
        private static Vector2 Point(float[] point) => new Vector2(point[0], point[1]);
        private static float[] Pack(Vector2 point) => new[] { point.x, point.y };

        private sealed class ClearanceIndex
        {
            private readonly List<(Vector2 A, Vector2 B, float Clearance)> _segments = new();
            private readonly Dictionary<long, List<int>> _buckets = new();

            public ClearanceIndex(IReadOnlyList<RoadPolyline> roads)
            {
                foreach (var road in roads)
                {
                    var points = road?.pointsXZ;
                    if (points == null || points.Count < 2)
                        continue;
                    // A zero width is the same unknown 6 m street the ground model already uses.
                    var half = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f);
                    var clearance = half + RoadClearanceMarginMeters;
                    for (var i = 1; i < points.Count; i++)
                        Add(points[i - 1], points[i], clearance);
                }
            }
            public bool IsClear(List<Vector2> polygon)
            {
                var bounds = BoundsOf(polygon);
                for (var bx = Bucket(bounds.xMin); bx <= Bucket(bounds.xMax); bx++)
                for (var bz = Bucket(bounds.yMin); bz <= Bucket(bounds.yMax); bz++)
                    if (_buckets.TryGetValue(Key(bx, bz), out var list) && !BucketClear(polygon, list))
                        return false;
                return true;
            }
            private bool BucketClear(List<Vector2> polygon, List<int> list)
            {
                foreach (var id in list)
                {
                    var segment = _segments[id];
                    if (PolygonSegmentDistance(polygon, segment.A, segment.B) < segment.Clearance)
                        return false;
                }
                return true;
            }

            private void Add(Vector2 a, Vector2 b, float clearance)
            {
                _segments.Add((a, b, clearance));
                var id = _segments.Count - 1;
                var min = Vector2.Min(a, b) - Vector2.one * clearance;
                var max = Vector2.Max(a, b) + Vector2.one * clearance;
                for (var bx = Bucket(min.x); bx <= Bucket(max.x); bx++)
                for (var bz = Bucket(min.y); bz <= Bucket(max.y); bz++)
                {
                    var key = Key(bx, bz);
                    if (!_buckets.TryGetValue(key, out var list)) _buckets[key] = list = new List<int>();
                    list.Add(id);
                }
            }

            private static int Bucket(float value) => Mathf.FloorToInt(value / ClearanceBucketMeters);
            private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
        }

        private static float PolygonSegmentDistance(IReadOnlyList<Vector2> polygon, Vector2 a, Vector2 b)
        {
            if (Inside(a, polygon) || Inside(b, polygon))
                return 0f;
            var best = float.MaxValue;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var c = polygon[j]; var d = polygon[i];
                if (Cross(a, b, c) * Cross(a, b, d) < 0f && Cross(c, d, a) * Cross(c, d, b) < 0f)
                    return 0f;
                best = Mathf.Min(best, Mathf.Min(DistanceToSegment(a, c, d),
                    Mathf.Min(DistanceToSegment(b, c, d), DistanceToSegment(d, a, b))));
            }
            return best;
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 point) =>
            (b.x - a.x) * (point.y - a.y) - (b.y - a.y) * (point.x - a.x);
    }
}
