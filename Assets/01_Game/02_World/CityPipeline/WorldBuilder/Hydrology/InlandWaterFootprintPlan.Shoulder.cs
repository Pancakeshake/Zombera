using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Slope-aware bank shoulder width.
    /// <para>
    /// The shoulder is the dry ground between the rendered water edge and the point where the carve stops
    /// touching the terrain. A fixed 32 m shoulder is correct on flat ground and wrong everywhere else: the
    /// cross-section has to carry the whole drop from the bank crest down to whatever the surrounding ground
    /// is, and over 32 m a 30 m drop is a 43 degree wall. That wall is what makes a carved river read as a
    /// canyon with faceted ribs instead of as a ditch in a valley.
    /// </para>
    /// <para>
    /// The Hermite blend's peak gradient is <c>1.5 * drop / shoulderWidth</c>, so the width a given drop needs
    /// is closed-form. This pass resolves it per control from BOTH lateral terrain samples and takes the
    /// larger, because the cross-section is symmetric and a one-sided widening would tilt the channel. It only
    /// ever WIDENS: <see cref="RiverCarveTuningProfile.BankShoulderMeters"/> is the floor, and
    /// <see cref="RiverCarveTuningProfile.MaxBankShoulderMeters"/> the ceiling.
    /// </para>
    /// <para>
    /// THE CEILING IS REAL AND IS REPORTED. On ground steeper than the limit the blend inherits the terrain's
    /// own fall and no width can bring it under <c>maxBankSlopeDegrees</c>; those controls stop at the cap and
    /// are counted, so the probe says "cap limited" instead of the gate pretending the limit held. River depth
    /// is untouched by any of this - the shoulder is measured outward from the rendered edge, so widening it
    /// moves no bed radius.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>Peak gradient of the Hermite smoothstep blend, as a multiple of the drop it carries.</summary>
        private const float HermitePeakSlopeFactor = 1.5f;

        /// <summary>
        /// Re-samples per widening step: the terrain sample moves out with the shoulder, so the answer is a
        /// brief fixpoint rather than one division.
        /// </summary>
        private const int ShoulderWideningSteps = 4;

        /// <summary>What the last <see cref="ApplySlopeAwareBankShoulders"/> pass resolved.</summary>
        public readonly struct ShoulderFitReport
        {
            public readonly int Controls;
            public readonly int Widened;
            public readonly int Capped;
            public readonly float WidestMeters;

            public ShoulderFitReport(int controls, int widened, int capped, float widestMeters)
            {
                Controls = controls;
                Widened = widened;
                Capped = capped;
                WidestMeters = widestMeters;
            }

            public static ShoulderFitReport Empty => new(0, 0, 0, 0f);
        }

        /// <summary>
        /// Widens every control's bank shoulder until the cross-section's blend fits
        /// <see cref="RiverCarveTuningProfile.MaxBankSlopeDegrees"/> over the terrain it has to merge into.
        /// </summary>
        /// <remarks>
        ///     Runs once, at footprint build time, against the natural terrain - the only moment the ground the
        ///     river is about to be dug into still exists. Every later reader (<c>ResolveBankRadius</c>, the
        ///     carver, the heightmap overlay, the perimeter gate) goes through the per-control value this writes,
        ///     so there is no second definition of where the trench ends.
        /// </remarks>
        public ShoulderFitReport ApplySlopeAwareBankShoulders(LandformField field, HydrologyProfile profile)
        {
            if (field == null || profile == null)
                return ShoulderFitReport.Empty;

            var tuning = profile.RiverCarveTuning;
            var floor = tuning != null ? tuning.BankShoulderMeters : profile.CarveShoulderWidthMeters;
            // WIDENING OFF IS A NO-OP, deliberately: every control keeps the value the build gave it, and every
            // reader falls back to the profile exactly as it did before this pass existed. That keeps the pass
            // from changing a single cross-section it was not asked to widen.
            if (floor <= 0f || (tuning != null && !tuning.HasSlopeAwareShoulder))
                return ShoulderFitReport.Empty;

            var ceiling = tuning != null ? tuning.MaxBankShoulderMeters : floor;
            var limitDegrees = tuning != null ? tuning.MaxBankSlopeDegrees : 45f;
            var limitTan = Mathf.Max(0.05f, Mathf.Tan(limitDegrees * Mathf.Deg2Rad));

            var controls = 0;
            var widened = 0;
            var capped = 0;
            var widest = floor;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                var points = feature?.Points;
                if (points == null || points.Count == 0)
                    continue;

                for (var p = 0; p < points.Count; p++)
                {
                    controls++;
                    var shoulder = ResolveShoulder(
                        field, points, p, profile, floor, ceiling, limitTan, out var hitCap);
                    points[p].BankShoulderMeters = shoulder;
                    if (shoulder > floor + 0.05f)
                        widened++;
                    if (hitCap)
                        capped++;
                    widest = Mathf.Max(widest, shoulder);
                }
            }

            return new ShoulderFitReport(controls, widened, capped, widest);
        }

        /// <summary>
        ///     The shoulder one control needs. Samples the ground on both sides at the candidate outer radius,
        ///     takes the larger drop from the bank crest, and asks how wide the Hermite blend has to be to carry
        ///     that drop under the slope limit.
        /// </summary>
        private static float ResolveShoulder(
            LandformField field,
            List<Point> points,
            int index,
            HydrologyProfile profile,
            float floor,
            float ceiling,
            float limitTan,
            out bool hitCap)
        {
            var point = points[index];
            hitCap = false;
            if (point == null)
                return floor;

            var crest = point.SurfaceWorldY + ResolveBankFreeboard(point, profile);
            var normal = ResolveBankDirection(points, index);
            var shoulder = floor;
            for (var step = 0; step < ShoulderWideningSteps; step++)
            {
                var reach = point.ResolveRenderedHalfWidth() + shoulder;
                var left = LandformFieldSampling.SampleBilinear(
                    field, point.CenterXZ.x + normal.x * reach, point.CenterXZ.y + normal.y * reach);
                var right = LandformFieldSampling.SampleBilinear(
                    field, point.CenterXZ.x - normal.x * reach, point.CenterXZ.y - normal.y * reach);
                var drop = Mathf.Max(Mathf.Abs(crest - left), Mathf.Abs(crest - right));
                var needed = HermitePeakSlopeFactor * drop / limitTan;
                if (needed <= shoulder + 0.05f)
                {
                    hitCap = shoulder >= ceiling - 0.05f && needed > ceiling;
                    return shoulder;
                }

                if (shoulder >= ceiling)
                    break;
                shoulder = Mathf.Min(needed, ceiling);
            }

            hitCap = shoulder >= ceiling;
            return shoulder;
        }
    }
}
