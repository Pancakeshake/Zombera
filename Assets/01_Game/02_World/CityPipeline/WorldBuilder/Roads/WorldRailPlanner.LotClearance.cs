// WorldRailPlanner.LotClearance — keeps planned town lots off the rail corridor.
// The line is planned before the towns, so a lot the track would cross gives way to it.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRailPlanner
    {
        // Track centre to lot edge: single-track formation, cess and boundary fence.
        public const float LotClearanceMeters = 8f;

        // Runs once after every lot pass, so edge-lot top-up and later passes plan as if the line were absent.
        public static void KeepPlanOffRail(CityLotFlow.TownLotPlan plan, IReadOnlyList<(Vector2 A, Vector2 B)> rail)
        {
            for (var i = 0; i < plan.Planned.Count; i++)
            {
                var (block, lots) = plan.Planned[i];
                var kept = KeepLotsOffRail(new List<CityGroundLot>(lots), rail);
                if (kept.Count != lots.Count)
                    plan.Planned[i] = (block, kept);
            }
            plan.Lots = KeepLotsOffRail(plan.Lots, rail);
        }

        public static List<CityGroundLot> KeepLotsOffRail(List<CityGroundLot> lots,
            IReadOnlyList<(Vector2 A, Vector2 B)> rail)
        {
            if (rail == null || rail.Count == 0 || lots.Count == 0)
                return lots;
            var near = RailNear(rail, LotsRect(lots));
            if (near.Count == 0)
                return lots;
            return lots.FindAll(lot => !LotOnRail(LotPolygon(lot), near));
        }

        private static List<(Vector2 A, Vector2 B)> RailNear(IReadOnlyList<(Vector2 A, Vector2 B)> rail, Rect area)
        {
            var near = new List<(Vector2 A, Vector2 B)>();
            foreach (var segment in rail)
            {
                if (Overlaps(area, segment))
                    near.Add(segment);
            }
            return near;
        }

        private static Rect LotsRect(List<CityGroundLot> lots)
        {
            var rect = PolygonRect(LotPolygon(lots[0]));
            foreach (var lot in lots)
            {
                var r = PolygonRect(LotPolygon(lot));
                rect = Rect.MinMaxRect(Mathf.Min(rect.xMin, r.xMin), Mathf.Min(rect.yMin, r.yMin),
                    Mathf.Max(rect.xMax, r.xMax), Mathf.Max(rect.yMax, r.yMax));
            }
            return rect;
        }

        private static Vector2[] LotPolygon(CityGroundLot lot)
        {
            if (lot.Outline != null && lot.Outline.Length >= 3)
                return System.Array.ConvertAll(lot.Outline, p => new Vector2(p[0], p[1]));
            var b = lot.Bounds; // [minX, minZ, maxX, maxZ]
            return new[] { new Vector2(b[0], b[1]), new Vector2(b[2], b[1]), new Vector2(b[2], b[3]), new Vector2(b[0], b[3]) };
        }

        private static Rect PolygonRect(Vector2[] polygon)
        {
            Vector2 min = polygon[0], max = polygon[0];
            foreach (var p in polygon)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return Rect.MinMaxRect(min.x - LotClearanceMeters, min.y - LotClearanceMeters,
                max.x + LotClearanceMeters, max.y + LotClearanceMeters);
        }

        private static bool Overlaps(Rect area, (Vector2 A, Vector2 B) s) =>
            Mathf.Max(s.A.x, s.B.x) >= area.xMin && Mathf.Min(s.A.x, s.B.x) <= area.xMax &&
            Mathf.Max(s.A.y, s.B.y) >= area.yMin && Mathf.Min(s.A.y, s.B.y) <= area.yMax;

        internal static bool LotOnRail(Vector2[] polygon, List<(Vector2 A, Vector2 B)> rail)
        {
            var area = PolygonRect(polygon);
            foreach (var segment in rail)
            {
                if (Overlaps(area, segment) && SegmentNearPolygon(segment.A, segment.B, polygon))
                    return true;
            }
            return false;
        }

        private static bool SegmentNearPolygon(Vector2 a, Vector2 b, Vector2[] polygon)
        {
            if (InsidePolygon(a, polygon))
                return true;
            var limit = LotClearanceMeters * LotClearanceMeters;
            for (var i = 0; i < polygon.Length; i++)
            {
                var c = polygon[i];
                var d = polygon[(i + 1) % polygon.Length];
                if (SegmentsCross(a, b, c, d) || DistanceSq(c, a, b) < limit ||
                    DistanceSq(a, c, d) < limit || DistanceSq(b, c, d) < limit)
                    return true;
            }
            return false;
        }

        private static bool InsidePolygon(Vector2 p, Vector2[] polygon)
        {
            var inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                if ((polygon[i].y > p.y) != (polygon[j].y > p.y) &&
                    p.x < (polygon[j].x - polygon[i].x) * (p.y - polygon[i].y) / (polygon[j].y - polygon[i].y) + polygon[i].x)
                    inside = !inside;
            }
            return inside;
        }

        private static float DistanceSq(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (a + ab * t - p).sqrMagnitude;
        }
    }
}
