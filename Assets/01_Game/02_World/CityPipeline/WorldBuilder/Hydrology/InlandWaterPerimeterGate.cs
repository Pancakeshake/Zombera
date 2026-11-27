using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Bank-freeboard gate for inland water, measured at the exposed rendered edge on the terrain the bake
    ///     actually writes: the distance-heightmap overlay, not the 15 m planning raster.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The planning raster cannot answer this question. A 39 m opening on 15 m cells puts one cell centre
    ///     inside the bed and another outside the bank, so a bilinear sample at the edge blends the excavated bed
    ///     into the reading and reports a shortfall no bank can fix - every exposed edge of an ordinary river read
    ///     short, which is how 244 issues came to be reported and then dropped from the gate. The baked heightmap
    ///     has ~2 m samples and carries the real rim, so it is the only honest place to measure.
    ///     </para>
    ///     <para>
    ///     Complements <c>InlandWaterFootprintPlan.ValidatePerimeterFreeboard</c>, which measures the same edge on
    ///     the coarse field and is kept for the in-Editor diagnostic. These issues are appended to the stage's own
    ///     report, so BankFreeboard now counts toward the water verdict instead of being reported and ignored.
    ///     </para>
    /// </remarks>
    public static class InlandWaterPerimeterGate
    {
        /// <summary>
        ///     Appends one BankFreeboard issue per exposed rendered edge whose baked ground is below the control's
        ///     surface plus its freeboard. Returns how many were appended.
        /// </summary>
        public static int Validate(
            LandformField field,
            HydrologyProfile profile,
            InlandWaterFootprintOptions options,
            InlandWaterFootprintPlan footprint,
            InlandWaterHeightmapOverlay overlay,
            InlandWaterFootprintReport report)
        {
            if (field == null || profile == null || footprint == null || report == null)
                return 0;

            var tolerance = options.Normalized().BankHeightToleranceMeters;
            var added = 0;
            var features = footprint.Features;
            for (var f = 0; features != null && f < features.Count; f++)
            {
                var points = features[f]?.Points;
                if (points == null)
                    continue;

                for (var p = 0; p < points.Count; p++)
                {
                    var point = points[p];
                    var freeboard = InlandWaterFootprintPlan.ResolveBankFreeboard(point, profile);
                    if (freeboard <= 0f || IsConnection(point) || point.CarveSkipped ||
                        point.InOceanOverlap || point.SurfaceWorldY <= profile.SeaLevelWorldY)
                        continue;
                    if (AboveCarveCeiling(field, footprint, point.CenterXZ))
                        continue;

                    var concealed = InlandWaterFootprintPlan.ResolveConcealedEdge(point, profile);
                    if (concealed <= 0f)
                        continue;

                    var normal = ResolveBankDirection(points, p) *
                                 (InlandWaterFootprintPlan.ResolveShorelineHalfWidth(point, profile) + concealed);
                    if (ValidateSide(field, overlay, features[f], p, point.CenterXZ + normal,
                            point.SurfaceWorldY, freeboard, tolerance, report))
                        added++;
                    if (ValidateSide(field, overlay, features[f], p, point.CenterXZ - normal,
                            point.SurfaceWorldY, freeboard, tolerance, report))
                        added++;
                }
            }

            return added;
        }

        private static bool ValidateSide(
            LandformField field,
            InlandWaterHeightmapOverlay overlay,
            InlandWaterFootprintPlan.Feature feature,
            int pointIndex,
            Vector2 position,
            float surfaceY,
            float freeboard,
            float tolerance,
            InlandWaterFootprintReport report)
        {
            var coarse = LandformFieldSampling.SampleBilinear(field, position.x, position.y);
            var baked = coarse;
            var inEnvelope = false;
            if (overlay != null)
                baked = overlay.Resolve(position.x, position.y, coarse, out inEnvelope);

            // A ONE-METRE RIM IS SUB-CELL ON THE 15 m RASTER. The bank seal raises every cell at and outside the
            // waterline to the freeboard, but a bilinear reading AT the edge averages one of those cells with the
            // excavated bed, so it reports a shortfall the bank does not have. The finer overlay is preferred; the
            // best cell of the same kernel is the raster's own answer for "is there a raised bank just outside the
            // edge", and it is used only when it is higher than the baked reading.
            var kernel = KernelMax(field, position);
            if (kernel > baked)
                baked = kernel;

            var shortfall = surfaceY + freeboard - baked;
            if (shortfall <= tolerance)
                return false;

            report.Add(
                feature.StableId, feature.Kind, pointIndex, position,
                InlandWaterFootprintFailure.BankFreeboard, shortfall, freeboard,
                note: $"{(inEnvelope ? "inEnvelope" : "coarse")} baked={baked:F2} surface={surfaceY:F2}");
            return true;
        }

        /// <summary>Highest of the four planning cells the bilinear sampler reads at a position.</summary>
        private static float KernelMax(LandformField field, Vector2 position)
        {
            if (field?.WorldHeights == null)
                return float.NegativeInfinity;

            InlandWaterFootprintPlan.ResolveKernelOrigin(field, position, out var x0, out var z0);
            var best = float.NegativeInfinity;
            for (var k = 0; k < 4; k++)
            {
                var x = Mathf.Clamp(x0 + (k & 1), 0, field.Width - 1);
                var z = Mathf.Clamp(z0 + (k >> 1), 0, field.Height - 1);
                var height = field.WorldHeights[field.Index(x, z)];
                if (height > best)
                    best = height;
            }

            return best;
        }

        private static bool AboveCarveCeiling(
            LandformField field, InlandWaterFootprintPlan footprint, Vector2 centerXZ) =>
            !float.IsPositiveInfinity(footprint.CarveCeilingWorldY) &&
            LandformFieldSampling.SampleBilinear(field, centerXZ.x, centerXZ.y) > footprint.CarveCeilingWorldY;

        private static bool IsConnection(InlandWaterFootprintPlan.Point point) =>
            point.IsJunction ||
            (point.Role & (InlandWaterFootprintPlan.PointRole.Mouth |
                           InlandWaterFootprintPlan.PointRole.LakeConnection |
                           InlandWaterFootprintPlan.PointRole.Junction)) != 0;

        private static Vector2 ResolveBankDirection(
            System.Collections.Generic.IReadOnlyList<InlandWaterFootprintPlan.Point> points, int index)
        {
            var before = Mathf.Max(0, index - 1);
            var after = Mathf.Min(points.Count - 1, index + 1);
            var tangent = points[after].CenterXZ - points[before].CenterXZ;
            if (tangent.sqrMagnitude < 1e-4f)
                tangent = points[points.Count - 1].CenterXZ - points[0].CenterXZ;
            if (tangent.sqrMagnitude < 1e-4f)
                return Vector2.up;

            tangent = tangent.normalized;
            return new Vector2(-tangent.y, tangent.x);
        }
    }
}
