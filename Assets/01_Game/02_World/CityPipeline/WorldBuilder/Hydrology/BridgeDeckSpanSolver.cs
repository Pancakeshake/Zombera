using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>The two deck ends after grade and water-clearance resolution, plus what had to move.</summary>
    public readonly struct BridgeDeckSpan
    {
        public readonly float EntryWorldY;
        public readonly float ExitWorldY;
        public readonly float SpanMeters;
        public readonly float GradeRaiseMeters;
        public readonly float ClearanceRaiseMeters;

        public BridgeDeckSpan(
            float entryWorldY,
            float exitWorldY,
            float spanMeters,
            float gradeRaiseMeters,
            float clearanceRaiseMeters)
        {
            EntryWorldY = entryWorldY;
            ExitWorldY = exitWorldY;
            SpanMeters = spanMeters;
            GradeRaiseMeters = gradeRaiseMeters;
            ClearanceRaiseMeters = clearanceRaiseMeters;
        }

        /// <summary>Signed grade from entry to exit (positive = climbing).</summary>
        public float Grade => SpanMeters > 0.0001f
            ? (ExitWorldY - EntryWorldY) / SpanMeters
            : 0f;

        public bool GradeClamped => GradeRaiseMeters > 0.0001f;
        public bool ClearanceRaised => ClearanceRaiseMeters > 0.0001f;

        /// <summary>Deck top at a distance along the span, before the underside is taken off.</summary>
        public float TopAt(float distanceMeters)
        {
            if (SpanMeters <= 0.0001f)
                return EntryWorldY;

            var t = distanceMeters / SpanMeters;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return EntryWorldY + (ExitWorldY - EntryWorldY) * t;
        }
    }

    /// <summary>
    ///     Pure rule for a bridge deck that meets the arriving roads: the span runs straight from one bank's road
    ///     level to the other's, is capped to a maximum grade, and is raised as a whole until its underside clears
    ///     the water by the profile's minimum.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     NO UNITY TYPES. The height chain is the hard part of this feature, so it is a standalone unit-testable
    ///     rule; <see cref="WaterCrossingScanner" /> supplies the water samples and the bank levels.
    ///     </para>
    ///     <para>
    ///     THE DECK USED TO BE LEVEL at the higher bank plus clearance, which put it 3-21 m above the roads it was
    ///     meant to continue. The user's decision is that the deck meets the roads: a level span is now only
    ///     correct when the two banks happen to be level.
    ///     </para>
    /// </remarks>
    public static class BridgeDeckSpanSolver
    {
        public const float DefaultMinWaterClearanceMeters = 1f;

        /// <summary>
        ///     Factory cap on the deck grade (rise over run), and the ONE 0.12 literal for it. The profile's
        ///     serialized default, its null-profile fallback and the DECK lab all read this constant, so the
        ///     three cannot drift apart.
        /// </summary>
        /// <remarks>
        ///     0.12 rather than 0.08 because R200016's banks differ by 7.01 m over a 61.8 m span - an 11.3%
        ///     natural grade. That is drivable, and the user ruled out walls and ramps, so a cap below it would
        ///     step the low joint by 2.07 m for no gain.
        /// </remarks>
        public const float DefaultMaxGrade = 0.12f;

        public const float ClearanceProbeStepMeters = 1f;

        /// <summary>
        ///     Resolves both deck ends. <paramref name="waterSurfaceAtDistance" /> returns the water surface at a
        ///     distance along the span, or NaN where no water body covers that sample.
        /// </summary>
        /// <param name="entryBankY">Road level on the entry bank, without any bridge blend.</param>
        /// <param name="exitBankY">Road level on the exit bank, without any bridge blend.</param>
        /// <param name="spanMeters">Horizontal span between the two deck ends.</param>
        /// <param name="maxGrade">Steepest permitted deck grade (rise over run).</param>
        /// <param name="minWaterClearanceMeters">Required gap between the deck underside and the water surface.</param>
        /// <param name="deckUndersideOffsetMeters">Deck top minus underside, i.e. a NEGATIVE authored offset.</param>
        /// <param name="waterSurfaceAtDistance">Water sampler; may be null when the span has no water.</param>
        public static BridgeDeckSpan Solve(
            float entryBankY,
            float exitBankY,
            float spanMeters,
            float maxGrade,
            float minWaterClearanceMeters,
            float deckUndersideOffsetMeters,
            Func<float, float> waterSurfaceAtDistance)
        {
            if (float.IsNaN(entryBankY) || float.IsInfinity(entryBankY) ||
                float.IsNaN(exitBankY) || float.IsInfinity(exitBankY))
                return new BridgeDeckSpan(0f, 0f, 0f, 0f, 0f);

            spanMeters = spanMeters < 0f ? 0f : spanMeters;
            var entry = entryBankY;
            var exit = exitBankY;

            var gradeRaise = 0f;
            var cap = maxGrade < 0f ? 0f : maxGrade;
            if (spanMeters > 0.0001f && cap > 0f)
            {
                var delta = exit - entry;
                if (delta > cap * spanMeters)
                {
                    // Too steep climbing: raise the LOW (entry) end to the cap.
                    gradeRaise = exit - cap * spanMeters - entry;
                    entry = exit - cap * spanMeters;
                }
                else if (-delta > cap * spanMeters)
                {
                    gradeRaise = entry - cap * spanMeters - exit;
                    exit = entry - cap * spanMeters;
                }
            }

            var clearanceRaise = ResolveClearanceRaise(
                entry,
                exit,
                spanMeters,
                minWaterClearanceMeters,
                deckUndersideOffsetMeters,
                waterSurfaceAtDistance);
            if (clearanceRaise > 0f)
            {
                entry += clearanceRaise;
                exit += clearanceRaise;
            }

            return new BridgeDeckSpan(entry, exit, spanMeters, gradeRaise, clearanceRaise);
        }

        /// <summary>
        ///     Largest shortfall of the deck UNDERSIDE below water + minimum clearance, sampled every metre.
        /// </summary>
        private static float ResolveClearanceRaise(
            float entry,
            float exit,
            float spanMeters,
            float minClearance,
            float undersideOffset,
            Func<float, float> waterSurfaceAtDistance)
        {
            if (waterSurfaceAtDistance == null || spanMeters <= 0.0001f)
                return 0f;

            var required = minClearance < 0f ? 0f : minClearance;
            var steps = (int)Math.Ceiling(spanMeters / ClearanceProbeStepMeters);
            if (steps < 1)
                steps = 1;

            var worst = 0f;
            for (var i = 0; i <= steps; i++)
            {
                var distance = spanMeters * i / steps;
                var top = entry + (exit - entry) * (distance / spanMeters);
                var underside = top + undersideOffset;

                var surface = waterSurfaceAtDistance(distance);
                if (float.IsNaN(surface) || float.IsInfinity(surface))
                    continue;

                var shortfall = surface + required - underside;
                if (shortfall > worst)
                    worst = shortfall;
            }

            return worst;
        }
    }
}
