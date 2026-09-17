#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Phase 1 of <c>Assets/Plans/branching-river-lake-topology-plan.md</c>: the waterline fit must not
    /// silently collapse an ordinary river control below the resolved profile minimum.
    ///
    /// WHY IT EXISTS. <c>ApplyMeasuredSpan</c> adopted whatever waterline it measured, floored only at
    /// <c>MinCredibleBankMeters</c> (2 m). On the production seed that took a 40 m river down to 4-20 m
    /// while the carver's raster bed floor still dug an 8 m radius bed, so the rendered water's edge sat
    /// on the excavated slope with no bank rim over it and the freeboard gate failed. The two tests below
    /// are a deliberate A/B: the same geometry with and without the profile floor, so the floor is proven
    /// to be what holds the width up rather than some unrelated change.
    /// </summary>
    public sealed class InlandWaterWidthFloorTests
    {
        /// <summary>Half-width carried by an option set when a profile floor is wanted, i.e. a 40 m river.</summary>
        private const float ProfileHalfWidth = 20f;

        [Test]
        public void FitToCarvedField_OrdinaryControl_DoesNotCollapseBelowProfileFloor()
        {
            InlandWaterFootprintPlan footprint = null;
            InlandWaterFootprintPlan.Feature feature = null;
            LandformField field = null;
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                BuildNarrowTrenchScenario(75UL, profile, out field, out footprint, out feature);
                var options = InlandWaterFootprintOptions.Default
                    .WithMinimumWetHalfWidth(ProfileHalfWidth);

                footprint.FitToCarvedField(field, options);

                var interior = 0;
                for (var i = 0; i < feature.Points.Count; i++)
                {
                    // Endpoints are deliberate exceptions: InlandWaterFootprintPlan marks every river's first
                    // control Source and its last Mouth (Core.cs:448-449), and a headwater or a mouth is
                    // allowed to be narrower than the profile minimum. Only an ordinary interior control is
                    // required to hold the configured width.
                    if (IsConstrainedEndpoint(feature.Points[i]))
                        continue;

                    interior++;
                    Assert.GreaterOrEqual(
                        feature.Points[i].TargetWetHalfWidthMeters, ProfileHalfWidth - 0.001f,
                        $"interior control {i} collapsed below the profile floor. " +
                        footprint.Report.Describe());
                }

                Assert.Greater(
                    interior, 0, "Fixture must produce at least one interior control for this test to mean anything.");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        ///     The control case, as a direct A/B rather than an absolute threshold: the same geometry fitted
        ///     with and without the floor must differ, with the floored fit strictly wider. Compared over
        ///     interior controls only, because the endpoints are exempt by design.
        /// </summary>
        [Test]
        public void FitToCarvedField_WithFloor_IsStrictlyWiderThanWithout()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                BuildNarrowTrenchScenario(73UL, profile, out var fieldA, out var floored, out var flooredFeature);
                BuildNarrowTrenchScenario(74UL, profile, out var fieldB, out var unfloored, out var rawFeature);

                floored.FitToCarvedField(
                    fieldA, InlandWaterFootprintOptions.Default.WithMinimumWetHalfWidth(ProfileHalfWidth));
                unfloored.FitToCarvedField(fieldB, InlandWaterFootprintOptions.Default);

                var flooredTotal = SumInteriorWidths(flooredFeature);
                var rawTotal = SumInteriorWidths(rawFeature);

                Assert.Greater(
                    flooredTotal, rawTotal,
                    "The profile floor must hold an interior control up relative to an unfloored fit. " +
                    $"floored={flooredTotal} raw={rawTotal}");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        ///     The exemption, restated independently rather than borrowed from production: a control at a
        ///     source, mouth, junction or lake boundary may be narrower than the profile minimum, and every
        ///     other control may not. Deliberately duplicated so that widening production's exemption fails
        ///     this test instead of silently following it.
        /// </summary>
        private static bool IsConstrainedEndpoint(InlandWaterFootprintPlan.Point point) =>
            (point.Role & (InlandWaterFootprintPlan.PointRole.Source |
                           InlandWaterFootprintPlan.PointRole.Mouth |
                           InlandWaterFootprintPlan.PointRole.Junction |
                           InlandWaterFootprintPlan.PointRole.LakeConnection)) != 0;

        /// <summary>Width held over ordinary controls only; endpoints are exempt from the floor.</summary>
        private static float SumInteriorWidths(InlandWaterFootprintPlan.Feature feature)
        {
            var total = 0f;
            for (var i = 0; i < feature.Points.Count; i++)
            {
                if (IsConstrainedEndpoint(feature.Points[i]))
                    continue;
                total += feature.Points[i].TargetWetHalfWidthMeters;
            }

            return total;
        }

        [Test]
        public void FitToCarvedField_ConstrainedEndpoint_MayStillNarrowBelowFloor()
        {
            InlandWaterFootprintPlan footprint = null;
            InlandWaterFootprintPlan.Feature feature = null;
            LandformField field = null;
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                BuildNarrowTrenchScenario(75UL, profile, out field, out footprint, out feature);
                var options = InlandWaterFootprintOptions.Default
                    .WithMinimumWetHalfWidth(ProfileHalfWidth);

                // A mouth is allowed to be narrow: the exemption is what keeps a real river mouth and a
                // confluence from being forced wide by the same guard that protects an ordinary control.
                for (var i = 0; i < feature.Points.Count; i++)
                    feature.Points[i].Role = InlandWaterFootprintPlan.PointRole.Mouth;

                footprint.FitToCarvedField(field, options);

                var narrowed = 0;
                for (var i = 0; i < feature.Points.Count; i++)
                {
                    if (feature.Points[i].TargetWetHalfWidthMeters < ProfileHalfWidth - 0.001f)
                        narrowed++;
                }

                Assert.Greater(
                    narrowed, 0,
                    "A constrained endpoint must remain able to adopt a narrow measurement. " +
                    footprint.Report.Describe());
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void FitToCarvedField_BindingFloor_IsReportedRatherThanSilent()
        {
            InlandWaterFootprintPlan footprint = null;
            InlandWaterFootprintPlan.Feature feature = null;
            LandformField field = null;
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                BuildNarrowTrenchScenario(75UL, profile, out field, out footprint, out feature);
                var options = InlandWaterFootprintOptions.Default
                    .WithMinimumWetHalfWidth(ProfileHalfWidth);

                footprint.FitToCarvedField(field, options);

                Assert.Greater(
                    footprint.Report.CountOf(InlandWaterFootprintFailure.WidthBelowMinimum), 0,
                    "A refused shrink must be reported, not silent. " + footprint.Report.Describe());
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void FromWater_WithHydrology_ResolvesHalfOfMinimumRiverWidth()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                var water = ScriptableObject.CreateInstance<WorldWaterProfile>();
                try
                {
                    var resolved = InlandWaterFootprintOptions.FromWater(water, profile);

                    Assert.AreEqual(
                        profile.MinRiverWidthMeters * 0.5f,
                        resolved.MinimumWetHalfWidthMeters,
                        0.001f,
                        "The production option set must carry the profile's resolved minimum wet half-width.");
                }
                finally
                {
                    Object.DestroyImmediate(water);
                }
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }

            // No hydrology profile means no floor, which is what keeps every pre-existing test valid.
            var withoutProfile = InlandWaterFootprintOptions.FromWater(null, null);
            Assert.AreEqual(0f, withoutProfile.MinimumWetHalfWidthMeters, 0.001f);
        }

        /// <summary>
        /// A narrow dug trench inside a much wider plan, which is the shape that makes the fit want to
        /// shrink. Mirrors the geometry the soft-bank narrowing case already uses.
        /// </summary>
        private static void BuildNarrowTrenchScenario(
            ulong riverId,
            HydrologyProfile profile,
            out LandformField field,
            out InlandWaterFootprintPlan footprint,
            out InlandWaterFootprintPlan.Feature feature)
        {
            const float landY = 20f;
            const float bedY = -2f;
            const float trenchHalf = 12f;

            field = WorldBuilderTestFixtures.CreateFlatLandforms(32, 32, 16f, landY);
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var c = field.CellCenterXZ(x, z);
                    if (Mathf.Abs(c.y - 128f) <= trenchHalf)
                        field.WorldHeights[field.Index(x, z)] = bedY;
                }
            }

            var river = WorldBuilderTestFixtures.CreateRiver(
                riverId,
                // Collinear intermediate points so interior controls exist. InlandWaterFootprintPlan marks the
                // first control Source and the last Mouth and both are exempt from the floor, so a two-point
                // river cannot exercise it at all.
                new[]
                {
                    new Vector2(48f, 128f),
                    new Vector2(152f, 128f),
                    new Vector2(256f, 128f),
                    new Vector2(360f, 128f),
                    new Vector2(464f, 128f)
                },
                180f);
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(32, 32, 16f, new[] { river });
            footprint = plan.EnsureFootprintPlan(profile, InlandWaterFootprintOptions.Default);
            Assert.IsTrue(footprint.TryGetFeature(river.StableId, out feature));

            for (var i = 0; i < feature.Points.Count; i++)
            {
                feature.Points[i].SurfaceWorldY = landY;
                feature.Points[i].TargetWetHalfWidthMeters = 90f;
                feature.Points[i].RequestedBedClearanceMeters = 0.5f;
            }
        }
    }
}
#endif
