using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Per-run fence-line coverage: the intervals of each straight line that already carry a fence,
    ///     so a neighbouring lot's partially overlapping edge only places its still-unfenced part.
    /// </summary>
    /// <remarks>
    ///     The exact dedupe key in <c>TryPlaceFenceEdge</c> catches only edges whose endpoints match to
    ///     0.1 m. Neighbouring lots share a collinear side/back line for part of its length while having
    ///     different depths, and the 3 m street-corner setback shortens one of the two, so the overlap was
    ///     fenced twice. Coverage is attached to the caller's placed-edge set — already one set per fence
    ///     run — so the state lives exactly as long as the run and no caller signature changes.
    /// </remarks>
    internal static class CityFenceLineCoverage
    {
        /// <summary>Line identity is rounded to 0.1 m, matching the exact dedupe key's granularity.</summary>
        private const float LineRoundingScale = 10f;

        /// <summary>A leftover shorter than this is not worth a fence module (brief's 0.1 m rule).</summary>
        private const float MinPartMeters = 0.1f;

        /// <summary>Only axis-aligned edges participate; a diagonal clip edge is placed whole.</summary>
        private const float AxisToleranceMeters = 0.01f;

        private const float MergeEpsilonMeters = 0.0001f;

        private static readonly ConditionalWeakTable<HashSet<string>, Coverage> CoverageByEdgeSet = new();

        /// <summary>
        ///     Records <paramref name="edge" /> on the run's covered intervals and returns the parts of it
        ///     that are not yet fenced, in the same direction as the edge. Parts under 0.1 m are dropped.
        /// </summary>
        /// <remarks>
        ///     Fence placement is single-threaded and non-reentrant (the product reuses a static edge
        ///     buffer), so the per-run lists need no locking.
        /// </remarks>
        internal static List<CityLotFenceEdgeUtility.FenceEdgeSegment> SubtractCovered(
            HashSet<string> placedEdges, CityLotFenceEdgeUtility.FenceEdgeSegment edge)
        {
            if (placedEdges == null)
                return Whole(edge);

            return CoverageByEdgeSet.GetOrCreateValue(placedEdges).Subtract(edge);
        }

        private static List<CityLotFenceEdgeUtility.FenceEdgeSegment> Whole(
            CityLotFenceEdgeUtility.FenceEdgeSegment edge)
        {
            return new List<CityLotFenceEdgeUtility.FenceEdgeSegment>(1) { edge };
        }

        /// <summary>One run's covered intervals, keyed by (axis, line rounded to 0.1 m).</summary>
        private sealed class Coverage
        {
            private readonly Dictionary<long, List<Interval>> _covered = new();

            internal List<CityLotFenceEdgeUtility.FenceEdgeSegment> Subtract(
                CityLotFenceEdgeUtility.FenceEdgeSegment edge)
            {
                if (!TryResolveAxis(edge, out var horizontal, out var line, out var lo, out var hi))
                    return Whole(edge);
                // A sub-module edge is placed whole; coverage could not represent it meaningfully.
                if (hi - lo < MinPartMeters)
                    return Whole(edge);

                var intervals = IntervalsFor(horizontal, line);
                var remaining = SubtractAll(intervals, lo, hi);
                AddCovered(intervals, lo, hi);
                return ToSegments(edge, horizontal, line, remaining);
            }

            private List<Interval> IntervalsFor(bool horizontal, float line)
            {
                var key = LineKey(horizontal, line);
                if (_covered.TryGetValue(key, out var intervals))
                    return intervals;

                intervals = new List<Interval>(4);
                _covered[key] = intervals;
                return intervals;
            }

            /// <summary>Removes every covered interval from [lo, hi], keeping the leftovers ascending.</summary>
            private static List<Interval> SubtractAll(List<Interval> covered, float lo, float hi)
            {
                var remaining = new List<Interval>(1) { new(lo, hi) };
                var next = new List<Interval>(2);
                for (var i = 0; i < covered.Count && remaining.Count > 0; i++)
                {
                    next.Clear();
                    for (var p = 0; p < remaining.Count; p++)
                        SubtractOne(remaining[p], covered[i], next);
                    var swap = remaining;
                    remaining = next;
                    next = swap;
                }

                return remaining;
            }

            private static void SubtractOne(Interval part, Interval covered, List<Interval> output)
            {
                if (covered.Hi <= part.Lo || covered.Lo >= part.Hi)
                {
                    output.Add(part);
                    return;
                }

                if (covered.Lo > part.Lo)
                    output.Add(new Interval(part.Lo, Mathf.Min(part.Hi, covered.Lo)));
                if (covered.Hi < part.Hi)
                    output.Add(new Interval(Mathf.Max(part.Lo, covered.Hi), part.Hi));
            }

            /// <summary>Inserts [lo, hi] and merges it with any overlapping or touching interval.</summary>
            private static void AddCovered(List<Interval> intervals, float lo, float hi)
            {
                var insertAt = 0;
                while (insertAt < intervals.Count && intervals[insertAt].Lo < lo)
                    insertAt++;
                intervals.Insert(insertAt, new Interval(lo, hi));

                var write = 0;
                for (var read = 0; read < intervals.Count; read++)
                {
                    if (write > 0 && intervals[read].Lo <= intervals[write - 1].Hi + MergeEpsilonMeters)
                    {
                        intervals[write - 1] = new Interval(
                            intervals[write - 1].Lo, Mathf.Max(intervals[write - 1].Hi, intervals[read].Hi));
                        continue;
                    }

                    intervals[write] = intervals[read];
                    write++;
                }

                intervals.RemoveRange(write, intervals.Count - write);
            }

            private static List<CityLotFenceEdgeUtility.FenceEdgeSegment> ToSegments(
                CityLotFenceEdgeUtility.FenceEdgeSegment edge, bool horizontal, float line,
                List<Interval> remaining)
            {
                var reversed = horizontal
                    ? edge.X0 > edge.X1
                    : edge.Z0 > edge.Z1;
                var parts = new List<CityLotFenceEdgeUtility.FenceEdgeSegment>(remaining.Count);
                for (var i = 0; i < remaining.Count; i++)
                {
                    var part = remaining[i];
                    if (part.Hi - part.Lo < MinPartMeters)
                        continue;

                    // Each part keeps the edge's heading: a reversed edge yields hi -> lo.
                    parts.Add(reversed
                        ? Segment(horizontal, line, part.Hi, part.Lo)
                        : Segment(horizontal, line, part.Lo, part.Hi));
                }

                return parts;
            }

            private static CityLotFenceEdgeUtility.FenceEdgeSegment Segment(
                bool horizontal, float line, float from, float to) =>
                horizontal
                    ? new CityLotFenceEdgeUtility.FenceEdgeSegment(from, line, to, line)
                    : new CityLotFenceEdgeUtility.FenceEdgeSegment(line, from, line, to);
        }

        /// <summary>
        ///     Splits an edge into (horizontal, line, along-axis lo, along-axis hi). A diagonal or
        ///     zero-length edge does not resolve and is placed whole.
        /// </summary>
        private static bool TryResolveAxis(
            CityLotFenceEdgeUtility.FenceEdgeSegment edge,
            out bool horizontal, out float line, out float lo, out float hi)
        {
            horizontal = false;
            line = 0f;
            lo = 0f;
            hi = 0f;

            var dx = Mathf.Abs(edge.X1 - edge.X0);
            var dz = Mathf.Abs(edge.Z1 - edge.Z0);
            if (dz <= AxisToleranceMeters && dx > AxisToleranceMeters)
            {
                horizontal = true;
                line = (edge.Z0 + edge.Z1) * 0.5f;
                lo = Mathf.Min(edge.X0, edge.X1);
                hi = Mathf.Max(edge.X0, edge.X1);
                return true;
            }

            if (dx <= AxisToleranceMeters && dz > AxisToleranceMeters)
            {
                line = (edge.X0 + edge.X1) * 0.5f;
                lo = Mathf.Min(edge.Z0, edge.Z1);
                hi = Mathf.Max(edge.Z0, edge.Z1);
                return true;
            }

            return false;
        }

        private static long LineKey(bool horizontal, float line) =>
            (long)Mathf.RoundToInt(line * LineRoundingScale) * 2L + (horizontal ? 0L : 1L);

        private readonly struct Interval
        {
            internal readonly float Lo;
            internal readonly float Hi;

            internal Interval(float lo, float hi)
            {
                Lo = lo;
                Hi = hi;
            }
        }
    }
}
