// Pure verdicts for the landscaping L3 live probe, Unity-free so the editor probe and the offline
// NUnit project share exactly ONE copy of every threshold and decision:
//   * the owner's conditional commit rule (strict / engine-bound / failed),
//   * the collider tolerance and the "changed" test,
//   * terrain-relative -> world Y, and the region-rebake bounds built from a world ground height.
// No behaviour lives here that the probe did not already apply; the moves are literal.
using System;

namespace Zombera.Landscaping
{
    /// <summary>Verdict helpers for the L3 probe. Every function is pure; no Unity types.</summary>
    public static class LandscapeL3Verdicts
    {
        /// <summary>Strict commit gate: p95 of the whole commit must be &lt;= 1 ms; never weakened.</summary>
        public const float MaxCommitP95Ms = 1f;

        /// <summary>Owner decision: commit p95 &lt;= 3.0 ms is accepted ONLY when the commit is engine-bound.</summary>
        public const float EngineBoundCommitP95Ms = 3f;

        /// <summary>Owner decision: commit p50 &lt;= 1.0 ms is part of the engine-bound acceptance.</summary>
        public const float MaxCommitP50Ms = 1f;

        /// <summary>Owner decision: otherMs p95 &lt;= 0.5 ms; above it the gate stays failed, with no loosening.</summary>
        public const float MaxCommitOtherP95Ms = 0.5f;

        /// <summary>Engine-bound means setHeightsDelayLodMs p95 &gt; 1 ms; the 3.0 ms acceptance holds only then.</summary>
        public const float EngineBoundSetHeightsP95Ms = 1f;

        /// <summary>A collider sample resolves when its world Y is within this of the expected world Y.</summary>
        public const float ColliderToleranceM = 0.05f;

        /// <summary>A baseline sample counts as changed at this world-height difference or more.</summary>
        public const float ChangedThresholdM = 0.05f;

        /// <summary>Half the XZ side of the probe's region-rebake box.</summary>
        public const float RebakeHalfWidthM = 12f;

        /// <summary>Half the vertical extent of the probe's region-rebake box.</summary>
        public const float RebakeHalfHeightM = 3f;

        /// <summary>Which branch decided the commit gate.</summary>
        public enum Rule
        {
            Failed,
            Strict,
            EngineBound,
        }

        /// <summary>The commit gate's branch and sub-conditions, as the report records them.</summary>
        public readonly struct CommitVerdict
        {
            public readonly Rule Rule;
            public readonly bool Strict;
            public readonly bool EngineBound;
            public readonly bool Pass;

            public CommitVerdict(Rule rule, bool strict, bool engineBound, bool pass)
            {
                Rule = rule;
                Strict = strict;
                EngineBound = engineBound;
                Pass = pass;
            }
        }

        /// <summary>
        ///     The owner's conditional commit gate (2026-10-30): strict is commit p95 &lt;= 1 ms;
        ///     engine-bound is setHeightsDelayLodMs p95 &gt; 1 ms AND otherMs p95 &lt;= 0.5 ms, which accepts
        ///     p95 &lt;= 3 ms only when commit p50 &lt;= 1 ms. With no breakdown samples (count 0) only
        ///     strict applies. Counts are passed separately because a missing sample set is a fact.
        /// </summary>
        public static CommitVerdict Commit(int commitCount, float commitP50, float commitP95,
                                           int setHeightsCount, float setHeightsP95,
                                           int otherCount, float otherP95)
        {
            bool strict = commitCount > 0 && commitP95 <= MaxCommitP95Ms;
            bool engineBound = setHeightsCount > 0 && otherCount > 0 &&
                               setHeightsP95 > EngineBoundSetHeightsP95Ms &&
                               otherP95 <= MaxCommitOtherP95Ms;
            bool pass = strict || (engineBound && commitP95 <= EngineBoundCommitP95Ms &&
                                   commitP50 <= MaxCommitP50Ms);
            Rule rule = pass
                ? (strict ? Rule.Strict : Rule.EngineBound)
                : Rule.Failed;
            return new CommitVerdict(rule, strict, engineBound, pass);
        }

        /// <summary>The report label for a rule: strict | engine-bound | failed.</summary>
        public static string Name(Rule rule) => rule switch
        {
            Rule.Strict => "strict",
            Rule.EngineBound => "engine-bound",
            _ => "failed",
        };

        /// <summary>A collider hit at the expected world Y (within tolerance) resolves the sample.</summary>
        public static bool ColliderResolved(float hitY, float expectedY) =>
            Math.Abs(hitY - expectedY) <= ColliderToleranceM;

        /// <summary>Both heights are WORLD; the baseline comparison must not mix terrain-relative metres in.</summary>
        public static bool Changed(float expectedWorldY, float baselineWorldY) =>
            Math.Abs(expectedWorldY - baselineWorldY) >= ChangedThresholdM;

        /// <summary>
        ///     Terrain.SampleHeight is terrain-relative and excludes terrain.transform.position.y; the live
        ///     tiles sit at y = -200, so every world comparison must add the base. Pure arithmetic.
        /// </summary>
        public static float WorldY(float terrainY, float relativeHeight) => terrainY + relativeHeight;

        /// <summary>World-space region-rebake box around a world ground point; the ground is inside it.</summary>
        public static WorldAabb RebakeBounds(float centreX, float centreZ, float groundWorldY) =>
            new WorldAabb(centreX - RebakeHalfWidthM, groundWorldY - RebakeHalfHeightM,
                          centreZ - RebakeHalfWidthM, centreX + RebakeHalfWidthM,
                          groundWorldY + RebakeHalfHeightM, centreZ + RebakeHalfWidthM);
    }
}
