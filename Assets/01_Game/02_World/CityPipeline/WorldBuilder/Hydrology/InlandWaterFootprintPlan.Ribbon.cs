using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Crest cubic-ribbon validation for <see cref="InlandWaterFootprintPlan"/>: samples the ribbon
    /// at Crest's own interval and reconciles its edges with the carved waterline. Ribbon repair
    /// lives in the companion <c>InlandWaterFootprintPlan.RibbonRepair.cs</c>.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        private const int EdgeValidationSamplesPerSide = 48;

        /// <summary>
        /// Largest lateral distance one fit pass may move a control. Recentring follows the measured
        /// bank midpoint, and on flat or open ground that midpoint sits at the measurement reach —
        /// tens of metres for a river plan — so an unbounded shift walks a control past its
        /// neighbours and folds the control polyline back on itself. Crest's cubic then climbs metres
        /// between neighbouring samples along the doubled-back leg, and no height-only repair can
        /// undo that because the control heights are already correct. A control may only be nudged,
        /// never reordered.
        /// </summary>
        private const float MaxControlRecentreMeters = 4f;

        /// <summary>
        /// How far <c>ApplyMeasuredSpan</c> may recentre a control: half the distance to its nearest
        /// neighbour, so a recentred control can never reach, let alone pass, the control it follows.
        /// </summary>
        private static float ResolveRecentreLimit(System.Collections.Generic.List<Point> points, int index)
        {
            var toPrevious = index > 0
                ? (points[index - 1].CenterXZ - points[index].CenterXZ).magnitude
                : float.PositiveInfinity;
            var toNext = index + 1 < points.Count
                ? (points[index + 1].CenterXZ - points[index].CenterXZ).magnitude
                : float.PositiveInfinity;
            var nearest = Mathf.Min(toPrevious, toNext);
            return float.IsPositiveInfinity(nearest)
                ? MaxControlRecentreMeters
                : Mathf.Min(MaxControlRecentreMeters, nearest * 0.5f);
        }

        /// <summary>
        ///     Samples the ribbon a feature is RENDERED as: the Catmull-Rom the mesh builder walks, not the straight line
        ///     between controls.
        /// </summary>
        /// <remarks>
        ///     THE INSTRUMENTS WERE MEASURING A DIFFERENT CURVE FROM THE ONE ON SCREEN, and that is what let the water hang
        ///     in the air through four rounds of tuning. <c>WaterRibbonSampler</c> is a Catmull-Rom hull with a tangent
        ///     scale of 0.39, so between two controls the drawn surface is a curve that can sit metres away from the chord
        ///     - while every probe measured the chord, and the carve's own per-cell evaluation interpolates the chord too.
        ///     Exposing the sampler here is what lets an instrument ask the question the owner actually asks: does the
        ///     water I can SEE sit in the ground?
        /// </remarks>
        public static bool TrySampleRenderedRibbon(
            Feature feature, WaterRibbonValidationSettings crest, WaterRibbonSampler sampler) =>
            TrySampleRenderedRibbon(feature, crest, sampler, buildEdges: true);

        /// <summary>Same sample; <paramref name="buildEdges"/> false when the caller reads only centres.</summary>
        public static bool TrySampleRenderedRibbon(
            Feature feature, WaterRibbonValidationSettings crest, WaterRibbonSampler sampler,
            bool buildEdges)
        {
            if (feature?.Points == null || feature.Points.Count < 2 || sampler == null)
                return false;

            var radius = crest.SplineRadiusFor(feature.Kind);
            return sampler.TrySample(
                BuildControlPositions(feature),
                BuildControlMultipliers(feature, radius),
                radius,
                crest.SubdivisionsFor(feature.Kind),
                feature.Closed, constrainVerticalTangents: feature.IsRiver, buildEdges: buildEdges);
        }

        public InlandWaterFootprintReport ValidateRenderedRibbon(
            LandformField field,
            InlandWaterFootprintOptions options,
            WaterRibbonValidationSettings crest,
            InlandWaterFootprintReport report = null) => ValidateRenderedRibbon(field, options, crest, report, null);

        internal InlandWaterFootprintReport ValidateRenderedRibbon(
            LandformField field,
            InlandWaterFootprintOptions options,
            WaterRibbonValidationSettings crest,
            InlandWaterFootprintReport report,
            InlandWaterHeightmapOverlay overlay)
        {
            report ??= new InlandWaterFootprintReport();
            report.Clear();
            Report = report;
            if (field == null)
                return report;

            var resolved = options.Normalized();
            var sampler = new WaterRibbonSampler();
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature?.Points == null || feature.Points.Count < 2)
                    continue;

                if (!TrySampleRenderedRibbon(feature, crest, sampler))
                {
                    Report.Add(
                        feature.StableId, feature.Kind, 0,
                        feature.Points[0].CenterXZ,
                        InlandWaterFootprintFailure.DegenerateGeometry, 0f, 2f);
                    continue;
                }

                ValidateRibbonSamples(field, feature, sampler, resolved, overlay);
            }

            return report;
        }

        private void ValidateRibbonSamples(
            LandformField field,
            Feature feature,
            WaterRibbonSampler sampler,
            in InlandWaterFootprintOptions options,
            InlandWaterHeightmapOverlay overlay)
        {
            for (var i = 0; i < sampler.Count; i++)
            {
                var center = sampler.Center(i);
                var originXZ = new Vector2(center.x, center.z);
                if (IsRibbonSampleSkipped(feature, sampler, i, originXZ, field))
                    continue;

                // RIVERS ONLY. A lake's surface is deliberately curved DOWN at the ends - the end controls sink
                // under the ground that hides the ribbon's end caps while the middle controls hold the spill
                // level - so the rise from an end back up to the middle is the intended shape, not a defect.
                // Left on for lakes, this gate flagged that curve as an uphill run and repair then "fixed" it
                // by dragging the middle controls down into the dipped ends, sweep after sweep, until the whole
                // lake sat far below its own spill level (measured: 88.95 m walked down to -73.60 m).
                if (feature.IsRiver && i > 0 &&
                    center.y > sampler.Center(i - 1).y + RibbonUphillToleranceMeters)
                {
                    Report.Add(
                        feature.StableId, feature.Kind, i, originXZ,
                        InlandWaterFootprintFailure.UphillOvershoot,
                        center.y - sampler.Center(i - 1).y,
                        RibbonUphillToleranceMeters);
                    continue;
                }

                ValidateRibbonSampleEdges(field, feature, sampler, i, options, overlay);
            }
        }

        private void ValidateRibbonSampleEdges(
            LandformField field,
            Feature feature,
            WaterRibbonSampler sampler,
            int index,
            in InlandWaterFootprintOptions options,
            InlandWaterHeightmapOverlay overlay)
        {
            // LAKES ARE NOT FITTED TO A MEASURED CHANNEL, so this gate does not apply to them. A lake's width is
            // the profile's ideal carve radius and its shore is shaped to meet a LEVEL surface (the raise
            // closure), which means the water sits at or below the ground right at the ribbon's edge BY DESIGN.
            // Every measurement below therefore reads a "channel" narrower than the ribbon, and the repair it
            // drives - CapFeatureHalfWidth, which is shrink-only - collapses the whole lake. Measured on seed 1
            // with a pinned 246 m radius: the gate shrank one lake to 2.6 m and another to 11.2 m.
            //
            // Rivers keep it: a river's course and width genuinely ARE fitted to its measured banks.
            if (!feature.IsRiver)
                return;

            var center = sampler.Center(index);
            var originXZ = new Vector2(center.x, center.z);
            if (IsRibbonSampleSkipped(feature, sampler, index, originXZ, field))
                return;

            var normal = ResolveRibbonNormal(sampler, index);
            var surfaceY = center.y;
            var centerHeight = LandformFieldSampling.SampleBilinear(field, originXZ.x, originXZ.y);

            // CONCEALED WATER HAS NO WATERLINE, and a lake sample can be concealed in two ways:
            //
            //   * the ribbon's own centre sits UNDER the terrain, so it is not water at all; or
            //   * the SPLINE itself is below the lake's spill level, i.e. the sample lies on a span running
            //     down into a dipped end (DipLakesUnderHighGround sinks the ends under the ground that hides
            //     the ribbon's end caps). This test deliberately uses the sampled spline height (center.y)
            //     and NOT the control's surface: ResolveControlSurfaceY snaps a sample to its nearest control,
            //     so samples on the dipped SLOPE still report the middle control's spill level while the water
            //     there is tens of metres lower. Testing the control surface missed them, and one such sample
            //     reported a 3.3 m channel which THIS method then applied to the whole lake via
            //     CapFeatureHalfWidth(feature, measuredHalf) below - taking lake 13308609463662049896 from a
            //     361 m half-width down to 3.3 m, the thin straight sliver that ruined it.
            //
            // Skipping is correct rather than a loophole: a concealed sample has no edge to validate in
            // either direction, and its width was never fitted to a waterline in the first place.
            if (centerHeight > surfaceY)
                return;
            if (!feature.IsRiver && center.y < feature.SurfaceWorldY - 0.01f)
                return;

            var crossingTarget = surfaceY;
            var halfWidth = sampler.HalfWidthMeters(index);
            var reach = Mathf.Max(halfWidth * 2f, halfWidth + options.MaximumBankExtensionMeters);
            var step = Mathf.Max(0.25f, reach / EdgeValidationSamplesPerSide);

            var left = FindBankCrossing(field, originXZ, normal, 1f, reach, step, crossingTarget);
            var right = FindBankCrossing(field, originXZ, normal, -1f, reach, step, crossingTarget);
            if (!IsOwnedRibbonCrossing(originXZ, normal, 1f, left))
                left = (false, 0f);
            if (!IsOwnedRibbonCrossing(originXZ, normal, -1f, right))
                right = (false, 0f);

            var softLeft = (found: false, distance: 0f);
            var softRight = (found: false, distance: 0f);
            TryResolveSoftBanks(
                field, originXZ, normal, centerHeight, surfaceY, reach, step, options,
                ref softLeft, ref softRight);
            DiscardIncredibleBanks(ref softLeft, ref softRight);
            if (softLeft.found && !IsOwnedRibbonCrossing(originXZ, normal, 1f, softLeft))
                softLeft = (false, 0f);
            if (softRight.found && !IsOwnedRibbonCrossing(originXZ, normal, -1f, softRight))
                softRight = (false, 0f);
            if (InteriorBedMask == null)
                PreferNearerSoftBanks(softLeft, softRight, ref left, ref right, options.LateralToleranceMeters);
            if (!left.found)
                left = softLeft;
            if (!right.found)
                right = softRight;

            var leftOpen = !left.found;
            var rightOpen = !right.found;
            if (leftOpen && rightOpen)
                return;
            if (leftOpen)
                left = (true, right.distance);
            if (rightOpen)
                right = (true, left.distance);

            var measuredHalf = (left.distance + right.distance) * 0.5f;
            if (measuredHalf < MinCredibleBankMeters)
                return;

            // Only a channel NARROWER than the rendered ribbon is a failure. Every repair path in
            // this loop is shrink-only (CapFeatureHalfWidth / AdoptControlHalfWidth /
            // InsertDriftedControls) and the carve only ever digs deeper, so terrain that is wider
            // than the waterline — a graded bank shoulder, an open floodplain, or a leftover of an
            // earlier wider pass — cannot be refilled by any bounded pass. Raising EdgeMismatch for
            // it fails the stage on a condition the loop can never change, while the ribbon still
            // spans carved bed, not dry land. The narrow direction is both the real defect and the
            // repairable one.
            //
            var opening = ResolveRibbonOpening(feature, sampler, index);
            if (measuredHalf + options.LateralToleranceMeters >= opening)
                return;
            var wetRadius = Mathf.Max(0f, opening - options.LateralToleranceMeters);
            if (overlay != null && RibbonOpeningIsWet(field, overlay, originXZ, normal * wetRadius,
                    surfaceY + options.BankHeightToleranceMeters))
                return;

            // Apply measured changes in RepairRenderedRibbon, after all samples have seen the same geometry.

            Report.Add(
                feature.StableId, feature.Kind, index, originXZ,
                InlandWaterFootprintFailure.EdgeMismatch, measuredHalf, opening);
        }

        private static bool RibbonOpeningIsWet(LandformField field, InlandWaterHeightmapOverlay overlay,
            Vector2 center, Vector2 offset, float limit)
        {
            for (var step = -2; step <= 2; step++)
            {
                var sample = center + offset * (step * 0.5f);
                var coarseY = LandformFieldSampling.SampleBilinear(field, sample.x, sample.y);
                if (overlay.Resolve(sample.x, sample.y, coarseY, out var inChannel) > limit || !inChannel)
                    return false;
            }

            return true;
        }

        private static float ResolveRibbonOpening(Feature feature, WaterRibbonSampler sampler, int sampleIndex)
        {
            var width = sampler.HalfWidthMeters(sampleIndex);
            var control = ResolveControlIndex(sampleIndex, sampler);
            if (control < 0 || control >= feature.Points.Count)
                return width;

            // The rendered edge is intentionally concealed in the bank beyond the visible waterline.
            return Mathf.Min(width, ResolveShorelineHalfWidth(feature.Points[control], null));
        }

        private static float ResolveControlSurfaceY(
            Feature feature,
            WaterRibbonSampler sampler,
            int sampleIndex,
            float fallbackY)
        {
            var control = ResolveControlIndex(sampleIndex, sampler);
            if (control < 0 || control >= feature.Points.Count)
                return fallbackY;
            return feature.Points[control].SurfaceWorldY;
        }

        private float ResolveRibbonWaterlineOffset(
            LandformField field,
            Feature feature,
            WaterRibbonSampler sampler,
            int sampleIndex,
            Vector2 originXZ,
            Vector2 normal,
            float bedLevel,
            in InlandWaterFootprintOptions options)
        {
            var control = ResolveControlIndex(sampleIndex, sampler);
            if (control < 0 || control >= feature.Points.Count)
                return 0f;

            var shoulder = Mathf.Max(0f, feature.Points[control].BankShoulderMeters);
            if (shoulder <= 0f)
                return 0f;

            var halfWidth = sampler.HalfWidthMeters(sampleIndex);
            var left = EstimateShoulderOffset(
                field, originXZ, normal, 1f, halfWidth, bedLevel, shoulder, options);
            var right = EstimateShoulderOffset(
                field, originXZ, normal, -1f, halfWidth, bedLevel, shoulder, options);
            return (left + right) * 0.5f;
        }

        private bool ShouldJudgeClearanceAt(Feature feature, Vector2 position) =>
            feature.Kind == FeatureKind.Lake ? IsLakeBedOwned(position) : IsCarveOwned(position);

        private bool IsOwnedRibbonCrossing(
            Vector2 originXZ,
            Vector2 normal,
            float direction,
            (bool found, float distance) crossing)
        {
            if (!crossing.found)
                return true;
            return IsCarveOwned(originXZ + normal * (direction * crossing.distance));
        }

        /// <summary>
        ///     Whether the ribbon is suppressed at a sample. Two of these three tests are about CARVING, and only the
        ///     third is about the ribbon - which is why a river could not be drawn into its own lake.
        /// </summary>
        /// <remarks>
        ///     THE SPLIT IS THE WHOLE FIX, and §7.75 is the measurement that demanded it. `CarveSkipped` means "the
        ///     lake or ocean owns this ground, do not dig it", and `IsCarveOwned` means the same thing about a
        ///     position. Neither says anything about whether WATER should be drawn, and both were being used as
        ///     though they did - so extending a course into its lake added controls that were immediately refused,
        ///     and the extension produced no merge at all despite being geometrically correct.
        ///     <para>
        ///     <see cref="Point.InLakeOverlap" /> is the ribbon's own answer for those controls, and it is checked
        ///     FIRST. `InOceanOverlap` is deliberately NOT given the same treatment here: the ocean join already
        ///     works, whatever keeps it working is not this test, and changing two things at once on the strength of
        ///     one measurement is how §7.76 happened.
        ///     </para>
        /// </remarks>
        private bool IsRibbonSampleSkipped(
            Feature feature,
            WaterRibbonSampler sampler,
            int sampleIndex,
            Vector2 originXZ,
            LandformField field)
        {
            var control = ResolveControlIndex(sampleIndex, sampler);
            if (control >= 0 && control < feature.Points.Count)
            {
                if (feature.Points[control].InLakeOverlap)
                    return false;
                if (feature.Points[control].CarveSkipped)
                    return true;
            }

            if (!IsCarveOwned(originXZ))
                return true;
            return IsAboveCarveCeiling(originXZ, field);
        }

        private static float ResolveRibbonClearance(
            Feature feature,
            WaterRibbonSampler sampler,
            int sampleIndex,
            in InlandWaterFootprintOptions options)
        {
            var control = ResolveControlIndex(sampleIndex, sampler);
            var requested = control >= 0 && control < feature.Points.Count
                ? feature.Points[control].RequestedBedClearanceMeters
                : 0f;
            return Mathf.Max(Mathf.Max(options.MinimumBedClearanceMeters, requested), 0.05f);
        }

        private static Vector2 ResolveRibbonNormal(WaterRibbonSampler sampler, int index)
        {
            var before = sampler.Center(Mathf.Max(0, index - 1));
            var after = sampler.Center(Mathf.Min(sampler.Count - 1, index + 1));
            var tangent = new Vector2(after.x - before.x, after.z - before.z);
            if (tangent.sqrMagnitude < 1e-6f)
                return Vector2.up;
            tangent = tangent.normalized;
            return new Vector2(-tangent.y, tangent.x);
        }

        private static Vector3[] BuildControlPositions(Feature feature)
        {
            var positions = new Vector3[feature.Points.Count];
            for (var i = 0; i < positions.Length; i++)
            {
                var point = feature.Points[i];
                positions[i] = new Vector3(point.CenterXZ.x, point.SurfaceWorldY, point.CenterXZ.y);
            }

            return positions;
        }

        private static float[] BuildControlMultipliers(Feature feature, float splineRadius)
        {
            var multipliers = new float[feature.Points.Count];
            for (var i = 0; i < multipliers.Length; i++)
                multipliers[i] = ResolveRadiusMultiplier(feature.Points[i].TargetWetWidthMeters, splineRadius);
            return multipliers;
        }
    }
}
