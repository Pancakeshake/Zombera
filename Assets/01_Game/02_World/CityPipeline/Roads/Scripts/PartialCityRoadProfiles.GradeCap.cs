using System;
using System.Collections.Generic;

namespace Zombera.World.Roads
{
    // WB-FIX 17 (B2): the hard street grade cap. The design percent is the grade the profile
    // tries to hold; the hard percent is the absolute limit a kept segment may exceed only when it
    // is reported as kept for access.
    public static partial class PartialCityRoadProfiles
    {
        /// <summary>A lane kept for its lots is held to this harder limit.</summary>
        public const float StreetLaneHardGradePercent = 20f;

        public readonly struct StreetGradeCap
        {
            public readonly float TargetPercent;
            public readonly float HardPercent;

            public StreetGradeCap(float targetPercent, float hardPercent)
            {
                TargetPercent = targetPercent;
                HardPercent = hardPercent;
            }

            public bool Enabled => HardPercent > 0f;
            internal double TargetSlope => Math.Max(0.0001d, TargetPercent * 0.01d);
            internal double HardSlope => Math.Max(TargetSlope, HardPercent * 0.01d);
        }

        private sealed class StreetGradeReport
        {
            public int[] Dropped = Array.Empty<int>();
            public int[] KeptForAccess = Array.Empty<int>();
            public int[] OverHard = Array.Empty<int>();
            public HashSet<int> DroppedSet = new HashSet<int>();
            public double MaxCut;
            public double MaxFill;
        }

        /// <summary>
        ///     project the solved profile onto the slope limit inside the cut/fill envelope. A road that
        ///     still exceeds the hard limit sits on ground too steep for the street bed; it is dropped
        ///     unless its lots have no other road.
        /// </summary>
        private static double[] ApplyStreetGradeCap(ProfileGraph graph, double[] followed,
            float maxFillMeters, float maxCutMeters, StreetGradeCap cap, HashSet<int> keepForAccess,
            out StreetGradeReport report)
        {
            var fill = IsFinite(maxFillMeters) ? Math.Max(0d, maxFillMeters) : double.PositiveInfinity;
            var cut = IsFinite(maxCutMeters) ? Math.Max(0d, maxCutMeters) : double.PositiveInfinity;
            var heights = (double[])followed.Clone();
            ProjectSlope(graph, heights, graph.Natural, cut, fill, cap.TargetSlope, 900, false);
            // The hard projection is per road, so a lane held to 20% does not force the ordinary
            // 15% street beside it to flatten further.
            ProjectSlope(graph, heights, graph.Natural, cut, fill, cap.HardSlope, 900, true);

            report = new StreetGradeReport();
            var dropped = new List<int>();
            var kept = new List<int>();
            var overHard = new List<int>();
            foreach (var entry in graph.Paths)
            {
                graph.PathHardSlope.TryGetValue(entry.Key, out var hardSlope);
                if (hardSlope <= 0d) hardSlope = cap.HardSlope;
                if (!ExceedsSlope(graph, heights, entry.Value, hardSlope)) continue;
                overHard.Add(entry.Key);
                if (keepForAccess != null && keepForAccess.Contains(entry.Key))
                {
                    kept.Add(entry.Key);
                    continue;
                }

                // A through route at both ends has an alternate path, so removing its steep bed
                // cannot disconnect a block; a dead end or a T-stem is kept.
                if (Degree(graph, entry.Value[0]) >= 3 && Degree(graph, entry.Value[^1]) >= 3)
                    dropped.Add(entry.Key);
                else
                    kept.Add(entry.Key);
            }

            dropped.Sort();
            kept.Sort();
            overHard.Sort();
            report.Dropped = dropped.ToArray();
            report.KeptForAccess = kept.ToArray();
            report.OverHard = overHard.ToArray();
            report.DroppedSet = new HashSet<int>(report.Dropped);
            for (var i = 0; i < heights.Length; i++)
            {
                report.MaxFill = Math.Max(report.MaxFill, heights[i] - graph.Natural[i]);
                report.MaxCut = Math.Max(report.MaxCut, graph.Natural[i] - heights[i]);
            }

            return heights;
        }

        private static void ProjectSlope(ProfileGraph graph, double[] heights, IReadOnlyList<double> natural,
            double cut, double fill, double slope, int sweeps, bool useEdgeLimits)
        {
            var low = new double[heights.Length];
            var high = new double[heights.Length];
            for (var i = 0; i < heights.Length; i++)
            {
                low[i] = natural[i] - cut;
                high[i] = natural[i] + fill;
                heights[i] = Math.Min(Math.Max(heights[i], low[i]), high[i]);
            }

            for (var sweep = 0; sweep < sweeps; sweep++)
            {
                var moved = 0d;
                for (var node = 0; node < heights.Length; node++)
                {
                    foreach (var edge in graph.Neighbors[node])
                    {
                        // Neighbors holds both directions; visit each undirected edge once.
                        if (edge.Node <= node) continue;
                        var other = edge.Node;
                        var difference = heights[other] - heights[node];
                        // A flat junction edge has limit 0 and is held level.
                        var limit = useEdgeLimits
                            ? edge.HardLimit
                            : edge.Limit <= 0d ? 0d : slope * edge.Length;
                        if (Math.Abs(difference) <= limit) continue;
                        var excess = Math.Abs(difference) - limit;
                        var sign = Math.Sign(difference);
                        var roomNode = sign > 0 ? high[node] - heights[node] : heights[node] - low[node];
                        var roomOther = sign > 0 ? heights[other] - low[other] : high[other] - heights[other];
                        var moveNode = Math.Min(roomNode, excess * 0.5d);
                        var moveOther = Math.Min(roomOther, excess - moveNode);
                        if (excess - moveNode - moveOther > 1e-9d)
                            moveNode += Math.Min(roomNode - moveNode, excess - moveNode - moveOther);
                        heights[node] = Math.Min(Math.Max(heights[node] + sign * moveNode, low[node]), high[node]);
                        heights[other] = Math.Min(Math.Max(heights[other] - sign * moveOther, low[other]), high[other]);
                        moved += moveNode + moveOther;
                    }
                }

                if (moved < 1e-7d) break;
            }
        }

        private static bool ExceedsSlope(ProfileGraph graph, double[] heights, int[] path, double slope)
        {
            for (var i = 1; i < path.Length; i++)
            {
                var length = (graph.Points[path[i]] - graph.Points[path[i - 1]]).Length;
                if (length < 0.5d) continue;
                if (Math.Abs(heights[path[i]] - heights[path[i - 1]]) / length > slope + 1e-4d)
                    return true;
            }

            return false;
        }

        private static int Degree(ProfileGraph graph, int node)
        {
            var seen = new HashSet<int>();
            foreach (var edge in graph.Neighbors[node]) seen.Add(edge.Node);
            return seen.Count;
        }
    }
}
