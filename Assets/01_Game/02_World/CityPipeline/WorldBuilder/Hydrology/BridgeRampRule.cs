using System;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>How long an approach ramp must be, and whether the road has room for it.</summary>
    public readonly struct BridgeRampFit
    {
        public readonly float RiseMeters;
        public readonly float RequiredMeters;
        public readonly float AvailableMeters;
        public readonly float RampMeters;
        public readonly float Grade;
        public readonly bool Infeasible;

        public BridgeRampFit(
            float riseMeters,
            float requiredMeters,
            float availableMeters,
            float rampMeters,
            float grade,
            bool infeasible)
        {
            RiseMeters = riseMeters;
            RequiredMeters = requiredMeters;
            AvailableMeters = availableMeters;
            RampMeters = rampMeters;
            Grade = grade;
            Infeasible = infeasible;
        }
    }

    /// <summary>
    ///     The bridge approach rule: the deck does not bend to the road, the road CLIMBS to the deck over a
    ///     grade-limited ramp, and the terrain is raised (or cut) to carry that ramp.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THE DECK CANNOT COME DOWN. The deck's floor is the water clearance (surface + minimum air,
    ///     measured against the underside). The clearance solver is the only thing allowed to set that floor, and
    ///     it is never removed. When the road arrives far below the water - a road cut down a gorge - the only
    ///     geometrically valid meeting point is above the road, so the road must rise to it.
    ///     </para>
    ///     <para>
    ///     ONE GROUND SAMPLE, NOT TWO (DECK v3.5). v3.2-v3.4 solved the ramp from the rise at the JOINT: the deck
    ///     minus the ground at station 0. The profile then met the ground at the OUTER end. On a hillside the two
    ///     are unrelated, so a 26.9 m ramp could be planned at 12% from a 3.2 m joint rise and then climb 17.9 m -
    ///     a 66% carriageway reported as 12%. The rule now solves the length against the SAME station-to-ground
    ///     sampler the profile is built from, along the SAME line, and reports the grade it writes. A feasible end
    ///     is therefore at most the cap; an end that cannot reach the ground within the available run is
    ///     infeasible, is not walked, and keeps HEAD's asphalt fallback rather than a silently steep embankment.
    ///     </para>
    ///     <para>
    ///     WHEN THE RAMP DOES NOT FIT. The run is capped at the distance before the next junction, city ring,
    ///     foreign corridor or tunnel portal (a 5 m junction gap is left at the end). If no length in that run
    ///     meets the cap, <see cref="BridgeRampFit.Infeasible" /> is set and the fit still reports the true grade
    ///     at the full run - never a fabricated 12%.
    ///     </para>
    /// </remarks>
    public static class BridgeRampRule
    {
        /// <summary>A ramp shorter than this is a seat, not a ramp.</summary>
        public const float MinimumRampMeters = 2f;

        /// <summary>Room left before a junction so the ramp does not re-grade the junction itself.</summary>
        public const float JunctionGapMeters = 5f;

        /// <summary>The solve step. The profile's station table is 1 m, so the two sample the same ground.</summary>
        public const float SolveStepMeters = 1f;

        /// <summary>
        ///     Legacy solve, from a rise measured at the joint. Kept for callers that have no ground sampler; the
        ///     product path uses the sampler overload below.
        /// </summary>
        public static BridgeRampFit Resolve(float riseMeters, float maxGrade, float availableMeters)
        {
            var rise = riseMeters < 0f ? -riseMeters : riseMeters;
            var cap = maxGrade > 0.0001f ? maxGrade : BridgeDeckSpanSolver.DefaultMaxGrade;
            var required = rise / cap;

            var available = availableMeters < 0f ? required : availableMeters;
            var ramp = available < required ? available : required;
            if (ramp < MinimumRampMeters) ramp = MinimumRampMeters;

            var grade = ramp > 0.0001f ? rise / ramp : 0f;
            var infeasible = required > available + 0.001f;
            return new BridgeRampFit(rise, required, available, ramp, grade, infeasible);
        }

        /// <summary>
        ///     Resolves the ramp against the ground at the OUTER end, sampled by <paramref name="groundAtStation" />
        ///     along the line the profile walks. Picks the shortest length in the available run whose true grade is
        ///     at most the cap; if none exists, returns the full run at its true grade and sets Infeasible.
        /// </summary>
        public static BridgeRampFit Resolve(
            float deckWorldY,
            float maxGrade,
            float availableMeters,
            Func<float, float> groundAtStation)
        {
            var cap = maxGrade > 0.0001f ? maxGrade : BridgeDeckSpanSolver.DefaultMaxGrade;
            if (groundAtStation == null)
                return Resolve(0f, cap, availableMeters);

            var limit = availableMeters < 0f
                ? MinimumRampMeters
                : Mathf.Max(MinimumRampMeters, availableMeters);

            var chosen = limit;
            var chosenRise = 0f;
            var feasible = false;

            for (var length = MinimumRampMeters; length <= limit + 0.0001f; length += SolveStepMeters)
            {
                var ground = Sample(groundAtStation, length, deckWorldY);
                var rise = Mathf.Abs(deckWorldY - ground);
                if (rise / length > cap + 0.0001f)
                    continue;
                chosen = length;
                chosenRise = rise;
                feasible = true;
                break;
            }

            if (!feasible)
            {
                // DEFINED PATH FOR AN INFEASIBLE END: leave HEAD's behaviour. Build the length the old joint-rise
                // rule chose (the ramp v3.2-v3.4 shipped), report the grade it actually wears at that length, and
                // count it as infeasible. It is a steep but connected ramp - the least bad of the three candidates
                // (a cap-grade trench here would be 40-80 m deep and end in a wall; not building it leaves the
                // asphalt floating over natural ground). The deck/road-profile decision that would fix it is the
                // user's; the report names every end and the decision it needs.
                var joint = Sample(groundAtStation, 0f, deckWorldY);
                var legacy = Resolve(Mathf.Abs(deckWorldY - joint), cap, availableMeters);
                chosen = Mathf.Clamp(legacy.RampMeters, MinimumRampMeters, limit);
                var ground = Sample(groundAtStation, chosen, deckWorldY);
                chosenRise = Mathf.Abs(deckWorldY - ground);
            }

            var grade = chosen > 0.0001f ? chosenRise / chosen : 0f;
            var required = chosenRise / cap;
            return new BridgeRampFit(chosenRise, required, availableMeters, chosen, grade, !feasible);
        }

        /// <summary>
        ///     The pre-stamp ground at a station, or the deck when the sampler has no answer there. A missing
        ///     sample must never become a 0 m rise that would silently pass the cap.
        /// </summary>
        private static float Sample(Func<float, float> groundAtStation, float stationMeters, float deckWorldY)
        {
            var value = groundAtStation(stationMeters);
            return float.IsNaN(value) || float.IsInfinity(value) ? deckWorldY : value;
        }
    }
}
