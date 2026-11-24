#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private sealed class RoofCutPiece
        {
            internal int Plane;
            internal int Ls;
            internal int Lt;
            internal List<Vector2> Polygon;
            internal bool Merged;
        }

        private static void EmitRoofCuts(
            LayoutPlan plan, LayoutRoof roof, RoofLocalFrame[] local, List<RoofCutPiece> cuts,
            out List<LayoutKitPlacement> placements)
        {
            MergeRoofCutCells(cuts);
            MergeRoofCutSlivers(plan, local, cuts);
            placements = new List<LayoutKitPlacement>(cuts.Count);
            foreach (var piece in cuts)
            {
                if (piece.Merged)
                    continue;
                AddRoofCut(plan, roof, piece.Plane, local[piece.Plane], piece.Ls, piece.Lt,
                    piece.Polygon, placements);
            }
        }

        /// <summary>
        ///     Pieces in one cell on one plane whose union is convex are one cut. The triangulation
        ///     diagonal is the usual pair; a partly covered edge cell becomes its covered polygon.
        /// </summary>
        private static void MergeRoofCutCells(List<RoofCutPiece> cuts)
        {
            for (var i = 0; i < cuts.Count; i++)
            {
                if (cuts[i].Merged)
                    continue;
                var changed = true;
                while (changed)
                {
                    changed = false;
                    for (var j = i + 1; j < cuts.Count; j++)
                    {
                        if (cuts[j].Merged || cuts[j].Plane != cuts[i].Plane ||
                            cuts[j].Ls != cuts[i].Ls || cuts[j].Lt != cuts[i].Lt)
                            continue;
                        if (!TryUnionRoofPolygons(cuts[i].Polygon, cuts[j].Polygon, out var union) ||
                            !IsRoofPolygonConvex(union))
                            continue;
                        cuts[i].Polygon = union;
                        cuts[j].Merged = true;
                        changed = true;
                    }
                }
            }
        }

        private static bool IsRoofPolygonConvex(List<Vector2> polygon)
        {
            var positive = false;
            var known = false;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[(i + polygon.Count - 1) % polygon.Count];
                var b = polygon[i];
                var c = polygon[(i + 1) % polygon.Count];
                var cross = PlanCross(b - a, c - b);
                if (Math.Abs(cross) <= 1e-6f)
                    continue;
                var sign = cross > 0f;
                if (!known)
                {
                    positive = sign;
                    known = true;
                }
                else if (sign != positive)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     A piece under the setting is absorbed by the same-plane piece sharing the longest edge.
        ///     A sliver with no such neighbour is kept; the roof checker reports it.
        /// </summary>
        private static void MergeRoofCutSlivers(
            LayoutPlan plan, RoofLocalFrame[] local, List<RoofCutPiece> cuts)
        {
            if (plan.RoofCutMinPiece <= 0f)
                return;
            // A union can still be short of the minimum; absorb it again while it has a neighbour.
            var merged = true;
            while (merged)
            {
                merged = false;
                for (var i = 0; i < cuts.Count; i++)
                {
                    var piece = cuts[i];
                    if (piece.Merged ||
                        !IsRoofCutSliver(piece.Polygon, local[piece.Plane], plan.RoofCutMinPiece))
                        continue;
                    var target = FindRoofCutNeighbour(cuts, i);
                    if (target < 0 ||
                        !TryUnionRoofPolygons(cuts[target].Polygon, piece.Polygon, out var union))
                        continue;
                    cuts[target].Polygon = union;
                    piece.Merged = true;
                    merged = true;
                }
            }
        }

        private static bool IsRoofCutSliver(
            List<Vector2> polygon, RoofLocalFrame frame, float minPiece)
        {
            var minS = float.MaxValue;
            var minT = float.MaxValue;
            var maxS = float.MinValue;
            var maxT = float.MinValue;
            foreach (var point in polygon)
            {
                var s = PlanDot(point, frame.Eave);
                var t = PlanDot(point, frame.Up);
                minS = Mathf.Min(minS, s);
                minT = Mathf.Min(minT, t);
                maxS = Mathf.Max(maxS, s);
                maxT = Mathf.Max(maxT, t);
            }

            return Mathf.Min(maxS - minS, maxT - minT) < minPiece - 1e-4f;
        }

        private static int FindRoofCutNeighbour(List<RoofCutPiece> cuts, int index)
        {
            var best = -1;
            var bestLength = 1e-4f;
            for (var other = 0; other < cuts.Count; other++)
            {
                if (other == index || cuts[other].Merged ||
                    cuts[other].Plane != cuts[index].Plane)
                    continue;
                var length = RoofSharedEdgeLength(cuts[index].Polygon, cuts[other].Polygon);
                if (length <= bestLength)
                    continue;
                bestLength = length;
                best = other;
            }

            return best;
        }

        private static float RoofSharedEdgeLength(List<Vector2> first, List<Vector2> second)
        {
            var best = 0f;
            for (var i = 0; i < first.Count; i++)
            {
                var a0 = first[i];
                var a1 = first[(i + 1) % first.Count];
                var aEdge = a1 - a0;
                var aLength = aEdge.magnitude;
                if (aLength < 1e-6f)
                    continue;
                var aUnit = aEdge / aLength;
                for (var j = 0; j < second.Count; j++)
                {
                    var b0 = second[j];
                    var b1 = second[(j + 1) % second.Count];
                    var bEdge = b1 - b0;
                    var bLength = bEdge.magnitude;
                    if (bLength < 1e-6f ||
                        Math.Abs(PlanCross(aUnit, bEdge / bLength)) > 1e-4f ||
                        Math.Abs(PlanCross(aUnit, b0 - a0)) > 1e-4f)
                        continue;
                    var s0 = PlanDot(a0, aUnit);
                    var s1 = PlanDot(a1, aUnit);
                    var t0 = PlanDot(b0, aUnit);
                    var t1 = PlanDot(b1, aUnit);
                    var overlap = Mathf.Min(Mathf.Max(s0, s1), Mathf.Max(t0, t1)) -
                                  Mathf.Max(Mathf.Min(s0, s1), Mathf.Min(t0, t1));
                    if (overlap > best)
                        best = overlap;
                }
            }

            return best;
        }

        private static bool TryRoofSharedEdge(
            List<Vector2> first, List<Vector2> second, out Vector2 p0, out Vector2 p1)
        {
            p0 = p1 = Vector2.zero;
            var best = 1e-4f;
            var found = false;
            for (var i = 0; i < first.Count; i++)
            {
                var a0 = first[i];
                var a1 = first[(i + 1) % first.Count];
                var aEdge = a1 - a0;
                var aLength = aEdge.magnitude;
                if (aLength < 1e-6f)
                    continue;
                var aUnit = aEdge / aLength;
                for (var j = 0; j < second.Count; j++)
                {
                    var b0 = second[j];
                    var b1 = second[(j + 1) % second.Count];
                    var bEdge = b1 - b0;
                    var bLength = bEdge.magnitude;
                    if (bLength < 1e-6f ||
                        Math.Abs(PlanCross(aUnit, bEdge / bLength)) > 1e-4f ||
                        Math.Abs(PlanCross(aUnit, b0 - a0)) > 1e-4f)
                        continue;
                    var s0 = PlanDot(a0, aUnit);
                    var s1 = PlanDot(a1, aUnit);
                    var t0 = PlanDot(b0, aUnit);
                    var t1 = PlanDot(b1, aUnit);
                    var lo = Mathf.Max(Mathf.Min(s0, s1), Mathf.Min(t0, t1));
                    var hi = Mathf.Min(Mathf.Max(s0, s1), Mathf.Max(t0, t1));
                    if (hi - lo <= best)
                        continue;
                    best = hi - lo;
                    var origin = PlanDot(a0, aUnit);
                    p0 = a0 + aUnit * (lo - origin);
                    p1 = a0 + aUnit * (hi - origin);
                    found = true;
                }
            }

            return found;
        }

        private static bool TryUnionRoofPolygons(
            List<Vector2> first, List<Vector2> second, out List<Vector2> union)
        {
            union = null;
            if (!TryRoofSharedEdge(first, second, out var p0, out var p1))
                return false;
            var a = RoofCounterClockwise(first);
            var b = RoofCounterClockwise(second);
            AddRoofVertex(a, p0);
            AddRoofVertex(a, p1);
            AddRoofVertex(b, p0);
            AddRoofVertex(b, p1);
            var a0 = RoofVertexIndex(a, p0);
            var a1 = RoofVertexIndex(a, p1);
            var b0 = RoofVertexIndex(b, p0);
            var b1 = RoofVertexIndex(b, p1);
            if (a0 < 0 || a1 < 0 || b0 < 0 || b1 < 0)
                return false;
            var aShared = RoofForwardArcIsShared(a, a0, a1, p0, p1);
            var bShared = RoofForwardArcIsShared(b, b0, b1, p0, p1);
            if (aShared == bShared)
                return false;
            if (!TryRoofArc(aShared ? b : a, aShared ? b0 : a0, aShared ? b1 : a1,
                    out var forward) ||
                !TryRoofArc(aShared ? a : b, aShared ? a1 : b1, aShared ? a0 : b0,
                    out var backward))
                return false;
            union = RoofJoinArcs(forward, backward);
            RemoveRoofCollinear(union);
            return union.Count >= 3 && RoofPolygonArea(union) > 1e-7f;
        }

        private static List<Vector2> RoofCounterClockwise(List<Vector2> polygon)
        {
            var copy = new List<Vector2>(polygon);
            if (RoofSignedArea(copy) < 0f)
                copy.Reverse();
            return copy;
        }

        private static void AddRoofVertex(List<Vector2> polygon, Vector2 point)
        {
            for (var i = 0; i < polygon.Count; i++)
                if (PlanDistance(polygon[i], point) < 1e-5f)
                    return;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var edge = polygon[(i + 1) % polygon.Count] - a;
                var length = edge.magnitude;
                if (length < 1e-9f || Math.Abs(PlanCross(edge, point - a)) > 1e-5f * length)
                    continue;
                var t = PlanDot(point - a, edge) / (length * length);
                if (t < -1e-6f || t > 1f + 1e-6f)
                    continue;
                polygon.Insert(i + 1, point);
                return;
            }
        }

        private static int RoofVertexIndex(List<Vector2> polygon, Vector2 point)
        {
            for (var i = 0; i < polygon.Count; i++)
                if (PlanDistance(polygon[i], point) < 1e-5f)
                    return i;
            return -1;
        }

        /// <summary>True when the forward arc is the shared segment itself, not the rest of the outline.</summary>
        private static bool RoofForwardArcIsShared(
            List<Vector2> polygon, int start, int end, Vector2 p0, Vector2 p1)
        {
            var direct = PlanDistance(p0, p1);
            var length = 0f;
            var index = start;
            for (var guard = 0; guard <= polygon.Count; guard++)
            {
                var next = (index + 1) % polygon.Count;
                length += PlanDistance(polygon[index], polygon[next]);
                if (next == end)
                    return Math.Abs(length - direct) < 1e-4f;
                index = next;
            }

            return false;
        }

        private static bool TryRoofArc(
            List<Vector2> polygon, int start, int end, out List<Vector2> arc)
        {
            arc = new List<Vector2>();
            var index = start;
            for (var guard = 0; guard <= polygon.Count; guard++)
            {
                arc.Add(polygon[index]);
                if (index == end)
                    return arc.Count >= 2;
                index = (index + 1) % polygon.Count;
            }

            arc = null;
            return false;
        }

        private static List<Vector2> RoofJoinArcs(List<Vector2> forward, List<Vector2> backward)
        {
            var result = new List<Vector2>(forward);
            for (var i = 1; i < backward.Count; i++)
                result.Add(backward[i]);
            if (result.Count > 1 && PlanDistance(result[0], result[result.Count - 1]) < 1e-5f)
                result.RemoveAt(result.Count - 1);
            return result;
        }
    }
}
#endif
