using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // P14 R13: rail crosses ocean only beside a road that already bridges it.
    public static partial class WorldRailPlanner
    {
        private const float RailOceanCorridorMeters = 180f;
        // The grid keeps ocean cells nearer the road so a smoothed alignment stays inside RailOceanCorridorMeters.
        private const float RailOceanGridCorridorMeters = 60f;
        private const float RailOceanSpanAllowance = 1.1f;
        private const float RailOceanMajorLegAllowance = 1.5f;
        private const float RailOceanSampleMeters = 3f;
        private const float RailOceanGapMeters = 150f;

        private readonly struct RoadOceanSpan
        {
            public readonly Vector2 A;
            public readonly Vector2 B;
            public readonly float LengthMeters;
            public readonly Vector2[] Path;
            public readonly Vector2 Min;
            public readonly Vector2 Max;

            public RoadOceanSpan(Vector2 a, Vector2 b, float lengthMeters, Vector2[] path)
            {
                A = a;
                B = b;
                LengthMeters = lengthMeters;
                Path = path;
                Min = path[0];
                Max = path[0];
                for (var i = 1; i < path.Length; i++)
                {
                    Min = Vector2.Min(Min, path[i]);
                    Max = Vector2.Max(Max, path[i]);
                }
            }
        }

        private static List<RoadOceanSpan> CollectRoadOceanSpans(HydrologyPlan hydrology,
            IReadOnlyList<RoadPolyline> roads)
        {
            var spans = new List<RoadOceanSpan>();
            if (hydrology == null || roads == null)
                return spans;
            foreach (var road in roads)
            {
                var points = road?.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;
                var samples = new List<Vector2> { points[0] };
                for (var i = 1; i < points.Count; i++)
                {
                    var from = points[i - 1];
                    var to = points[i];
                    var steps = Mathf.CeilToInt(Vector2.Distance(from, to) / RailOceanSampleMeters);
                    for (var step = 1; step <= steps; step++)
                        samples.Add(Vector2.Lerp(from, to, (float)step / steps));
                }
                CollectSpansOnWalk(hydrology, samples, spans);
            }
            return spans;
        }

        // A dry gap of up to RailOceanGapMeters (a sandbar or islet under the same road bridge) does not split a span.
        private static void CollectSpansOnWalk(HydrologyPlan hydrology, List<Vector2> samples,
            List<RoadOceanSpan> spans)
        {
            var runStart = -1;
            var lastOcean = -1;
            var walked = 0f;
            var walkedAtLast = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                if (runStart >= 0)
                    walked += Vector2.Distance(samples[i - 1], samples[i]);
                if (!IsOceanStep(hydrology, samples[i]))
                {
                    if (runStart >= 0 && walked - walkedAtLast > RailOceanGapMeters)
                    {
                        AddRoadOceanSpan(spans, samples, runStart, lastOcean, walkedAtLast);
                        runStart = -1;
                    }
                    continue;
                }
                if (runStart < 0)
                {
                    runStart = i;
                    walked = 0f;
                }
                lastOcean = i;
                walkedAtLast = walked;
            }
            if (runStart >= 0)
                AddRoadOceanSpan(spans, samples, runStart, lastOcean, walkedAtLast);
        }

        private static bool IsOceanStep(HydrologyPlan hydrology, Vector2 p) =>
            TrySampleRailWater(hydrology, p, out var water, out _) && water.Class == WorldWaterClass.Ocean;

        private static void AddRoadOceanSpan(List<RoadOceanSpan> spans, List<Vector2> samples, int first,
            int last, float walked)
        {
            // A run of one sampled step has zero walked length; the step itself is its length.
            var step = RunStepMeters(samples, first, last);
            var path = new List<Vector2>();
            for (var i = first; i < last; i += 10)
                path.Add(samples[i]);
            path.Add(samples[last]);
            spans.Add(new RoadOceanSpan(samples[first], samples[last], Mathf.Max(walked, step), path.ToArray()));
        }

        private static float RunStepMeters(List<Vector2> samples, int first, int last)
        {
            if (last > first)
                return Vector2.Distance(samples[first], samples[first + 1]);
            if (first > 0)
                return Vector2.Distance(samples[first - 1], samples[first]);
            return samples.Count > 1 ? Vector2.Distance(samples[first], samples[first + 1]) : RailOceanSampleMeters;
        }

        private static bool NearRoadOceanSpan(IReadOnlyList<RoadOceanSpan> spans, Vector2 p,
            out RoadOceanSpan span,
            float corridor = RailOceanCorridorMeters)
        {
            var index = NearRoadOceanSpanIndex(spans, p, corridor);
            span = index >= 0 ? spans[index] : default;
            return index >= 0;
        }

        // Index of the nearest span within the corridor, or -1.
        private static int NearRoadOceanSpanIndex(IReadOnlyList<RoadOceanSpan> spans, Vector2 p,
            float corridor = RailOceanCorridorMeters)
        {
            if (spans == null)
                return -1;
            var limit = corridor * corridor;
            var found = -1;
            for (var i = 0; i < spans.Count; i++)
            {
                var candidate = spans[i];
                if (p.x < candidate.Min.x - corridor ||
                    p.x > candidate.Max.x + corridor ||
                    p.y < candidate.Min.y - corridor ||
                    p.y > candidate.Max.y + corridor)
                    continue;
                var distance = PathDistanceSq(candidate, p);
                if (distance > limit)
                    continue;
                limit = distance;
                found = i;
            }
            return found;
        }

        private static float PathDistanceSq(RoadOceanSpan span, Vector2 p)
        {
            var path = span.Path;
            if (path.Length == 1)
                return (p - path[0]).sqrMagnitude;
            var best = float.MaxValue;
            for (var i = 1; i < path.Length; i++)
            {
                var distance = DistanceSq(p, path[i - 1], path[i]);
                if (distance < best)
                    best = distance;
            }
            return best;
        }

        private static bool OceanRunsBesideRoadBridges(HydrologyPlan hydrology,
            IReadOnlyList<RoadOceanSpan> spans, IReadOnlyList<Vector2> samples, float allowance)
        {
            var runStart = -1;
            var runLength = 0f;
            var touched = new List<int>();
            for (var i = 0; i < samples.Count; i++)
            {
                if (!TrySampleRailWater(hydrology, samples[i], out var water, out _))
                    return false;
                if (water.Class == WorldWaterClass.Lake)
                    return false;
                if (water.Class != WorldWaterClass.Ocean)
                {
                    if (runStart >= 0 && !OceanRunFits(runLength, touched, spans, allowance))
                        return false;
                    runStart = -1;
                    continue;
                }
                var index = NearRoadOceanSpanIndex(spans, samples[i]);
                if (index < 0)
                    return false;
                if (runStart < 0)
                {
                    runStart = i;
                    runLength = 0f;
                    touched.Clear();
                }
                else
                {
                    runLength += Vector2.Distance(samples[i - 1], samples[i]);
                }
                if (!touched.Contains(index))
                    touched.Add(index);
            }
            return runStart < 0 || OceanRunFits(runLength, touched, spans, allowance);
        }

        // A run may hop between spans as long as it stays beside a road bridge.
        private static bool OceanRunFits(float length, List<int> touched,
            IReadOnlyList<RoadOceanSpan> spans, float allowance) =>
            length <= OceanSpansLength(touched, spans) * allowance;

        private static float OceanSpansLength(List<int> touched, IReadOnlyList<RoadOceanSpan> spans)
        {
            var total = 0f;
            foreach (var index in touched)
                total += spans[index].LengthMeters;
            return total;
        }

        // Only an omitted-major leg may split a curved ocean deck; every wet sample must be ocean.
        private static bool RunHasOceanStep(HydrologyPlan hydrology, IReadOnlyList<Vector2> samples,
            int firstWet, int dryAfter)
        {
            if (hydrology == null)
                return false;
            for (var i = firstWet; i < dryAfter; i++)
                if (IsOceanStep(hydrology, samples[i]))
                    return true;
            return false;
        }

        private static bool TryFinishSplitOceanBridge(HydrologyPlan hydrology, List<Vector2> samples,
            float[] ground, int firstWet, int dryAfter, List<WorldRailBridge> bridges)
        {
            var s = firstWet - 1;
            while (s < dryAfter)
            {
                var e = LargestSubChordEnd(samples, s, dryAfter);
                bridges.Add(new WorldRailBridge(samples[s], samples[e]));
                s = e;
            }
            RaiseSplitDeck(samples, ground, firstWet, dryAfter);
            return true;
        }

        private static int LargestSubChordEnd(List<Vector2> samples, int s, int last)
        {
            for (var e = last; e > s + 1; e--)
                if (SubChordIsBridgeable(samples, s, e))
                    return e;
            return s + 1;
        }

        private static bool SubChordIsBridgeable(List<Vector2> samples, int s, int e)
        {
            var chord = samples[e] - samples[s];
            if (chord.magnitude > RailMaximumBridgeMeters)
                return false;
            var chordLengthSq = Mathf.Max(0.001f, chord.sqrMagnitude);
            for (var i = s + 1; i < e; i++)
            {
                var offset = samples[i] - samples[s];
                var t = Mathf.Clamp01(Vector2.Dot(offset, chord) / chordLengthSq);
                if ((offset - chord * t).sqrMagnitude > 400f)
                    return false;
            }
            return true;
        }

        private static void RaiseSplitDeck(List<Vector2> samples, float[] ground, int firstWet, int dryAfter)
        {
            var total = 0f;
            for (var i = firstWet; i <= dryAfter; i++)
                total += Vector2.Distance(samples[i - 1], samples[i]);
            var arc = 0f;
            for (var i = firstWet; i < dryAfter; i++)
            {
                arc += Vector2.Distance(samples[i - 1], samples[i]);
                var t = total > 0.001f ? arc / total : 0f;
                ground[i] = Mathf.Max(ground[i], Mathf.Lerp(ground[firstWet - 1], ground[dryAfter], t));
            }
        }
    }
}
