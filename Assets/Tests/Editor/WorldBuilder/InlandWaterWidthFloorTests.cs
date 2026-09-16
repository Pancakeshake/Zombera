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

                for (var i = 0; i < feature.Points.Count; i++)
                {
                    Assert.GreaterOrEqual(
                        feature.Points[i].TargetWetHalfWidthMeters, ProfileHalfWidth - 0.001f,
                        $"point {i} collapsed below the profile floor. " + footprint.Report.Describe());
                }
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        ///     The control case, as a direct A/B rather than an absolute threshold: the same geometry fitted
        ///     with and without the floor must differ, with the floored fit strictly wider. This does not
        ///     depend on guessing how narrow the trench measurement lands.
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

                var flooredTotal = SumWidths(flooredFeature);
                var rawTotal = SumWidths(rawFeature);

                Assert.Greater(
                    flooredTotal, rawTotal,
                    "The profile floor must hold the width up relative to an unfloored fit. " +
                    $"floored={flooredTotal} raw={rawTotal}");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        private static float SumWidths(InlandWaterFootprintPlan.Feature feature)
        {
            var total = 0f;
            for (var i = 0; i < feature.Points.Count; i++)
                total += feature.Points[i].TargetWetHalfWidthMeters;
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
                new[] { new Vector2(48f, 128f), new Vector2(200f, 128f) },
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
