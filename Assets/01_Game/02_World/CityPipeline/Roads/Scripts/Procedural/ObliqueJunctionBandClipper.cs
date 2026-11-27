using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Trims only the portions of paired sidewalk edges crossed by an oblique terminal.</summary>
    public static class ObliqueJunctionBandClipper
    {
        public static bool TryClip(List<Vector2> outer, List<Vector2> inner, bool closed,
            IReadOnlyList<RoadJunctionFill> fills, out List<(List<Vector2> Outer, List<Vector2> Inner)> runs)
        {
            runs = null;
            if (fills == null || fills.Count == 0 || outer.Count != inner.Count || outer.Count < 2)
                return false;

            var intervals = new List<(int Index, float Enter, float Exit)>();
            var segments = closed ? outer.Count : outer.Count - 1;
            for (var i = 0; i < segments; i++)
                CollectIntervals(outer, inner, fills, i, (i + 1) % outer.Count, intervals);
            if (intervals.Count == 0)
                return false;

            runs = new();
            var run = (new List<Vector2>(), new List<Vector2>());
            intervals.Sort((left, right) => left.Index != right.Index ? left.Index.CompareTo(right.Index) : left.Enter.CompareTo(right.Enter));
            var index = 0;
            for (var i = 0; i < segments; i++)
                AppendSegment(outer, inner, i, (i + 1) % outer.Count, intervals, ref index, ref run, runs);
            if (run.Item1.Count > 1)
                runs.Add(run);
            if (closed)
                JoinWraparound(runs);
            return true;
        }

        private static void CollectIntervals(List<Vector2> outer, List<Vector2> inner,
            IReadOnlyList<RoadJunctionFill> fills, int i, int j, List<(int, float, float)> intervals)
        {
            var start = (outer[i] + inner[i]) * 0.5f;
            var end = (outer[j] + inner[j]) * 0.5f;
            var axis = end - start;
            var axisSq = axis.sqrMagnitude;
            if (axisSq < 0.0001f)
                return;

            var band = new[] { outer[i], outer[j], inner[j], inner[i] };
            foreach (var fill in fills)
            {
                if (DistanceToSpan(fill.CentreXZ, start, axis, axisSq) > 32f * 32f)
                    continue;
                if (TryIntersect(band, fill.Outline, start, axis, axisSq, out var enter, out var exit))
                    intervals.Add((i, enter, exit));
            }
        }

        private static float DistanceToSpan(Vector2 point, Vector2 start, Vector2 axis, float axisSq)
        {
            var t = Mathf.Clamp01(Vector2.Dot(point - start, axis) / axisSq);
            return (point - (start + t * axis)).sqrMagnitude;
        }

        private static bool TryIntersect(Vector2[] band, IReadOnlyList<Vector2> outline, Vector2 start,
            Vector2 axis, float axisSq, out float enter, out float exit)
        {
            var intersection = new List<Vector2>(outline);
            var sign = Mathf.Sign(Cross(band[1] - band[0], band[2] - band[0]));
            for (var i = 0; i < band.Length && intersection.Count != 0; i++)
                intersection = ClipEdge(intersection, band[i], band[(i + 1) % band.Length] - band[i], sign);

            enter = 1f;
            exit = 0f;
            foreach (var point in intersection)
            {
                var t = Vector2.Dot(point - start, axis) / axisSq;
                enter = Mathf.Min(enter, t);
                exit = Mathf.Max(exit, t);
            }
            if ((exit - enter) * Mathf.Sqrt(axisSq) < 0.02f)
                return false;

            var padding = 0.15f / Mathf.Sqrt(axisSq);
            enter = Mathf.Clamp01(enter - padding);
            exit = Mathf.Clamp01(exit + padding);
            return exit > enter;
        }

        private static List<Vector2> ClipEdge(List<Vector2> input, Vector2 origin, Vector2 edge, float sign)
        {
            var output = new List<Vector2>(input.Count + 1);
            var previous = input[^1];
            var previousSide = sign * Cross(edge, previous - origin);
            foreach (var point in input)
            {
                var side = sign * Cross(edge, point - origin);
                if ((previousSide >= 0f) != (side >= 0f))
                    output.Add(Vector2.Lerp(previous, point, previousSide / (previousSide - side)));
                if (side >= 0f)
                    output.Add(point);
                previous = point;
                previousSide = side;
            }
            return output;
        }

        private static void AppendSegment(List<Vector2> outer, List<Vector2> inner, int i, int j,
            List<(int Index, float Enter, float Exit)> intervals, ref int index,
            ref (List<Vector2> Outer, List<Vector2> Inner) run,
            List<(List<Vector2> Outer, List<Vector2> Inner)> runs)
        {
            var current = 0f;
            while (index < intervals.Count && intervals[index].Index == i)
            {
                var cut = intervals[index++];
                if (cut.Enter > current)
                {
                    AppendAt(run, outer, inner, i, j, current);
                    AppendAt(run, outer, inner, i, j, cut.Enter);
                }
                if (run.Outer.Count > 1)
                    runs.Add(run);
                run = (new(), new());
                current = Mathf.Max(current, cut.Exit);
            }
            if (current < 1f)
            {
                AppendAt(run, outer, inner, i, j, current);
                AppendAt(run, outer, inner, i, j, 1f);
            }

        }

        private static void AppendAt((List<Vector2> Outer, List<Vector2> Inner) run,
            List<Vector2> outer, List<Vector2> inner, int i, int j, float t) =>
            AppendStation(run, Vector2.Lerp(outer[i], outer[j], t), Vector2.Lerp(inner[i], inner[j], t));

        private static void AppendStation((List<Vector2> Outer, List<Vector2> Inner) run, Vector2 outer, Vector2 inner)
        {
            if (run.Outer.Count != 0 && (run.Outer[^1] - outer).sqrMagnitude < 0.0001f)
                return;
            run.Outer.Add(outer);
            run.Inner.Add(inner);
        }

        private static void JoinWraparound(List<(List<Vector2> Outer, List<Vector2> Inner)> runs)
        {
            if (runs.Count < 2)
                return;
            var first = runs[0];
            var last = runs[^1];
            if ((first.Outer[0] - last.Outer[^1]).sqrMagnitude > 0.0001f)
                return;
            for (var i = 1; i < first.Outer.Count; i++)
                AppendStation(last, first.Outer[i], first.Inner[i]);
            runs.RemoveAt(0);
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
