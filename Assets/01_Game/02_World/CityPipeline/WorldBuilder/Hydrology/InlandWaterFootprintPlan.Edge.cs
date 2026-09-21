using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Concealed-edge and bank-freeboard data for footprint control points.
    /// <para>
    /// The rendered Crest ribbon reaches <see cref="Point.TargetWetHalfWidthMeters"/> from the
    /// medial spine. The true shoreline sits one concealed band <i>inside</i> that edge, and terrain
    /// is raised above the water surface across the band so the mesh always ends buried in land
    /// instead of in open air. This partial owns the per-point values and their profile fallbacks;
    /// the carver applies them.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// Fills per-point concealed-edge and bank-freeboard defaults from the profile. Runs after
        /// adaptive control-point insertion so every point carries a value, and point edits that
        /// leave the fields at zero still resolve through the profile fallbacks below.
        /// </summary>
        public void ApplyProfileEdgeDefaults(HydrologyProfile profile)
        {
            if (profile == null)
                return;

            for (var f = 0; f < _features.Count; f++)
            {
                var points = _features[f]?.Points;
                if (points == null)
                    continue;

                for (var p = 0; p < points.Count; p++)
                {
                    var point = points[p];
                    if (point.ConcealedEdgeMeters <= 0f)
                        point.ConcealedEdgeMeters = profile.InlandWaterEdgeBurialMeters;
                    if (point.BankFreeboardMeters <= 0f)
                        point.BankFreeboardMeters = profile.InlandWaterBankFreeboardMeters;
                    // After conceal, because the shoreline the bed is measured from depends on it.
                    if (point.BedHalfWidthMeters <= 0f)
                        point.BedHalfWidthMeters = ResolveInteriorBedHalfWidth(point, profile);
                }
            }
        }

        /// <summary>
        /// Concealed band actually usable at a point. Never wider than half the rendered half-width:
        /// a narrow channel must still show open water, and the shoreline must never reach or cross
        /// the spine. A wide lake uses the full requested band; a 32 m river uses 8 m a side.
        /// </summary>
        public static float ResolveConcealedEdge(Point point, HydrologyProfile profile)
        {
            if (point == null)
                return 0f;

            // THE WIDTH CONTRACT WINS. When the control carries an explicit carve opening, the concealed band is
            // the difference between the two authored widths - 0.5 m a side for a 40 m ribbon over a 39 m opening.
            // Resolving it from a FRACTION of the rendered width instead made it scale with every repair pass and
            // every retune: at the shipped 0.489 fraction a 20 m half-width concealed 9.78 m a side, so the
            // waterline collapsed to 10.2 m under a 40 m ribbon and the carve never dug the width the water drew.
            var rendered = point.ResolveRenderedHalfWidth();
            if (point.CarveOpeningHalfWidthMeters > 0f && rendered > 0f)
                return Mathf.Clamp(rendered - point.CarveOpeningHalfWidthMeters, 0f, rendered);

            var requested = point.ConcealedEdgeMeters > 0f
                ? point.ConcealedEdgeMeters
                : profile != null ? profile.InlandWaterEdgeBurialMeters : 0f;
            var tuning = profile != null ? profile.RiverCarveTuning : null;
            if (tuning != null && point.ConcealedEdgeMeters <= 0f)
                requested = point.TargetWetHalfWidthMeters * tuning.EdgeBurialFraction;
            var cap = Mathf.Max(0f, point.TargetWetHalfWidthMeters * 0.5f);
            return Mathf.Clamp(requested, 0f, cap);
        }

        /// <summary>Minimum height of raised perimeter terrain above the water surface.</summary>
        public static float ResolveBankFreeboard(Point point, HydrologyProfile profile)
        {
            if (point == null)
                return 0f;

            var requested = point.BankFreeboardMeters > 0f
                ? point.BankFreeboardMeters
                : profile != null ? profile.InlandWaterBankFreeboardMeters : 0f;
            var tuning = profile != null ? profile.RiverCarveTuning : null;
            if (tuning != null && point.BankFreeboardMeters <= 0f)
                requested = tuning.BankFreeboardMeters;
            return Mathf.Max(0f, requested);
        }

        /// <summary>
        /// True shoreline radius from the spine: the rendered extent less the concealed band, so the
        /// waterline always sits inside the spline edge.
        /// </summary>
        /// <remarks>
        ///     When the control carries an explicit carve opening, that opening IS the answer - returned directly,
        ///     not re-derived from the rendered extent. The fit narrows <c>TargetWetHalfWidthMeters</c> and is
        ///     entitled to; going through the subtraction would then move the waterline with it and let the trench
        ///     drift away from the ribbon the renderer is still drawing at a fixed radius.
        /// </remarks>
        public static float ResolveShorelineHalfWidth(Point point, HydrologyProfile profile)
        {
            if (point == null)
                return 0f;

            if (point.CarveOpeningHalfWidthMeters <= 0f)
                return Mathf.Max(0f, point.TargetWetHalfWidthMeters - ResolveConcealedEdge(point, profile));

            // CAPPED AT THE RENDERED EXTENT, which is NOT the re-derivation the remark above forbids. That ban is on
            // going back through `TargetWetHalfWidthMeters`, which the fit narrows; the RENDERED width is write-once
            // and is what the renderer actually draws, so capping to it cannot let the trench drift off the ribbon.
            //
            // Without the cap the opening is a bare PROFILE constant and a river authored narrower than it is carved
            // WIDER THAN ITS OWN WATER. The shipped profile opens 39 m, so a 20 m river got a 39 m trench whose
            // `ConcealedEdgeOverlapMeters` was pinned at zero - no concealed band at all, and nearly double the
            // excavation the water needs. Measured on the narrow-river fixture: a 19.5 m shoreline against a 10 m
            // ribbon half-width. Production is unaffected: every authored river is at or above the 40 m width floor,
            // so its rendered extent already exceeds the opening and the cap does not bind.
            var rendered = point.ResolveRenderedHalfWidth();
            return rendered > 0f
                ? Mathf.Min(point.CarveOpeningHalfWidthMeters, rendered)
                : point.CarveOpeningHalfWidthMeters;
        }

        /// <summary>
        /// Interior bed radius where clearance is actually held: the shoreline less the underwater
        /// shore blend, with the blend capped to half the shoreline so a positive interior bed always
        /// survives. Without that cap the project's wide <c>ShoreBlendWidthMeters</c> drives the bed to
        /// zero at ordinary river widths, which would leave clearance required nowhere - and the
        /// pre-existing bed-clearance validation samples the wet footprint expecting a bed.
        /// </summary>
        public static float ResolveInteriorBedHalfWidth(Point point, HydrologyProfile profile)
        {
            if (point == null)
                return 0f;

            var shoreline = ResolveShorelineHalfWidth(point, profile);
            if (point.BedHalfWidthMeters > 0f)
                return Mathf.Min(point.BedHalfWidthMeters, shoreline);

            var shoreBlend = Mathf.Max(0f, profile != null ? profile.ShoreBlendWidthMeters : 0f);
            return Mathf.Max(0f, shoreline - Mathf.Min(shoreBlend, shoreline * 0.5f));
        }

        /// <summary>
        ///     Outer edge of the carve: the rendered wet extent plus the bank shoulder, which is where the
        ///     cross-section's influence ends and the terrain is untouched.
        /// </summary>
        /// <remarks>
        ///     Lives here rather than on the carver because the cross-section evaluator needs it too, and a second
        ///     copy on the heightmap side would be a second definition of where the trench ends.
        /// </remarks>
        public static float ResolveBankRadius(Point point, HydrologyProfile profile)
        {
            if (point == null)
                return 0f;

            var shoulder = point.BankShoulderMeters > 0f
                ? point.BankShoulderMeters
                : profile != null ? profile.CarveShoulderWidthMeters : 0f;
            var tuning = profile != null ? profile.RiverCarveTuning : null;
            if (tuning != null && point.BankShoulderMeters <= 0f)
                shoulder = tuning.BankShoulderMeters;
            return point.ResolveRenderedHalfWidth() + Mathf.Max(0f, shoulder);
        }

        /// <summary>
        ///     Interior bed radius from the authored tuning, or a negative value when there is no override.
        ///     <para>
        ///     RIVERS and LAKES have SEPARATE knobs. A river takes <c>BedWidthFraction</c> directly. A lake uses
        ///     <c>LakeBedWidthFraction</c> only when it is non-zero, because the same fraction cannot serve both:
        ///     a lake's shoreline is an order of magnitude wider, and applying the river fraction to a 230 m lake
        ///     shoreline cut its bed from 198 m to 115 m and failed the lake bed gate by 7.10 m against a 4.00 m
        ///     requirement. Default 0 leaves every lake on its classic shore-blend bed.
        ///     </para>
        /// </summary>
        public static float ResolveTunedBedHalfWidth(Point point, HydrologyProfile profile, bool isRiver)
        {
            var tuning = profile != null ? profile.RiverCarveTuning : null;
            if (tuning == null || point == null)
                return -1f;

            var fraction = isRiver ? tuning.BedWidthFraction : tuning.LakeBedWidthFraction;
            if (fraction <= 0f)
                return -1f;

            return Mathf.Max(0f, ResolveShorelineHalfWidth(point, profile) * fraction);
        }
    }
}
