using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Adopts EdgeMismatch ribbon measurements into the footprint plan so repair can shrink an
    /// oversized MaxRiverWidth channel when Flatten would otherwise kill soft dig-depth.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// Shrinks features from prior EdgeMismatch measurements and syncs source river WidthMeters.
        /// </summary>
        public int AdoptEdgeMismatchWidths(InlandWaterFootprintReport report)
        {
            if (report?.Issues == null || report.Issues.Count == 0)
                return 0;

            var adopted = 0;
            for (var i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                if (issue.Failure != InlandWaterFootprintFailure.EdgeMismatch)
                    continue;
                if (issue.MeasuredMeters < MinCredibleBankMeters)
                    continue;
                if (!_byId.TryGetValue(issue.StableId, out var feature))
                    continue;

                // RIVERS ONLY. This caps the feature to the waterline the validator MEASURED, and a lake's
                // dipped end has no meaningful waterline: the water there is deliberately buried under the
                // ground that hides the ribbon's end cap, so the outward search meets ground above the surface
                // on its first step and reports a near-zero channel. Measured on seed 1 with the end curve in
                // place: lake 13308609463662049896 collapsed from a 361 m half-width to 3.3 m - every control
                // capped to the "waterline" of a concealed end, which is the thin straight sliver that ruined
                // the lake. A lake's width is one uniform half-width from its own area and axis; it is not
                // something to re-fit per control against a measurement that is designed not to exist there.
                if (!feature.IsRiver)
                    continue;

                var before = MaxFeatureHalfWidth(feature);
                CapFeatureHalfWidth(feature, issue.MeasuredMeters);
                SyncSourceRiverWidths(feature);
                if (MaxFeatureHalfWidth(feature) < before - 0.01f)
                    adopted++;
            }

            if (adopted > 0)
                Debug.Log(
                    $"[InlandWaterFootprint] AdoptEdgeMismatchWidths updates={adopted} " +
                    $"issues={report.CountOf(InlandWaterFootprintFailure.EdgeMismatch)}");
            return adopted;
        }

        private static float MaxFeatureHalfWidth(Feature feature)
        {
            var max = 0f;
            for (var i = 0; i < feature.Points.Count; i++)
                max = Mathf.Max(max, feature.Points[i].TargetWetHalfWidthMeters);
            return max;
        }

        /// <summary>Largest planned river half-width — used by carve repair progress logs.</summary>
        public float MaxRiverHalfWidthMeters()
        {
            var max = 0f;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature?.Points == null || feature.Kind != FeatureKind.River)
                    continue;
                max = Mathf.Max(max, MaxFeatureHalfWidth(feature));
            }

            return max;
        }

        /// <summary>
        ///     Propagates the ribbon's widths back onto the plan's river polyline.
        /// </summary>
        /// <remarks>
        ///     <see cref="RiverPolyline.WidthMeters" /> IS THE RENDERED WIDTH, and for a generated river the render is
        ///     a single radius with a multiplier of one - `HydrologySolver.BuildPolyline` fills this array with the
        ///     profile width uniformly and says so. Writing the fit's WORKING datum back into it (which is what this
        ///     did) published a width the renderer never uses and the fit is entitled to narrow: on seed 1 a
        ///     constrained endpoint adopted a measured 7.30 m half-width and this wrote 14.60 m into the polyline's
        ///     entry for that control, so the array that is documented as uniform held a 14.60 m river.
        ///     <para>
        ///     It is not merely cosmetic. The polyline is the SOURCE a rebuilt footprint reads its
        ///     <c>RenderedWetHalfWidthMeters</c> from, and the plan's footprint is discarded and rebuilt whenever the
        ///     water features are replaced - so a narrowed entry ratchets: the next build re-authors a 7.30 m rendered
        ///     half-width, which shrinks the carve envelope from 52 m to 39.3 m and drops the ribbon's width floor
        ///     with it. Publishing the AUTHORED width closes that ratchet without touching the fit, whose narrowed
        ///     target stays on the footprint point where it is actually consumed.
        ///     </para>
        /// </remarks>
        private void SyncSourceRiverWidths(Feature feature)
        {
            if (feature.Kind != FeatureKind.River || SourcePlan?.Rivers == null)
                return;
            for (var r = 0; r < SourcePlan.Rivers.Length; r++)
            {
                var river = SourcePlan.Rivers[r];
                if (river?.WidthMeters == null || river.StableId != feature.StableId)
                    continue;
                for (var i = 0; i < feature.Points.Count; i++)
                {
                    var point = feature.Points[i];
                    if (point.SourceIndex < 0 || point.SourceIndex >= river.WidthMeters.Length)
                        continue;
                    river.WidthMeters[point.SourceIndex] =
                        Mathf.Max(0.5f, point.AuthoredWetHalfWidthMeters > 0f
                            ? point.AuthoredWetHalfWidthMeters
                            : point.ResolveRenderedHalfWidth()) * 2f;
                }

                return;
            }
        }
    }
}
