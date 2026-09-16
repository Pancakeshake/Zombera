using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Perimeter validation for inland water. Every <i>exposed</i> rendered spline edge must have
    /// terrain at least the configured bank freeboard above the water surface; otherwise the Crest
    /// ribbon ends in open air rather than buried in land.
    /// <para>
    /// Connections (river mouths, lake inlets/outlets, confluences) are deliberately exempt: the
    /// carver suppresses the raised bank there so the join stays open and height-continuous, so
    /// demanding freeboard on those samples would contradict the carve.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// Samples the concealed band around every exposed feature edge and reports each sample whose
        /// terrain is below <c>SurfaceWorldY + BankFreeboardMeters</c>. Appends to
        /// <paramref name="report"/> rather than clearing it, so it composes with the carve and
        /// ribbon gates.
        /// </summary>
        public InlandWaterFootprintReport ValidatePerimeterFreeboard(
            LandformField field,
            HydrologyProfile profile,
            InlandWaterFootprintOptions options,
            InlandWaterFootprintReport report = null)
        {
            Report = report ?? new InlandWaterFootprintReport();
            if (field == null || profile == null)
                return Report;

            var resolved = options.Normalized();
            for (var f = 0; f < _features.Count; f++)
                ValidateFeaturePerimeter(field, profile, resolved, _features[f]);

            return Report;
        }

        private void ValidateFeaturePerimeter(
            LandformField field,
            HydrologyProfile profile,
            in InlandWaterFootprintOptions options,
            Feature feature)
        {
            var points = feature?.Points;
            if (points == null || points.Count == 0)
                return;

            for (var p = 0; p < points.Count; p++)
            {
                var point = points[p];
                var freeboard = ResolveBankFreeboard(point, profile);
                if (freeboard <= 0f || IsConnection(point))
                    continue;
                if (point.CarveSkipped || IsAboveCarveCeiling(point.CenterXZ, field))
                    continue;

                var concealed = ResolveConcealedEdge(point, profile);
                if (concealed <= 0f)
                    continue;

                // Sample on BOTH sides of the spine, exactly at the rendered spline edge: that is the
                // exposed perimeter the ribbon ends on and the point the carver must bury. Sampling
                // inside the concealed band would demand freeboard where the cross-section is
                // deliberately still ramping up, and the old single-sided sample missed half of every
                // closed feature.
                var normal = ResolveBankDirection(points, p);
                var edge = ResolveShorelineHalfWidth(point, profile) + concealed;
                ValidatePerimeterSample(field, feature, p, point, normal * edge, freeboard, options, profile);
                ValidatePerimeterSample(field, feature, p, point, -normal * edge, freeboard, options, profile);
            }
        }

        /// <summary>
        /// Checks one concealed-band sample. Terrain is sampled bilinearly so a sample that lands
        /// between cells still reflects the carved bank rather than a single cell's edge.
        /// </summary>
        private void ValidatePerimeterSample(
            LandformField field,
            Feature feature,
            int pointIndex,
            Point point,
            Vector2 offset,
            float freeboard,
            in InlandWaterFootprintOptions options,
            HydrologyProfile profile)
        {
            var position = point.CenterXZ + offset;
            var terrain = LandformFieldSampling.SampleBilinear(field, position.x, position.y);
            var required = point.SurfaceWorldY + freeboard;
            var shortfall = required - terrain;
            if (shortfall <= options.BankHeightToleranceMeters)
                return;

            Report.Add(
                feature.StableId,
                feature.Kind,
                pointIndex,
                position,
                InlandWaterFootprintFailure.BankFreeboard,
                shortfall,
                freeboard,
                note: DescribeRim(point, profile, offset.magnitude, terrain, required));
        }

        /// <summary>
        ///     Says WHY the rim is missing at one failing sample, because the two causes need opposite fixes:
        ///     the carver's raise was SUPPRESSED there, or the raise should have covered the sample and did not
        ///     (which points at the post-carve width adoption moving the sample off the raised rim).
        ///     <para>
        ///     Mirrors <c>HydrologyInlandCarver.ResolveRaiseTarget</c>, whose ramp is zero for
        ///     <c>distance &lt;= raiseStart</c> and zero beyond <c>TargetWetHalfWidth + shoulder</c>, peaking at the
        ///     rendered edge. Keep the two in step: this is a reconstruction of that guard, not a shared path.
        ///     </para>
        /// </summary>
        private static string DescribeRim(
            Point point, HydrologyProfile profile, float sampleRadius, float terrain, float required)
        {
            var concealed = ResolveConcealedEdge(point, profile);
            var shoreline = ResolveShorelineHalfWidth(point, profile);
            var bed = Mathf.Max(0f, point.BedHalfWidthMeters);
            var raiseStart = Mathf.Max(bed, shoreline);
            var shoulder = point.BankShoulderMeters > 0f
                ? point.BankShoulderMeters
                : profile != null ? profile.CarveShoulderWidthMeters : 0f;
            var bank = Mathf.Max(0f, point.TargetWetHalfWidthMeters) + Mathf.Max(0f, shoulder);

            string verdict;
            if (raiseStart >= sampleRadius)
            {
                verdict = "RAISE SUPPRESSED (raiseStart>=sampleR): ResolveRaiseTarget returns 0 here, so this " +
                          "control gets a dug bed and NO rim at all";
            }
            else if (sampleRadius > bank)
            {
                verdict = "BEYOND BANK: sample sits outside TargetWetHalfWidth+shoulder, where the ramp is 0";
            }
            else
            {
                verdict = "ON RAMP: the ramp peaks at the rendered edge, so the raise SHOULD cover this sample - " +
                          "suspect the post-carve width adoption moving the sample off the raised rim";
            }

            return $"rim sampleR={sampleRadius:F2} shoreline={shoreline:F2} concealed={concealed:F2} " +
                   $"bedR={bed:F2} raiseStart={raiseStart:F2} bankR={bank:F2} " +
                   $"terrain={terrain:F2} required={required:F2} | {verdict}";
        }

        private static bool IsConnection(Point point) =>
            point.IsJunction ||
            (point.Role & (PointRole.Mouth | PointRole.LakeConnection | PointRole.Junction)) != 0;
    }
}
