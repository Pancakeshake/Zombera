using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // P16 R15: the side-street, join and water passes run after the lots are planned, so 4,061 lot outlines (2,460 of them
    // built) had a street through them and their fence lines ran across it (review Q7, P16-R14). A crossed lot is cut back
    // to the side of the street its building stands on.
    public static partial class CityLotFlow
    {
        // A street this far inside an outline runs through the lot, not along its frontage.
        private const float LotCrossingDepthMeters = 3f;

        // P16 R16: block faces are not inset by the street half-width, so 28,078 lots had a front corner inside the street
        // surface and their side fences ended in the pavement. A lot corner this far inside the surface is trimmed to its edge.
        private const float LotIntrusionMeters = 0.5f;

        /// <summary>Cuts each lot outline a street runs through back to the street side its building (or, for an empty lot,
        /// its centre) is on. Returns the cut outlines keyed by the lot bounds, for fence records planned from the old ones.</summary>
        public static Dictionary<(float, float, float, float), Vector2[]> ClipLotsToStreets(IEnumerable<CityGroundLot> lots,
            List<RoadPolyline> roads)
        {
            var cut = new Dictionary<(float, float, float, float), Vector2[]>();
            foreach (var lot in lots)
            {
                var outline = LotOutline(lot);
                if (!ClipLot(ref outline, lot, roads))
                    continue;
                lot.Outline = outline.ConvertAll(p => new[] { p.x, p.y }).ToArray();
                cut[(lot.Bounds[0], lot.Bounds[1], lot.Bounds[2], lot.Bounds[3])] = outline.ToArray();
            }
            return cut;
        }

        private static bool ClipLot(ref List<Vector2> outline, CityGroundLot lot, List<RoadPolyline> roads)
        {
            var box = RoadBounds(outline);
            var changed = false;
            foreach (var road in roads)
            {
                if (road.isOrganicRiverBridge || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                // A street beside the lot reaches it with its surface, not its centreline.
                var reach = Expanded(box, road.widthMeters * 0.5f);
                if (!reach.Overlaps(RoadBounds(road.pointsXZ)))
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    if (reach.Overlaps(Rect.MinMaxRect(Mathf.Min(road.pointsXZ[i - 1].x, road.pointsXZ[i].x),
                            Mathf.Min(road.pointsXZ[i - 1].y, road.pointsXZ[i].y), Mathf.Max(road.pointsXZ[i - 1].x, road.pointsXZ[i].x),
                            Mathf.Max(road.pointsXZ[i - 1].y, road.pointsXZ[i].y))))
                        changed |= ClipAtStreet(ref outline, lot, road.pointsXZ, i, road.widthMeters * 0.5f);
            }
            return changed;
        }

        private static List<Vector2> LotOutline(CityGroundLot lot)
        {
            if (lot.Outline != null && lot.Outline.Length >= 3)
                return new List<Vector2>(System.Array.ConvertAll(lot.Outline, p => new Vector2(p[0], p[^1])));
            var b = lot.Bounds;
            return new List<Vector2> { new(b[0], b[1]), new(b[2], b[1]), new(b[2], b[3]), new(b[0], b[3]) };
        }

        private static bool ClipAtStreet(ref List<Vector2> outline, CityGroundLot lot, List<Vector2> street, int i, float halfWidth)
        {
            var a = street[i - 1];
            var b = street[i];
            var through = RunsThrough(outline, a, b);
            if (!through && !Intrudes(outline, a, b, halfWidth))
                return false;
            var normal = new Vector2(a.y - b.y, b.x - a.x).normalized;
            var keep = KeptSide(outline, lot, a, normal, halfWidth);
            if (keep == 0f || !through && !CutNearStreet(outline, street, a, normal * keep, halfWidth))
                return false;
            var clipped = ClipHalfPlane(outline, a, normal * keep, halfWidth);
            if (clipped.Count < 3)
                return false;
            outline = clipped;
            return true;
        }

        private static bool RunsThrough(List<Vector2> outline, Vector2 a, Vector2 b)
        {
            var samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 2f));
            for (var s = 0; s <= samples; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)samples);
                if (InsideOutline(point, outline) && OutlineDistance(point, outline) > LotCrossingDepthMeters)
                    return true;
            }
            return false;
        }

        private static bool Intrudes(List<Vector2> outline, Vector2 a, Vector2 b, float halfWidth)
        {
            // P16 R16e: an edge can cross the street surface with every corner clear (a street across a lot corner).
            var reach = halfWidth - LotIntrusionMeters;
            for (var i = 0; i < outline.Count; i++)
            {
                var p = outline[i];
                var q = outline[(i + 1) % outline.Count];
                if (PointSegmentDistance(p, a, b) < reach || PointSegmentDistance(a, p, q) < reach
                    || PointSegmentDistance(b, p, q) < reach || CrossesInclusive(p, q, a, b, out _))
                    return true;
            }
            return false;
        }

        // The trim stays at the street: every corner it removes lies within the street surface (plus a metre), never one
        // the segment's extended line would slice off past a bend or a street end.
        private static bool CutNearStreet(List<Vector2> outline, List<Vector2> street, Vector2 a, Vector2 normal, float halfWidth)
        {
            foreach (var p in outline)
                if (Vector2.Dot(p - a, normal) < halfWidth && StreetDistance(p, street) > halfWidth + 1f)
                    return false;
            return true;
        }

        private static float StreetDistance(Vector2 point, List<Vector2> street)
        {
            var best = float.MaxValue;
            for (var i = 1; i < street.Count; i++)
                best = Mathf.Min(best, PointSegmentDistance(point, street[i - 1], street[i]));
            return best;
        }

        // +1 or -1 for the side of the street line to keep; 0 when the building straddles the street or the lot centre is on it.
        private static float KeptSide(List<Vector2> outline, CityGroundLot lot, Vector2 a, Vector2 normal, float halfWidth)
        {
            if (lot.Building == null || lot.Building.Length == 0)
            {
                var centre = Vector2.zero;
                foreach (var p in outline)
                    centre += p / outline.Count;
                var offset = Vector2.Dot(centre - a, normal);
                return Mathf.Abs(offset) < halfWidth ? 0f : Mathf.Sign(offset);
            }
            var side = Mathf.Sign(Vector2.Dot(new Vector2(lot.Building[0][0], lot.Building[0][^1]) - a, normal));
            foreach (var p in lot.Building)
                if (side * Vector2.Dot(new Vector2(p[0], p[^1]) - a, normal) < halfWidth)
                    return 0f;
            return side;
        }

        // Sutherland-Hodgman: the part of the outline at least halfWidth on the normal's side of the line through a.
        private static List<Vector2> ClipHalfPlane(List<Vector2> outline, Vector2 a, Vector2 normal, float halfWidth)
        {
            var result = new List<Vector2>(outline.Count + 2);
            for (var i = 0; i < outline.Count; i++)
            {
                var p = outline[i];
                var q = outline[(i + 1) % outline.Count];
                var dp = Vector2.Dot(p - a, normal) - halfWidth;
                var dq = Vector2.Dot(q - a, normal) - halfWidth;
                if (dp >= 0f)
                    result.Add(p);
                if (dp >= 0f != dq >= 0f)
                    result.Add(Vector2.Lerp(p, q, dp / (dp - dq)));
            }
            return result;
        }
    }
}
