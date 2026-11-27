// CityGroundModel.RegionalSites: regional sites are planned before town lots, so a lot gives way to the ground a site holds.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        /// <summary>Lots whose outline overlaps any regional site outline.</summary>
        public static HashSet<CityGroundLot> RegionalSiteLots(IReadOnlyList<Vector2[]> sites, IEnumerable<CityGroundLot> lots)
        {
            var held = new HashSet<CityGroundLot>();
            if (sites == null || sites.Count == 0)
                return held;
            foreach (var lot in lots)
                if (lot.Outline is { Length: >= 3 } && OverlapsAnySite(ToPoints(lot.Outline), sites))
                    held.Add(lot);
            return held;
        }

        private static bool OverlapsAnySite(Vector2[] lot, IReadOnlyList<Vector2[]> sites)
        {
            var bounds = BoundsOf(lot);
            foreach (var site in sites)
                if (site is { Length: >= 3 } && bounds.Overlaps(BoundsOf(site)) && OutlinesOverlap(lot, site))
                    return true;
            return false;
        }

        internal static bool OutlinesOverlap(Vector2[] a, Vector2[] b)
        {
            if (ContainsAny(a, b) || ContainsAny(b, a))
                return true;
            for (var i = 0; i < a.Length; i++)
            for (var j = 0; j < b.Length; j++)
                if (SegmentsCross(a[i], a[(i + 1) % a.Length], b[j], b[(j + 1) % b.Length]))
                    return true;
            return false;
        }

        private static bool ContainsAny(Vector2[] polygon, Vector2[] points)
        {
            foreach (var point in points)
                if (Inside(polygon, point))
                    return true;
            return false;
        }

        private static bool Inside(Vector2[] polygon, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y) && point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float Side(Vector2 p, Vector2 q, Vector2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
            return Side(a, b, c) * Side(a, b, d) < 0f && Side(c, d, a) * Side(c, d, b) < 0f;
        }

        private static Vector2[] ToPoints(float[][] outline)
        {
            var points = new Vector2[outline.Length];
            for (var i = 0; i < outline.Length; i++)
                points[i] = new Vector2(outline[i][0], outline[i][1]);
            return points;
        }

        private static Rect BoundsOf(Vector2[] points)
        {
            var min = points[0];
            var max = points[0];
            foreach (var point in points)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }
}
