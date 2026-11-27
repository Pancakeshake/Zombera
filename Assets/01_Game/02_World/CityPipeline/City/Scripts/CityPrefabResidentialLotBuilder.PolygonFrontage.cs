#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // Curved and notched street-first blocks get lots along each straight-ish run of the outline.
    internal static partial class CityPrefabResidentialLotBuilder
    {
        private const float FrontageRunTurnDegrees = 35f;
        private const float FrontageCornerPullMeters = 0.5f;
        // P16 L1: neighbour quads share their marks exactly; 0.25 m let wedges of 1-2 m2 through on deep lots.
        private const float QuadOverlapToleranceMeters = 0.02f;

        private static List<CityGroundLot> PlanPolygonFrontageLots(CityNamedArea block, float lotWidth,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> onLot)
        {
            var parcels = new List<CityGroundLot>();
            if (block.outlineXZ == null) return parcels;
            var outline = CopyCounterClockwise(block.outlineXZ);
            var accepted = new List<Vector2[]>();
            foreach (var run in SplitRuns(outline))
            {
                var length = ArcLength(run);
                if (length < MinFrontageLotSideMeters) continue;
                PlanRunLots(parcels, block, outline, accepted, run, length, lotWidth, onLot);
            }
            return parcels;
        }

        private static void PlanRunLots(List<CityGroundLot> parcels, CityNamedArea block,
            IReadOnlyList<Vector2> outline, List<Vector2[]> accepted, IReadOnlyList<Vector2> run,
            float length, float lotWidth,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> onLot)
        {
            var mid = PointAtArc(run, length * 0.5f);
            var u = PointAtArc(run, length * 0.5f + 0.5f) - PointAtArc(run, length * 0.5f - 0.5f);
            var inward = new Vector2(-u.y, u.x).normalized;
            var runDepth = RowDepth(0.5f * InwardDistance(outline, mid, inward), lotWidth);
            if (float.IsInfinity(runDepth) || runDepth < MinFrontageLotSideMeters)
                runDepth = MinFrontageLotSideMeters;
            var count = Mathf.Max(1, Mathf.RoundToInt(length / RowLotWidth(runDepth, lotWidth)));
            var marks = new Vector2[count + 1];
            for (var k = 0; k <= count; k++) marks[k] = PointAtArc(run, k * length / count);
            var normals = ChordNormals(marks);
            for (var k = 0; k < count; k++)
                AddRunLot(parcels, block, outline, accepted, marks, normals, k, runDepth, lotWidth, onLot);
        }

        private static void AddRunLot(List<CityGroundLot> parcels, CityNamedArea block,
            IReadOnlyList<Vector2> outline, List<Vector2[]> accepted, Vector2[] marks,
            Vector2[] normals, int k, float runDepth, float lotWidth,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> onLot)
        {
            if (normals[k] == Vector2.zero) return;
            var normalA = SideNormal(normals, k);
            var normalB = SideNormal(normals, k + 1);
            var n = normalA + normalB;
            if (n.sqrMagnitude < 1e-6f) return;
            n.Normalize();
            var mid = (marks[k] + marks[k + 1]) * 0.5f;
            var depthK = RowDepth(0.5f * InwardDistance(outline, mid, n), lotWidth);
            if (float.IsInfinity(depthK)) depthK = runDepth;
            var quad = TryQuad(outline, accepted, marks[k], marks[k + 1], normalA, normalB, depthK);
            if (quad == null) return;
            accepted.Add(quad);
            AddLot(parcels, block, quad, Cardinal(-normals[k]), marks[k], marks[k + 1], onLot);
        }

        private static Vector2[] ChordNormals(Vector2[] marks)
        {
            var normals = new Vector2[marks.Length - 1];
            for (var k = 0; k < normals.Length; k++)
            {
                var u = marks[k + 1] - marks[k];
                normals[k] = u.sqrMagnitude < 1e-6f ? Vector2.zero : new Vector2(-u.y, u.x).normalized;
            }
            return normals;
        }

        // Neighbouring lots share this side, so lots on a curve are wedges instead of overlapping rectangles.
        private static Vector2 SideNormal(Vector2[] normals, int side)
        {
            var before = side > 0 ? normals[side - 1] : Vector2.zero;
            var after = side < normals.Length ? normals[side] : Vector2.zero;
            var sum = before + after;
            return sum.sqrMagnitude < 1e-6f ? (after == Vector2.zero ? before : after) : sum.normalized;
        }

        private static Vector2[] TryQuad(IReadOnlyList<Vector2> outline, List<Vector2[]> accepted, Vector2 a, Vector2 b,
            Vector2 normalA, Vector2 normalB, float lotDepth)
        {
            var factors = new[] { 1f, 0.85f, 0.7f, 0.55f, 0.4f };
            for (var i = 0; i < factors.Length; i++)
            {
                var depth = lotDepth * factors[i];
                if (depth < MinFrontageLotSideMeters) return null;
                var quad = new[] { a, b, b + normalB * depth, a + normalA * depth };
                if (!IsQuadInside(outline, quad)) continue;
                var overlaps = false;
                for (var j = 0; j < accepted.Count && !overlaps; j++)
                    overlaps = Overlaps(quad, accepted[j]);
                if (!overlaps) return quad;
            }
            return null;
        }

        private static bool IsQuadInside(IReadOnlyList<Vector2> outline, Vector2[] quad)
        {
            var centre = (quad[0] + quad[1] + quad[2] + quad[3]) * 0.25f;
            if (!CityNamedAreaPolygonUtility.ContainsPoint(outline, centre)) return false;
            for (var i = 0; i < quad.Length; i++)
                if (!CityNamedAreaPolygonUtility.ContainsPoint(outline,
                        Vector2.MoveTowards(quad[i], centre, FrontageCornerPullMeters)))
                    return false;
            return true;
        }

        private static bool Overlaps(Vector2[] a, Vector2[] b)
        {
            var minOverlap = float.PositiveInfinity;
            for (var i = 0; i < a.Length; i++)
                minOverlap = Mathf.Min(minOverlap, AxisOverlap(a, b, i));
            for (var i = 0; i < b.Length; i++)
                minOverlap = Mathf.Min(minOverlap, AxisOverlap(b, a, i));
            return minOverlap >= QuadOverlapToleranceMeters;
        }

        private static float AxisOverlap(Vector2[] a, Vector2[] b, int edge)
        {
            var e = a[(edge + 1) % a.Length] - a[edge];
            var axis = new Vector2(-e.y, e.x).normalized;
            Project(a, axis, out var minA, out var maxA);
            Project(b, axis, out var minB, out var maxB);
            return Mathf.Min(maxA, maxB) - Mathf.Max(minA, minB);
        }

        private static void Project(Vector2[] polygon, Vector2 axis, out float min, out float max)
        {
            min = max = Vector2.Dot(polygon[0], axis);
            for (var i = 1; i < polygon.Length; i++)
            {
                var value = Vector2.Dot(polygon[i], axis);
                min = Mathf.Min(min, value);
                max = Mathf.Max(max, value);
            }
        }

        private static List<List<Vector2>> SplitRuns(IReadOnlyList<Vector2> outline)
        {
            var count = outline.Count;
            var split = new List<int>();
            for (var i = 0; i < count; i++)
            {
                var turn = TurnDegrees(outline[(i + count - 1) % count], outline[i],
                    outline[(i + 1) % count]);
                if (Mathf.Abs(turn) > FrontageRunTurnDegrees) split.Add(i);
            }
            if (split.Count < 2) split = SharpestTurns(outline, 4);
            split.Sort();
            var runs = new List<List<Vector2>>(split.Count);
            for (var s = 0; s < split.Count; s++)
            {
                var run = new List<Vector2>();
                var end = split[(s + 1) % split.Count];
                for (var i = split[s]; ; i = (i + 1) % count)
                {
                    run.Add(outline[i]);
                    if (i == end) break;
                }
                runs.Add(run);
            }
            return runs;
        }

        private static List<int> SharpestTurns(IReadOnlyList<Vector2> outline, int wanted)
        {
            var count = outline.Count;
            var turns = new float[count];
            for (var i = 0; i < count; i++)
                turns[i] = Mathf.Abs(TurnDegrees(outline[(i + count - 1) % count], outline[i],
                    outline[(i + 1) % count]));
            var picked = new List<int>(wanted);
            while (picked.Count < Mathf.Min(wanted, count))
            {
                var best = -1;
                for (var i = 0; i < count; i++)
                    if (!picked.Contains(i) && (best < 0 || turns[i] > turns[best])) best = i;
                picked.Add(best);
            }
            return picked;
        }

        private static float TurnDegrees(Vector2 previous, Vector2 current, Vector2 next)
        {
            var incoming = current - previous;
            var outgoing = next - current;
            if (incoming.sqrMagnitude < 1e-6f || outgoing.sqrMagnitude < 1e-6f) return 0f;
            return Vector2.SignedAngle(incoming, outgoing);
        }

        private static List<Vector2> CopyCounterClockwise(IReadOnlyList<Vector2> outline)
        {
            var copy = new List<Vector2>(outline);
            if (SignedArea(copy) < 0f) copy.Reverse();
            return copy;
        }

        private static float SignedArea(IReadOnlyList<Vector2> points)
        {
            var area = 0f;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i]; var b = points[(i + 1) % points.Count];
                area += a.x * b.y - b.x * a.y;
            }
            return area * 0.5f;
        }

        private static float ArcLength(IReadOnlyList<Vector2> run)
        {
            var length = 0f;
            for (var i = 1; i < run.Count; i++) length += Vector2.Distance(run[i - 1], run[i]);
            return length;
        }

        private static Vector2 PointAtArc(IReadOnlyList<Vector2> run, float distance)
        {
            if (distance <= 0f) return run[0];
            var travelled = 0f;
            for (var i = 1; i < run.Count; i++)
            {
                var segment = Vector2.Distance(run[i - 1], run[i]);
                if (travelled + segment >= distance)
                    return Vector2.Lerp(run[i - 1], run[i],
                        segment <= 1e-6f ? 0f : (distance - travelled) / segment);
                travelled += segment;
            }
            return run[run.Count - 1];
        }
    }
}
#endif
