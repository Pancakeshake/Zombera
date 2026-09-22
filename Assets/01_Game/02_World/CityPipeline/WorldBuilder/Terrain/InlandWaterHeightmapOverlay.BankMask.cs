using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The BANK-AREA weighting mask the smoothing pass brushes with, evaluated per heightmap sample.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A MASK AND NOT THE WHOLE CORRIDOR. A smoothing pass with a hard edge does not remove a step, it MOVES
    ///     it to the edge of the mask - the same mistake `RiverLipWidthMeters = 12` made, and the reason that band is
    ///     30 m now. The weight therefore has to be zero at BOTH ends of what it smooths, so the pass fades itself
    ///     out and cannot introduce a seam where it stops.
    ///     </para>
    ///     <para>
    ///     THE SHAPE IS ONE HUMP: zero across the bed, full at the waterline, zero out on the land. That is the
    ///     owner's own hand edit reproduced as a mask - §7.66 recovered it from `terrain-diff`, and the two things it
    ///     is emphatic about are exactly the two ends the hump protects. The bed plateau stayed flat (+5.4..+5.8 m
    ///     across +/-5 m) and the waterline stayed pinned (+/-15 m), so neither may be blurred; what they DID sculpt
    ///     is the transition between them, which is where the weight is 1.
    ///     </para>
    ///     <para>
    ///     IT IS THE OWNER'S BRUSH, LITERALLY. Unity's Smooth Height is
    ///     `h &lt;- lerp(h, mean(neighbourhood), opacity * falloff(distance))` at heightmap resolution. This returns
    ///     the `falloff` term; <see cref="InlandWaterBankSmoothing" /> supplies the rest. The owner: *"the problem is
    ///     usually resolved by me manually using my smooth height brush over the bank area at 100 opacity."*
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterHeightmapOverlay
    {
        /// <summary>
        ///     How strongly the bank-smoothing pass may act at a world position: 0 in the bed, 1 at the waterline,
        ///     0 out on the land. Outside the corridor it is 0 and the pass does nothing at all.
        /// </summary>
        /// <remarks>
        ///     THERE IS NO LAKE-SHORE GUARD HERE ANY MORE, AND ITS REMOVAL WAS THE OWNER'S CALL. A 45 m exclusion
        ///     around every lake outline protected the shore and left the carve's staircase standing bare where the
        ///     brush was most needed - *"a section got unblurred back to the original hard carve."* The brush runs the
        ///     whole river corridor again; what keeps the shore up is the bank being RAISED before the brush sees it
        ///     (<see cref="ApplyLakeShoreBank" />), which is the owner's own remedy: raise the bank, then blend it.
        /// </remarks>
        public float BankSmoothWeight(float worldX, float worldZ)
        {
            var cellX = Mathf.FloorToInt((worldX - _originXZ.x) / _fieldCellSize);
            var cellZ = Mathf.FloorToInt((worldZ - _originXZ.y) / _fieldCellSize);
            if (cellX < 0 || cellZ < 0 || cellX >= _fieldWidth || cellZ >= _fieldHeight)
                return 0f;

            // NO WATER-CLASS EXCLUSION HERE, AND THAT IS THE ONE PLACE THIS MASK DELIBERATELY DIVERGES FROM
            // `Resolve`. The overlay must yield to a lake or an ocean cell - that ground belongs to that feature and
            // re-carving it is §7.64. A BLUR is not a re-carve: it moves nothing to a new place, it only takes the
            // roughness off ground that is already there.
            //
            // The exclusion was also costing the two stations that needed the pass most. `BANKCOV` found the only
            // zero-weight runs on the whole 2854 m river at the LAKE END, and the worst surviving bank step in
            // `river-bank` is `1.96 m` at **control 0 (3374, 6018) - the lake outlet**. The mask was declining to
            // brush precisely where the ground was roughest, because the coarse cells there classify as Lake.
            //
            // The field bounds test stays: outside the planning field there is no geometry to measure against.
            if (cellX < 0 || cellZ < 0 || cellX >= _fieldWidth || cellZ >= _fieldHeight)
                return 0f;

            var indices = ResolveCellSegments(worldX, worldZ);
            if (indices == null || indices.Count == 0)
                return 0f;

            if (!TryResolveNearestBand(indices, worldX, worldZ, out var distance, out var half, out _))
                return 0f;

            // OUT ON THE LAND: past the corridor edge the carve owns nothing, so there is nothing to brush and
            // blurring here would only soften the landscape itself.
            if (distance >= InlandWaterFootprintPlan.RiverCorridorMarginMeters)
                return 0f;

            // THE CHANNEL AND ITS WATERLINE ARE PROTECTED ABSOLUTELY, AND THIS IS NOT A PREFERENCE - IT MEASURED.
            //
            // The first version of this mask faded in from the BED's edge instead, which left the waterline inside the
            // brush. A blur at the edge reaches ~2 sigma inward, and everything in there is the channel ramp falling
            // toward the bed, so the pinned `rim` was pulled DOWN - and `river-carve` priced it immediately:
            // **proud 59 -> 352 of 400 stations**, `meeting the water` 171 -> 19. The ribbon's edge is at exactly
            // `half`, where the profile deliberately holds `level + RiverLipAboveSurfaceMeters`, so a weight there is
            // a weight on the one value the whole edge treatment exists to place.
            if (distance <= half)
                return 0f;

            // Full strength by `half + innerFade`, which leaves the ramp outside the brush entirely while still
            // reaching 1 well before the owner's 63 m marker.
            var rise = Mathf.Clamp01((distance - half) / BankSmoothInnerFadeMeters);
            var riseWeight = rise * rise * (3f - 2f * rise);

            // FULL STRENGTH ACROSS THE BANK, and the distance is the owner's, not a guess. They placed two
            // capsules in the scene to mark it; measured against the spine they sit at **69.12 m and 56.81 m**
            // (`halfWidthThere` 19.50 at both, segments 100 and 101), so ~63 m out - which is essentially the whole
            // 70 m corridor the carve owns. The mask used to die at `half + RiverLipWidthMeters` = 49.5 m, well
            // short of that, which is why the pass measured almost inert: it was brushing the part that was already
            // smooth and stopping before the roughness.
            if (distance <= BankSmoothFullStrengthMeters)
                return riseWeight;

            // THE BAND SIDE: fade out to the corridor edge so the pass leaves no seam where it stops. Short by
            // design - the remaining 7 m - because the zero has to land inside ground the carve actually owns.
            var fall = 1f - Mathf.Clamp01(
                (distance - BankSmoothFullStrengthMeters) /
                Mathf.Max(1f, InlandWaterFootprintPlan.RiverCorridorMarginMeters - BankSmoothFullStrengthMeters));
            return riseWeight * fall * fall * (3f - 2f * fall);
        }

        /// <summary>
        ///     How far outside the waterline the brush takes to reach full strength, in metres.
        /// </summary>
        /// <remarks>
        ///     INSIDE THIS BAND THE WEIGHT IS DELIBERATELY PARTIAL, because the value it would otherwise blur is the
        ///     channel ramp - the profile's own descent from the waterline to the bed. Twenty metres puts full
        ///     strength at 39.5 m from the spine, comfortably inside the owner's 63 m marker and well outside the
        ///     30 m lip band the carve itself shapes.
        /// </remarks>
        public const float BankSmoothInnerFadeMeters = 20f;

        /// <summary>
        ///     How far from the spine the smoothing pass runs at FULL strength, in metres.
        /// </summary>
        /// <remarks>
        ///     MEASURED FROM THE OWNER'S OWN MARKERS, not chosen. They added two capsules to the scene to say where
        ///     the brush should be at 100% opacity; `CAPDIST` puts them 69.12 m and 56.81 m from the spline, so the
        ///     value is their midpoint rounded toward the nearer one. **If the capsules move, this moves with them** -
        ///     it is a recorded measurement, not a tuning knob, and the pipeline cannot read scene props without
        ///     giving up determinism.
        /// </remarks>
        public const float BankSmoothFullStrengthMeters = 63f;

        /// <summary>
        ///     The nearest segment that actually reaches this point, with the interpolated half-widths the mask is
        ///     measured against, and the water level there.
        /// </summary>
        /// <remarks>
        ///     NEAREST, for the same reason §7.68 had to fix the lip: the controls are ~28 m apart and the band is
        ///     30 m, so several segments reach any given bank sample, and a segment 60 m away measures this point
        ///     against a band it is nowhere near.
        ///     <para>
        ///     <paramref name="level" /> is what the bank raise measures its lift against. The bank beside the river is
        ///     a bank for the RIVER, whose surface near the outlet falls 10 m in the first 63 m - so a raise taken from
        ///     the LAKE's surface would stand 10 m proud of the water it is supposed to border.
        ///     </para>
        /// </remarks>
        private bool TryResolveNearestBand(
            System.Collections.Generic.List<int> indices, float worldX, float worldZ,
            out float distance, out float half, out float level)
        {
            distance = float.PositiveInfinity;
            half = 0f;
            level = 0f;

            for (var k = 0; k < indices.Count; k++)
            {
                var index = indices[k];
                var ax = _segmentAX[index];
                var az = _segmentAZ[index];
                var abX = _segmentAbX[index];
                var abZ = _segmentAbZ[index];
                var lengthSq = _segmentLengthSq[index];
                var dx = worldX - ax;
                var dz = worldZ - az;
                var t = lengthSq <= 0.0001f ? 0f : Mathf.Clamp01((dx * abX + dz * abZ) / lengthSq);

                var ex = worldX - (ax + t * abX);
                var ez = worldZ - (az + t * abZ);
                var distanceSq = ex * ex + ez * ez;
                if (distanceSq > _segmentMaxBankSq[index])
                    continue;

                var candidate = Mathf.Sqrt(distanceSq);
                var segment = _segments[index];
                if (candidate >= distance)
                    continue;

                distance = candidate;
                half = Mathf.Lerp(segment.A.TargetWetHalfWidthMeters, segment.B.TargetWetHalfWidthMeters, t);
                level = Mathf.Lerp(segment.A.SurfaceWorldY, segment.B.SurfaceWorldY, t);
            }

            return !float.IsPositiveInfinity(distance);
        }
    }
}
