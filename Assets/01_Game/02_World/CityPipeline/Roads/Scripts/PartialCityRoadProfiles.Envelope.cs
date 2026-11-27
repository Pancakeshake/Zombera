using System;
using System.Collections.Generic;

namespace Zombera.World.Roads
{
    // Cut/fill envelopes and projection onto grade and crest-curvature bounds.
    public static partial class PartialCityRoadProfiles
    {
        private const double FloatRoundingAllowance = 2d / (1 << 23);

        private static double[] BalanceCutAndFill(ProfileGraph graph, IReadOnlyList<double> heights, double rounding = 0d)
        {
            var lower = Envelope(graph, heights, 1d, rounding);
            var upperNegative = Envelope(graph, heights, -1d, rounding);
            for (var i = 0; i < lower.Length; i++)
                lower[i] = (lower[i] - upperNegative[i]) * 0.5d;
            return lower;
        }

        private static double[] Envelope(ProfileGraph graph, IReadOnlyList<double> heights, double sign, double rounding)
        {
            var best = new double[heights.Count];
            var pending = new SortedSet<(double Height, int Node)>();
            for (var i = 0; i < best.Length; i++)
            {
                best[i] = heights[i] * sign;
                pending.Add((best[i], i));
            }
            while (pending.Count != 0)
            {
                var source = pending.Min;
                pending.Remove(source);
                RelaxNeighbors(graph.Neighbors[source.Node], source.Height, best, pending, rounding);
            }
            return best;
        }

        private static void RelaxNeighbors(List<Edge> edges, double source, double[] best,
            SortedSet<(double Height, int Node)> pending, double rounding)
        {
            foreach (var edge in edges)
            {
                var candidate = source + Math.Max(0d, edge.Limit - rounding);
                if (candidate >= best[edge.Node]) continue;
                pending.Remove((best[edge.Node], edge.Node));
                best[edge.Node] = candidate;
                pending.Add((candidate, edge.Node));
            }
        }

        private static double[] Smooth(ProfileGraph graph, double[] heights, bool settleJunctions,
            out SweepReport report)
        {
            var group = FlatGroups(graph);
            // R130: the stamp path keeps the profile closest to the ground (the grade envelope);
            // curvature smoothing stays on the switch-on path so the pad path is byte-equal.
            var constraints = BuildConstraints(graph, group, !settleJunctions);
            if (settleJunctions)
            {
                report = SweepToSettle(constraints, heights);
            }
            else
            {
                report = default;
                for (var step = 0; step < SmoothingSweeps; step++)
                {
                    var reverse = (step & 1) != 0;
                    for (var i = 0; i < constraints.Count; i++)
                        constraints[reverse ? constraints.Count - i - 1 : i].Project(heights);
                }
            }

            var maxHeight = 0d;
            for (var i = 0; i < heights.Length; i++)
            {
                heights[i] = heights[group[i]];
                maxHeight = Math.Max(maxHeight, Math.Abs(heights[i]));
            }
            // Leave room for the two station elevations being rounded to Vector3 floats.
            return BalanceCutAndFill(graph, heights, maxHeight * FloatRoundingAllowance);
        }

        private static int[] FlatGroups(ProfileGraph graph)
        {
            var groups = new int[graph.Points.Count];
            for (var i = 0; i < groups.Length; i++) groups[i] = -1;
            var pending = new Stack<int>();
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i] >= 0) continue;
                groups[i] = i;
                pending.Push(i);
                while (pending.Count != 0)
                    AddFlatNeighbors(graph.Neighbors[pending.Pop()], i, groups, pending);
            }
            return groups;
        }

        private static void AddFlatNeighbors(List<Edge> edges, int group, int[] groups, Stack<int> pending)
        {
            foreach (var edge in edges)
            {
                if (edge.Limit != 0d || groups[edge.Node] >= 0) continue;
                groups[edge.Node] = group;
                pending.Push(edge.Node);
            }
        }

        private static List<Constraint> BuildConstraints(ProfileGraph graph, int[] groups,
            bool includeCurvature = true)
        {
            var result = new List<Constraint>();
            var added = new HashSet<(int, int, double)>();
            for (var i = 0; i < groups.Length; i++)
                AddGradeConstraints(graph.Neighbors[i], groups[i], groups, added, result);
            if (!includeCurvature)
                return result;
            foreach (var path in graph.Paths.Values)
                AddCurvatureConstraints(path, graph.Points, groups, result);
            return result;
        }

        private static void AddGradeConstraints(List<Edge> edges, int a, int[] groups,
            HashSet<(int, int, double)> added, List<Constraint> result)
        {
            foreach (var edge in edges)
            {
                var b = groups[edge.Node];
                if (a == b || !added.Add((Math.Min(a, b), Math.Max(a, b), edge.Limit))) continue;
                result.Add(new Constraint(new[] { (a, 1d), (b, -1d) }, edge.Limit));
            }
        }

        private static void AddCurvatureConstraints(int[] path, List<Point> points, int[] groups,
            List<Constraint> result)
        {
            for (var i = 1; i + 1 < path.Length; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                var c = path[i + 1];
                var before = (points[b] - points[a]).Length;
                var after = (points[c] - points[b]).Length;
                var row = CurvatureCoefficients(groups[a], groups[b], groups[c], 1d / before, 1d / after);
                if (row.Length != 0) result.Add(new Constraint(row, CurvaturePerMetre * (before + after) * 0.5d));
            }
        }

        private static (int, double)[] CurvatureCoefficients(int a, int b, int c, double before, double after)
        {
            if (a == b && b == c) return Array.Empty<(int, double)>();
            if (a == b) return new[] { (b, -after), (c, after) };
            if (b == c) return new[] { (a, before), (b, -before) };
            if (a == c) return new[] { (a, before + after), (b, -before - after) };
            return new[] { (a, before), (b, -before - after), (c, after) };
        }

        private readonly struct Constraint
        {
            private readonly (int Node, double Weight)[] _row;
            private readonly double _limit;
            private readonly double _squaredNorm;

            public Constraint((int Node, double Weight)[] row, double limit)
            {
                _row = row;
                _limit = limit;
                _squaredNorm = 0d;
                foreach (var coefficient in row) _squaredNorm += coefficient.Weight * coefficient.Weight;
            }

            public void Project(double[] heights)
            {
                var value = 0d;
                foreach (var (node, weight) in _row) value += heights[node] * weight;
                var excess = value - Math.Max(-_limit, Math.Min(_limit, value));
                if (Math.Abs(excess) < 1e-8) return;
                foreach (var (node, weight) in _row) heights[node] -= excess * weight / _squaredNorm;
            }
        }
    }
}
