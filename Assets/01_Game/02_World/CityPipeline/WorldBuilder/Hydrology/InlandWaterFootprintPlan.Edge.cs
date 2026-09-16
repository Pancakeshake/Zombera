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
        public static float ResolveShorelineHalfWidth(Point point, HydrologyProfile profile) =>
            point == null
                ? 0f
                : Mathf.Max(0f, point.TargetWetHalfWidthMeters - ResolveConcealedEdge(point, profile));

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
