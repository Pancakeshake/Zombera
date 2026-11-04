using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The pure cross-section of a ramp embankment: a flat carriageway band, then a slope-limited run out to
    ///     the pre-stamp ground, with the toe smoothed so there is no crease.
    /// </summary>
    /// <remarks>
    ///     Kept as arithmetic with no Terrain, no buffers and no logging so the offline lab and the unit tests can
    ///     exercise the exact rule the stamper writes. The caller owns the world/cell conversion, the overlap
    ///     rule and the protection caps.
    /// </remarks>
    public static class BridgeRampEmbankment
    {
        /// <summary>Default side slope: 1 vertical to 2 horizontal, i.e. 26.6 degrees.</summary>
        public const float DefaultSlopeRunPerMetre = 2f;

        /// <summary>Default smooth-out distance at the toe, in metres.</summary>
        public const float DefaultToeBlendMeters = 2f;

        /// <summary>
        ///     Height at a lateral offset from the ramp centreline, or false when the offset is outside the
        ///     footprint the cap allows.
        /// </summary>
        /// <param name="crestWorldY">The carriageway height at this station (the stored profile target).</param>
        /// <param name="naturalWorldY">Pre-stamp ground at this cell.</param>
        /// <param name="lateralMeters">Absolute lateral offset from the centreline.</param>
        /// <param name="crestHalfWidthMeters">Half width of the flat carriageway + verge.</param>
        /// <param name="slopeRunPerMetre">Horizontal run per 1 m of rise (2 = 1:2 = 26.6 degrees).</param>
        /// <param name="capLateralMeters">Lateral room before another ground claim; the slope re-grades to meet
        /// natural ground at this offset instead of at the 1:2 toe.</param>
        /// <param name="toeBlendMeters">Smooth-out distance at the toe (0 disables it).</param>
        public static bool TryResolveHeight(
            float crestWorldY,
            float naturalWorldY,
            float lateralMeters,
            float crestHalfWidthMeters,
            float slopeRunPerMetre,
            float capLateralMeters,
            float toeBlendMeters,
            out float height)
        {
            height = crestWorldY;
            var crest = Mathf.Max(0.5f, crestHalfWidthMeters);
            var lateral = Mathf.Abs(lateralMeters);
            if (lateral <= crest)
                return true;

            var cap = Mathf.Max(crest, capLateralMeters);
            var available = cap - crest;
            if (available <= 0.0001f)
                return false;

            var run = lateral - crest;
            if (run > available + 0.0001f)
                return false;

            var slope = Mathf.Max(0.25f, slopeRunPerMetre);
            var blend = Mathf.Max(0f, toeBlendMeters);
            var rise = Mathf.Abs(crestWorldY - naturalWorldY);
            if (rise <= 0.0001f)
            {
                height = naturalWorldY;
                return true;
            }

            var oneToOneRun = rise * slope;
            if (oneToOneRun <= available + 0.0001f)
            {
                // The default 1:2 slope fits: fall (fill) or rise (cut) at the fixed gradient, then smooth into
                // natural ground over the last toeBlend metres so the toe is not a crease.
                var direction = crestWorldY > naturalWorldY ? -1f : 1f;
                var raw = crestWorldY + direction * run / slope;
                var toeDistance = oneToOneRun - run;
                height = SmoothToe(raw, naturalWorldY, toeDistance, blend);
                return true;
            }

            // A ground claim caps the run. Re-grade the whole side to meet natural ground AT the cap: this is
            // the steeper slope the report quotes for a capped end, and it leaves no wall at the cap.
            var capped = crestWorldY + (naturalWorldY - crestWorldY) * (run / available);
            var cappedToe = available - run;
            height = SmoothToe(capped, naturalWorldY, cappedToe, blend);
            return true;
        }

        /// <summary>The slope actually used at a capped end, in degrees.</summary>
        public static float CappedSlopeDegrees(float crestWorldY, float naturalWorldY, float availableRunMeters)
        {
            if (availableRunMeters <= 0.0001f)
                return 90f;
            return Mathf.Atan2(Mathf.Abs(crestWorldY - naturalWorldY), availableRunMeters) * Mathf.Rad2Deg;
        }

        /// <summary>
        ///     The 1:2 run a rise needs, in metres. A 20 m cut therefore needs 40 m a side; the report uses this to
        ///     say how wide a footprint is.
        /// </summary>
        public static float RequiredRunMeters(float riseMeters, float slopeRunPerMetre) =>
            Mathf.Abs(riseMeters) * Mathf.Max(0.25f, slopeRunPerMetre);

        private static float SmoothToe(float value, float naturalWorldY, float distanceToToe, float blend)
        {
            if (blend <= 0.0001f || distanceToToe >= blend)
                return value;

            var t = Mathf.Clamp01(distanceToToe / blend);
            var smooth = t * t * (3f - 2f * t);
            return naturalWorldY + (value - naturalWorldY) * smooth;
        }
    }
}
