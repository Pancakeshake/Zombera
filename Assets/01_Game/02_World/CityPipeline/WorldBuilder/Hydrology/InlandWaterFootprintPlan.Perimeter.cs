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
                ValidatePerimeterSample(field, feature, p, point, normal * edge, freeboard, options);
                ValidatePerimeterSample(field, feature, p, point, -normal * edge, freeboard, options);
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
            in InlandWaterFootprintOptions options)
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
                freeboard);
        }

        private static bool IsConnection(Point point) =>
            point.IsJunction ||
            (point.Role & (PointRole.Mouth | PointRole.LakeConnection | PointRole.Junction)) != 0;
    }
}
