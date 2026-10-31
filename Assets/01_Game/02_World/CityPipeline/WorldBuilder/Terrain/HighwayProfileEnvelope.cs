using System;
using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Exact slope-limited vertical envelope for one highway corridor. Pure C# (no Unity types) so the
    ///     property tests can compile it directly.
    ///     <para>
    ///     Input: monotone station metres, the ground the carver samples, per-station cut/fill bounds derived
    ///     from that ground, hard pins (pad entries, tunnel portals, bridge abutments) and a grade limit. The
    ///     solver returns a profile that never leaves <c>[ground − maxCut, ground + maxFill]</c>, never exceeds
    ///     the grade limit between adjacent stations, and holds every pin exactly. Stations where no such
    ///     profile exists are grouped into reported <see cref="InfeasibleSpan" />s; those stations are never
    ///     carved (the ground is kept) and their boundary stations are pinned to the ground so the feasible
    ///     neighbours are re-solved around them.
    ///     </para>
    /// </summary>
    public static class HighwayProfileEnvelope
    {
        /// <summary>Height tolerance for the lo/hi comparison and the runtime assertions.</summary>
        public const float EpsilonMeters = 1e-3f;

        /// <summary>One maximal run of stations where the cut/fill envelope admits no grade-limited profile.</summary>
        public readonly struct InfeasibleSpan
        {
            public readonly int FirstStation;
            public readonly int LastStation;
            public readonly float StartStationMeters;
            public readonly float EndStationMeters;
            public readonly float LengthMeters;
            /// <summary>Minimum constant grade that connects the two boundary stations (degrees).</summary>
            public readonly float RequiredGradeDegrees;
            /// <summary>Cut a straight constant-grade alignment between the boundary stations would need.</summary>
            public readonly float CutNeededMeters;
            /// <summary>Fill a straight constant-grade alignment between the boundary stations would need.</summary>
            public readonly float FillNeededMeters;

            public InfeasibleSpan(
                int firstStation,
                int lastStation,
                float startStationMeters,
                float endStationMeters,
                float lengthMeters,
                float requiredGradeDegrees,
                float cutNeededMeters,
                float fillNeededMeters)
            {
                FirstStation = firstStation;
                LastStation = lastStation;
                StartStationMeters = startStationMeters;
                EndStationMeters = endStationMeters;
                LengthMeters = lengthMeters;
                RequiredGradeDegrees = requiredGradeDegrees;
                CutNeededMeters = cutNeededMeters;
                FillNeededMeters = fillNeededMeters;
            }
        }

        public sealed class Result
        {
            /// <summary>Solved profile height per station (ground on every no-carve station).</summary>
            public float[] Profile;

            /// <summary>Propagated lower/upper bound per station (ground at no-carve stations, the pin at pins).</summary>
            public float[] Lo;

            public float[] Hi;

            /// <summary>Stations inside an infeasible span: profile equals ground and the corridor must not carve.</summary>
            public bool[] NoCarve;

            public readonly List<InfeasibleSpan> Spans = new();

            public bool HasInfeasibleSpans => Spans.Count > 0;
        }

        /// <summary>Solve the envelope. All arrays are station-indexed and must share the same length.</summary>
        public static Result Solve(
            float[] stationMeters,
            float[] ground,
            bool[] pinned,
            float[] pinHeights,
            float maxCutMeters,
            float maxFillMeters,
            float maxGradeDegrees)
        {
            if (stationMeters == null || ground == null || pinned == null || pinHeights == null)
                throw new ArgumentNullException(nameof(stationMeters));
            var count = ground.Length;
            if (count == 0)
                throw new ArgumentException("at least one station is required", nameof(ground));
            if (stationMeters.Length != count || pinned.Length != count || pinHeights.Length != count)
                throw new ArgumentException("station arrays must have the same length", nameof(ground));
            if (maxCutMeters < 0f || maxFillMeters < 0f)
                throw new ArgumentOutOfRangeException(nameof(maxCutMeters), "cut/fill caps must be non-negative");

            var ratio = (float)Math.Tan(Math.Max(0f, maxGradeDegrees) * Math.PI / 180.0);
            var lo = new float[count];
            var hi = new float[count];
            for (var i = 0; i < count; i++)
            {
                if (pinned[i])
                {
                    lo[i] = pinHeights[i];
                    hi[i] = pinHeights[i];
                }
                else
                {
                    lo[i] = ground[i] - maxCutMeters;
                    hi[i] = ground[i] + maxFillMeters;
                }
            }

            var fixedValue = new float[count];
            for (var i = 0; i < count; i++)
                fixedValue[i] = float.NaN;

            Propagate(stationMeters, lo, hi, ratio, fixedValue);

            var noCarve = new bool[count];
            var resolved = new bool[count];
            ResolveInfeasible(
                stationMeters, ground, pinned, pinHeights, lo, hi, ratio, noCarve, resolved, fixedValue);
            Propagate(stationMeters, lo, hi, ratio, fixedValue);

            var profile = BuildProfile(stationMeters, ground, pinned, pinHeights, lo, hi, noCarve, ratio);
            var result = new Result { Profile = profile, Lo = lo, Hi = hi, NoCarve = noCarve };
            RecordSpans(stationMeters, ground, noCarve, result.Spans);
#if DEBUG
            AssertFeasible(stationMeters, ground, pinned, pinHeights, lo, hi, noCarve, profile, ratio);
#endif
            return result;
        }

        private static void Propagate(float[] stations, float[] lo, float[] hi, float ratio, float[] fixedValue)
        {
            for (var i = 1; i < stations.Length; i++)
            {
                if (ApplyFixed(i, lo, hi, fixedValue))
                    continue;
                var step = ratio * Math.Max(0f, stations[i] - stations[i - 1]);
                hi[i] = Math.Min(hi[i], hi[i - 1] + step);
                lo[i] = Math.Max(lo[i], lo[i - 1] - step);
            }

            for (var i = stations.Length - 2; i >= 0; i--)
            {
                if (ApplyFixed(i, lo, hi, fixedValue))
                    continue;
                var step = ratio * Math.Max(0f, stations[i + 1] - stations[i]);
                hi[i] = Math.Min(hi[i], hi[i + 1] + step);
                lo[i] = Math.Max(lo[i], lo[i + 1] - step);
            }

            for (var i = 0; i < stations.Length; i++)
                ApplyFixed(i, lo, hi, fixedValue);
        }

        /// <summary>A station already resolved to the ground (or to a pin) is an exact fixed point for later passes.</summary>
        private static bool ApplyFixed(int index, float[] lo, float[] hi, float[] fixedValue)
        {
            if (fixedValue == null || float.IsNaN(fixedValue[index]))
                return false;
            lo[index] = fixedValue[index];
            hi[index] = fixedValue[index];
            return true;
        }

        /// <summary>
        ///     Turn every run with <c>lo &gt; hi</c> into a no-carve span: keep the ground, pin the run and its two
        ///     boundary stations (pins stay at their pin height), then let the next propagation push the excess
        ///     into the neighbours. Each pass resolves at least one station, so the loop is bounded by the
        ///     station count and never silently clamps.
        /// </summary>
        private static void ResolveInfeasible(
            float[] stations,
            float[] ground,
            bool[] pinned,
            float[] pinHeights,
            float[] lo,
            float[] hi,
            float ratio,
            bool[] noCarve,
            bool[] resolved,
            float[] fixedValue)
        {
            for (var guard = 0; guard <= stations.Length; guard++)
            {
                if (!TryFindRun(lo, hi, resolved, out var first, out var last))
                    return;

                for (var i = first; i <= last; i++)
                {
                    var value = pinned[i] ? pinHeights[i] : ground[i];
                    lo[i] = value;
                    hi[i] = value;
                    noCarve[i] = true;
                    resolved[i] = true;
                    fixedValue[i] = value;
                }

                PinGround(first - 1, ground, pinned, pinHeights, lo, hi, noCarve, resolved, fixedValue);
                PinGround(last + 1, ground, pinned, pinHeights, lo, hi, noCarve, resolved, fixedValue);
                Propagate(stations, lo, hi, ratio, fixedValue);
            }

            // Defensive: the guard can only be reached if every station was resolved, so nothing is left.
            for (var i = 0; i < stations.Length; i++)
            {
                if (!resolved[i] && lo[i] > hi[i] + EpsilonMeters)
                {
                    noCarve[i] = true;
                    lo[i] = ground[i];
                    hi[i] = ground[i];
                    fixedValue[i] = ground[i];
                }
            }

            Propagate(stations, lo, hi, ratio, fixedValue);
        }

        private static void PinGround(
            int index,
            float[] ground,
            bool[] pinned,
            float[] pinHeights,
            float[] lo,
            float[] hi,
            bool[] noCarve,
            bool[] resolved,
            float[] fixedValue)
        {
            if (index < 0 || index >= ground.Length)
                return;
            // A boundary station that is also a hard pin stays at its pin, never at the ground under it.
            var value = pinned[index] ? pinHeights[index] : ground[index];
            lo[index] = value;
            hi[index] = value;
            noCarve[index] = true;
            resolved[index] = true;
            fixedValue[index] = value;
        }

        private static bool TryFindRun(float[] lo, float[] hi, bool[] resolved, out int first, out int last)
        {
            first = -1;
            last = -1;
            for (var i = 0; i < lo.Length; i++)
            {
                if (resolved[i] || lo[i] <= hi[i] + EpsilonMeters)
                    continue;
                first = i;
                break;
            }

            if (first < 0)
                return false;

            last = first;
            while (last + 1 < lo.Length && !resolved[last + 1] && lo[last + 1] > hi[last + 1] + EpsilonMeters)
                last++;
            return true;
        }

        /// <summary>
        ///     Sequential projection. Proof of feasibility (also asserted in debug): the forward pass gives
        ///     <c>hi[i] ≤ hi[i−1] + G</c> and <c>lo[i] ≥ lo[i−1] − G</c>; the backward pass gives
        ///     <c>hi[i−1] ≤ hi[i] + G</c> and <c>lo[i−1] ≥ lo[i] − G</c>, i.e. <c>hi[i] ≥ hi[i−1] − G</c> and
        ///     <c>lo[i] ≤ lo[i−1] + G</c>. For any <c>p[i−1] ∈ [lo[i−1], hi[i−1]]</c> the interval
        ///     <c>I = [max(lo[i], p[i−1] − G), min(hi[i], p[i−1] + G)]</c> is non-empty: <c>lo[i] ≤ hi[i]</c>,
        ///     <c>lo[i] ≤ p[i−1] + G</c>, <c>p[i−1] − G ≤ hi[i]</c> and <c>p[i−1] − G ≤ p[i−1] + G</c>. The
        ///     returned <c>clamp(g[i], I)</c> therefore lies in <c>[lo[i], hi[i]]</c> and within <c>G</c> of
        ///     <c>p[i−1]</c>; induction from <c>p[0] ∈ [lo[0], hi[0]]</c> yields a feasible profile. Infeasible
        ///     stations are removed from the carve, so the argument holds on every remaining feasible interval.
        /// </summary>
        private static float[] BuildProfile(
            float[] stations,
            float[] ground,
            bool[] pinned,
            float[] pinHeights,
            float[] lo,
            float[] hi,
            bool[] noCarve,
            float ratio)
        {
            var profile = new float[ground.Length];
            for (var i = 0; i < ground.Length; i++)
            {
                if (pinned[i])
                {
                    profile[i] = pinHeights[i];
                    continue;
                }

                if (noCarve[i])
                {
                    profile[i] = ground[i];
                    continue;
                }

                if (i == 0)
                {
                    profile[i] = ClampSafe(ground[i], lo[i], hi[i]);
                    continue;
                }

                var step = ratio * Math.Max(0f, stations[i] - stations[i - 1]);
                var lower = Math.Max(lo[i], profile[i - 1] - step);
                var upper = Math.Min(hi[i], profile[i - 1] + step);
                profile[i] = ClampSafe(ground[i], lower, upper);
            }

            return profile;
        }

        private static float ClampSafe(float value, float min, float max)
        {
            if (min > max)
                return 0.5f * (min + max);
            return value < min ? min : value > max ? max : value;
        }

        private static void RecordSpans(
            float[] stations, float[] ground, bool[] noCarve, List<InfeasibleSpan> spans)
        {
            var i = 0;
            while (i < noCarve.Length)
            {
                if (!noCarve[i])
                {
                    i++;
                    continue;
                }

                var first = i;
                while (i + 1 < noCarve.Length && noCarve[i + 1])
                    i++;
                var last = i;
                i++;
                spans.Add(BuildSpan(stations, ground, first, last));
            }
        }

        private static InfeasibleSpan BuildSpan(float[] stations, float[] ground, int first, int last)
        {
            var left = first > 0 ? first - 1 : first;
            var right = last + 1 < stations.Length ? last + 1 : last;
            var spanMeters = stations[right] - stations[left];
            var delta = Math.Abs(ground[right] - ground[left]);
            var requiredGrade = spanMeters > 0.01f
                ? (float)(Math.Atan(delta / spanMeters) * 180.0 / Math.PI)
                : 0f;

            var cut = 0f;
            var fill = 0f;
            if (spanMeters > 0.01f)
            {
                for (var k = first; k <= last; k++)
                {
                    var t = (stations[k] - stations[left]) / spanMeters;
                    var ramp = ground[left] + (ground[right] - ground[left]) * t;
                    cut = Math.Max(cut, ground[k] - ramp);
                    fill = Math.Max(fill, ramp - ground[k]);
                }
            }

            return new InfeasibleSpan(
                first,
                last,
                stations[first],
                stations[last],
                Math.Max(0f, stations[last] - stations[first]),
                requiredGrade,
                Math.Max(0f, cut),
                Math.Max(0f, fill));
        }

#if DEBUG
        private static void AssertFeasible(
            float[] stations,
            float[] ground,
            bool[] pinned,
            float[] pinHeights,
            float[] lo,
            float[] hi,
            bool[] noCarve,
            float[] profile,
            float ratio)
        {
            for (var i = 0; i < profile.Length; i++)
            {
                if (float.IsNaN(profile[i]) || float.IsInfinity(profile[i]))
                    throw new InvalidOperationException("HighwayProfileEnvelope: non-finite profile at " + i);

                if (pinned[i] && Math.Abs(profile[i] - pinHeights[i]) > EpsilonMeters)
                    throw new InvalidOperationException("HighwayProfileEnvelope: pin moved at station " + i);

                if (noCarve[i])
                    continue;

                if (profile[i] < lo[i] - EpsilonMeters || profile[i] > hi[i] + EpsilonMeters)
                    throw new InvalidOperationException("HighwayProfileEnvelope: profile outside bounds at " + i);

                if (i == 0 || noCarve[i - 1])
                    continue;

                var step = ratio * Math.Max(0f, stations[i] - stations[i - 1]);
                if (Math.Abs(profile[i] - profile[i - 1]) > step + EpsilonMeters)
                    throw new InvalidOperationException("HighwayProfileEnvelope: grade exceeded at station " + i);
            }
        }
#endif
    }
}
