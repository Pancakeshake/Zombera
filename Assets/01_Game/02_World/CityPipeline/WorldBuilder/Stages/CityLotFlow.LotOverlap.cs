using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: blocks from different street sources can overlap (a block runs across a side street into
    // the next), so their lots overlap. Two buildings cannot share ground: the larger lot keeps it (P16 R21).
    public static partial class CityLotFlow
    {
        private const float LotOverlapMaxSquareMeters = 1f;

        public static int DropOverlappingLots(List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned)
        {
            if (planned == null) return 0;
            var all = new List<(int Entry, CityGroundLot Lot, Vector2[] Shape, Rect Box, float Area)>();
            for (var e = 0; e < planned.Count; e++)
                foreach (var lot in planned[e].Lots)
                    AddShape(all, e, lot);
            all.Sort((a, b) => b.Area.CompareTo(a.Area));
            var kept = new List<(int Entry, Vector2[] Shape, Rect Box)>();
            var dropped = new HashSet<CityGroundLot>();
            foreach (var lot in all)
            {
                if (OverlapsOtherBlock(kept, lot.Entry, lot.Shape, lot.Box)) dropped.Add(lot.Lot);
                else kept.Add((lot.Entry, lot.Shape, lot.Box));
            }
            if (dropped.Count == 0) return 0;
            for (var e = 0; e < planned.Count; e++)
                planned[e] = (planned[e].Block, Without(planned[e].Lots, dropped));
            return dropped.Count;
        }

        // P19: a later town sees earlier towns only through a 15 m claim mask (a cell counts when its centre is inside),
        // so a sliver under one cell gets through; a later town's lot on an earlier town's lot is dropped here.
        // shortcut: every lot is tested against every earlier lot box, so cost grows with towns x lots; add a grid if a seed slows.
        public static HashSet<CityGroundLot> DropLotsOnPriorTowns(List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned, IReadOnlyList<CityGroundLot> prior)
        {
            var dropped = new HashSet<CityGroundLot>();
            if (planned == null || prior == null || prior.Count == 0) return dropped;
            var earlier = new List<(int, CityGroundLot, Vector2[], Rect, float)>();
            foreach (var lot in prior) AddShape(earlier, -1, lot);
            var others = earlier.ConvertAll(o => (Entry: o.Item1, Shape: o.Item3, Box: o.Item4));
            var mine = new List<(int, CityGroundLot, Vector2[], Rect, float)>();
            for (var e = 0; e < planned.Count; e++)
                foreach (var lot in planned[e].Lots) AddShape(mine, e, lot);
            foreach (var (entry, lot, shape, box, _) in mine)
                if (OverlapsOtherBlock(others, entry, shape, box)) dropped.Add(lot);
            if (dropped.Count == 0) return dropped;
            for (var e = 0; e < planned.Count; e++)
                planned[e] = (planned[e].Block, Without(planned[e].Lots, dropped));
            return dropped;
        }

        private static void AddShape(List<(int, CityGroundLot, Vector2[], Rect, float)> all, int entry, CityGroundLot lot)
        {
            var shape = LotShape(lot);
            if (shape == null) return;
            var box = Rect.MinMaxRect(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            foreach (var p in shape)
                box = Rect.MinMaxRect(Mathf.Min(box.xMin, p.x), Mathf.Min(box.yMin, p.y), Mathf.Max(box.xMax, p.x), Mathf.Max(box.yMax, p.y));
            all.Add((entry, lot, shape, box, CityPolygonMath.ComputePolygonArea(shape)));
        }

        // The outline when there is one; a lot with an empty outline (a school field) still covers its bounds.
        private static Vector2[] LotShape(CityGroundLot lot)
        {
            if (lot.Outline != null && lot.Outline.Length >= 3)
            {
                var shape = new Vector2[lot.Outline.Length];
                for (var i = 0; i < shape.Length; i++) shape[i] = new Vector2(lot.Outline[i][0], lot.Outline[i][1]);
                return shape;
            }
            var b = lot.Bounds;
            if (b == null || b.Length < 4) return null;
            return new[] { new Vector2(b[0], b[1]), new Vector2(b[2], b[1]), new Vector2(b[2], b[3]), new Vector2(b[0], b[3]) };
        }

        private static bool OverlapsOtherBlock(List<(int Entry, Vector2[] Shape, Rect Box)> kept, int entry, Vector2[] shape, Rect box)
        {
            foreach (var other in kept)
            {
                if (other.Entry == entry || !other.Box.Overlaps(box)) continue;
                if (CityPolygonMath.ComputePolygonArea(ClipConvex(shape, other.Shape)) > LotOverlapMaxSquareMeters) return true;
            }
            return false;
        }

        private static IReadOnlyList<CityGroundLot> Without(IReadOnlyList<CityGroundLot> lots, HashSet<CityGroundLot> dropped)
        {
            var left = new List<CityGroundLot>(lots.Count);
            foreach (var lot in lots)
                if (!dropped.Contains(lot)) left.Add(lot);
            return left.Count == lots.Count ? lots : left;
        }

        // shortcut: Sutherland-Hodgman is exact only for a convex clipper; lot outlines are rectangles/trapezoids today.
        private static List<Vector2> ClipConvex(Vector2[] subject, Vector2[] clipper)
        {
            var sign = SignedArea(clipper) > 0f ? 1f : -1f;
            var output = new List<Vector2>(subject);
            for (var i = 0; i < clipper.Length && output.Count > 0; i++)
                output = ClipEdge(output, clipper[(i + clipper.Length - 1) % clipper.Length], clipper[i], sign);
            return output;
        }

        private static List<Vector2> ClipEdge(List<Vector2> source, Vector2 a, Vector2 b, float sign)
        {
            var result = new List<Vector2>(source.Count + 2);
            for (var j = 0; j < source.Count; j++)
            {
                var p = source[(j + source.Count - 1) % source.Count];
                var q = source[j];
                float sp = Side(a, b, p, sign), sq = Side(a, b, q, sign);
                if (sp >= 0f != sq >= 0f) result.Add(Vector2.Lerp(p, q, sp / (sp - sq)));
                if (sq >= 0f) result.Add(q);
            }
            return result;
        }

        private static float Side(Vector2 a, Vector2 b, Vector2 p, float sign) =>
            sign * ((b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x));

        private static float SignedArea(Vector2[] polygon)
        {
            var area = 0f;
            for (var i = 0; i < polygon.Length; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Length];
                area += a.x * b.y - b.x * a.y;
            }
            return area;
        }
    }
}
