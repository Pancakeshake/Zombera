using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // R140: a settlement lays its streets and lots only on ground no earlier settlement holds.
    // The earlier settlement's final lots and streets are passed in; the later one stops at the
    // 12 m lot gap. The file order of the sites list is the fixed order, not thread timing.
    public static partial class CityStreetFirstLayout
    {
        private const float SettlementLotGapMeters = 12f;
        private const float ClaimCellMeters = 50f;

        /// <summary>Ground an earlier settlement kept this seed: final lots and streets.</summary>
        public sealed class SettlementGround
        {
            public List<Vector2[]> Lots { get; } = new();
            public List<StreetGround> Streets { get; } = new();
        }

        public sealed class StreetGround
        {
            public Vector2[] Points { get; set; } = Array.Empty<Vector2>();
            public float HalfWidth { get; set; }
        }

        private sealed partial class Surface
        {
            private ClaimIndex _claims;

            private void BuildClaims(IReadOnlyList<SettlementGround> prior)
            {
                var area = Rect.MinMaxRect(Origin.x, Origin.y, Origin.x + Width * Cell,
                    Origin.y + Height * Cell);
                _claims = prior == null || prior.Count == 0 ? null : new ClaimIndex(prior, area);
            }

            public bool ClaimsClear(Vector2[] shape) => _claims == null || _claims.ShapeClear(shape);

            public bool BlockClear(Vector2 centre, Vector2 u, Vector2 v, float half) =>
                ClaimsClear(Corners(centre, u, v, half));
        }

        /// <summary>Lots and streets of the settlements already laid, in a 50 m lookup grid.</summary>
        private sealed class ClaimIndex
        {
            private readonly List<Vector2[]> _lots = new();
            private readonly List<StreetGround> _streets = new();
            private readonly Dictionary<long, List<int>> _lotCells = new();
            private readonly Dictionary<long, List<int>> _streetCells = new();

            public ClaimIndex(IReadOnlyList<SettlementGround> grounds, Rect area)
            {
                var near = Expand(area, SettlementLotGapMeters + TownBandMeters + ClaimCellMeters);
                for (var g = 0; g < grounds.Count; g++)
                {
                    var ground = grounds[g];
                    for (var i = 0; i < ground.Lots.Count; i++)
                    {
                        var box = BoundsOf(ground.Lots[i]);
                        if (!Touches(near, box))
                            continue;
                        Add(_lotCells, box, SettlementLotGapMeters, _lots.Count);
                        _lots.Add(ground.Lots[i]);
                    }

                    for (var i = 0; i < ground.Streets.Count; i++)
                    {
                        var street = ground.Streets[i];
                        if (street.Points.Length < 2)
                            continue;
                        var box = PolylineBounds(street.Points);
                        if (!Touches(near, box))
                            continue;
                        Add(_streetCells, box, Mathf.Max(2f, street.HalfWidth), _streets.Count);
                        _streets.Add(street);
                    }
                }
            }

            /// <summary>A street or lot shape (quad, block edge, or one segment) is clear of all claims.</summary>
            public bool ShapeClear(Vector2[] shape)
            {
                if (shape == null || shape.Length < 2)
                    return true;
                var box = BoundsOf(shape);
                var lots = new HashSet<int>();
                Collect(_lotCells, Expand(box, SettlementLotGapMeters), lots);
                foreach (var index in lots)
                    if (!LotClear(_lots[index], shape))
                        return false;
                var streets = new HashSet<int>();
                Collect(_streetCells, box, streets);
                foreach (var index in streets)
                    if (!StreetClear(_streets[index], shape))
                        return false;
                return true;
            }

            private static bool LotClear(Vector2[] lot, Vector2[] shape)
            {
                for (var i = 0; i < shape.Length; i++)
                {
                    var a = shape[i];
                    var b = shape[(i + 1) % shape.Length];
                    if (SegmentLotDistance(a, b, lot) < SettlementLotGapMeters)
                        return false;
                }

                for (var i = 0; i < shape.Length; i++)
                    if (PointInPoly(shape[i], lot))
                        return false;
                for (var i = 0; i < lot.Length; i++)
                    if (PointInPoly(lot[i], shape))
                        return false;
                return true;
            }

            private bool StreetClear(StreetGround street, Vector2[] shape)
            {
                var half = Mathf.Max(0f, street.HalfWidth);
                for (var i = 0; i < shape.Length; i++)
                {
                    var a = shape[i];
                    var b = shape[(i + 1) % shape.Length];
                    for (var s = 1; s < street.Points.Length; s++)
                        if (SegmentDistance(a, b, street.Points[s - 1], street.Points[s]) < half)
                            return false;
                    if (PolylineDistance(a, street.Points) < half ||
                        PolylineDistance(b, street.Points) < half)
                        return false;
                }

                for (var s = 0; s < street.Points.Length; s++)
                    if (PointInPoly(street.Points[s], shape))
                        return false;
                return true;
            }

            private static float SegmentLotDistance(Vector2 a, Vector2 b, Vector2[] lot)
            {
                if (PointInPoly(a, lot) || PointInPoly(b, lot))
                    return 0f;
                var best = float.MaxValue;
                for (var i = 0; i < lot.Length; i++)
                    best = Mathf.Min(best, SegmentDistance(a, b, lot[i], lot[(i + 1) % lot.Length]));
                return best;
            }

            private static float SegmentDistance(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
            {
                if (SegmentsCross(a, b, c, d))
                    return 0f;
                return Mathf.Min(Mathf.Min(PointSegmentDistance(a, c, d), PointSegmentDistance(b, c, d)),
                    Mathf.Min(PointSegmentDistance(c, a, b), PointSegmentDistance(d, a, b)));
            }

            private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
            {
                var o1 = Cross(a, b, c);
                var o2 = Cross(a, b, d);
                var o3 = Cross(c, d, a);
                var o4 = Cross(c, d, b);
                return o1 * o2 < 0f && o3 * o4 < 0f;
            }

            private static float Cross(Vector2 a, Vector2 b, Vector2 c) =>
                (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

            private static float PointSegmentDistance(Vector2 p, Vector2 a, Vector2 b)
            {
                var delta = b - a;
                var length = delta.sqrMagnitude;
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, delta) / length);
                return Vector2.Distance(p, a + delta * t);
            }

            private static float PolylineDistance(Vector2 p, Vector2[] points)
            {
                var best = float.MaxValue;
                for (var i = 1; i < points.Length; i++)
                    best = Mathf.Min(best, PointSegmentDistance(p, points[i - 1], points[i]));
                return best;
            }

            private static bool PointInPoly(Vector2 p, Vector2[] poly)
            {
                var inside = false;
                for (var i = 0; i < poly.Length; i++)
                {
                    var a = poly[i];
                    var b = poly[(i + 1) % poly.Length];
                    if ((a.y > p.y) != (b.y > p.y) &&
                        p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                        inside = !inside;
                }
                return inside;
            }

            private static Rect PolylineBounds(Vector2[] points)
            {
                var min = points[0];
                var max = points[0];
                for (var i = 1; i < points.Length; i++)
                {
                    min = Vector2.Min(min, points[i]);
                    max = Vector2.Max(max, points[i]);
                }
                return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            }

            private static void Add(Dictionary<long, List<int>> cells, Rect box, float by, int index)
            {
                var expanded = Expand(box, by);
                var x0 = Mathf.FloorToInt(expanded.xMin / ClaimCellMeters);
                var x1 = Mathf.FloorToInt(expanded.xMax / ClaimCellMeters);
                var z0 = Mathf.FloorToInt(expanded.yMin / ClaimCellMeters);
                var z1 = Mathf.FloorToInt(expanded.yMax / ClaimCellMeters);
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var key = ((long)x << 32) ^ (uint)z;
                    if (!cells.TryGetValue(key, out var list))
                        cells[key] = list = new List<int>();
                    list.Add(index);
                }
            }

            private static void Collect(Dictionary<long, List<int>> cells, Rect box, HashSet<int> into)
            {
                var x0 = Mathf.FloorToInt(box.xMin / ClaimCellMeters);
                var x1 = Mathf.FloorToInt(box.xMax / ClaimCellMeters);
                var z0 = Mathf.FloorToInt(box.yMin / ClaimCellMeters);
                var z1 = Mathf.FloorToInt(box.yMax / ClaimCellMeters);
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var key = ((long)x << 32) ^ (uint)z;
                    if (!cells.TryGetValue(key, out var list))
                        continue;
                    for (var i = 0; i < list.Count; i++)
                        into.Add(list[i]);
                }
            }

            private static Rect Expand(Rect rect, float by) =>
                Rect.MinMaxRect(rect.xMin - by, rect.yMin - by, rect.xMax + by, rect.yMax + by);

            private static bool Touches(Rect a, Rect b) =>
                a.xMin <= b.xMax && b.xMin <= a.xMax && a.yMin <= b.yMax && b.yMin <= a.yMax;
        }
    }
}
