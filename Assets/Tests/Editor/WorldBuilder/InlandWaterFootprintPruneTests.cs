#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Pre-carve omission of footprint features that cannot render a Crest ribbon (objective item 7).
    /// Deliberately plan-level: no LandformField is involved, because the decision is about the ribbon
    /// a feature can build, not about terrain. Item 7's counterpart - the freeboard gate - is advisory
    /// and covered by <see cref="PadAwareInlandWaterTests"/>.
    /// </summary>
    public sealed class InlandWaterFootprintPruneTests
    {
        private const float Cell = 16f;

        [Test]
        public void RemoveInvalidFeatures_KeepsAValidRiver()
        {
            var footprint = BuildFootprint(MakeRiver(5, Cell * 12f));
            var omitted = new List<string>();

            var removed = footprint.RemoveInvalidFeatures(WaterRibbonValidationSettings.Default, omitted);

            Assert.AreEqual(0, removed, "a renderable river must not be omitted");
            Assert.AreEqual(1, footprint.Features.Count);
            Assert.AreEqual(0, omitted.Count);
        }

        [Test]
        public void RemoveInvalidFeatures_OmitsFeatureWithFewerThanTwoControls()
        {
            var footprint = BuildFootprint(MakeRiver(5, Cell * 12f));
            var feature = footprint.Features[0];
            // Keep exactly one control: a lone control has no direction to offset a ribbon along.
            feature.Points.RemoveRange(1, feature.Points.Count - 1);

            var omitted = new List<string>();
            var removed = footprint.RemoveInvalidFeatures(WaterRibbonValidationSettings.Default, omitted);

            Assert.AreEqual(1, removed);
            Assert.AreEqual(0, footprint.Features.Count, "the feature must be gone, not just reported");
            StringAssert.Contains("fewer than two control points", omitted[0]);
        }

        [Test]
        public void RemoveInvalidFeatures_OmitsZeroLengthSpine()
        {
            var footprint = BuildFootprint(MakeRiver(5, Cell * 12f));
            var feature = footprint.Features[0];
            var collapsed = feature.Points[0].CenterXZ;
            for (var i = 1; i < feature.Points.Count; i++)
                feature.Points[i].CenterXZ = collapsed;

            var omitted = new List<string>();
            var removed = footprint.RemoveInvalidFeatures(WaterRibbonValidationSettings.Default, omitted);

            Assert.AreEqual(1, removed);
            StringAssert.Contains("zero-length spine", omitted[0]);
        }

        [Test]
        public void RemoveInvalidFeatures_OmitsFeatureWithNoRenderedWidth()
        {
            var footprint = BuildFootprint(MakeRiver(5, Cell * 12f));
            var feature = footprint.Features[0];
            for (var i = 0; i < feature.Points.Count; i++)
                feature.Points[i].TargetWetHalfWidthMeters = 0f;

            var omitted = new List<string>();
            var removed = footprint.RemoveInvalidFeatures(WaterRibbonValidationSettings.Default, omitted);

            Assert.AreEqual(1, removed);
            StringAssert.Contains("non-positive half-width", omitted[0]);
        }

        /// <summary>
        /// The narrowest branch: geometry that passes every explicit check but that the ribbon
        /// sampler still refuses. A closed feature needs three controls, which is the one shape the
        /// explicit checks above cannot see - and keeping the sampler in the predicate is what keeps
        /// this method in step with the <c>DegenerateGeometry</c> the ribbon validator raises.
        /// </summary>
        [Test]
        public void RemoveInvalidFeatures_OmitsPolylineTheRibbonSamplerRefuses()
        {
            var footprint = BuildFootprint(MakeRiver(5, Cell * 12f));
            var feature = footprint.Features[0];
            feature.Closed = true;
            feature.Points.RemoveRange(2, feature.Points.Count - 2);
            Assert.AreEqual(2, feature.Points.Count, "fixture must be a two-control closed loop");

            var omitted = new List<string>();
            var removed = footprint.RemoveInvalidFeatures(WaterRibbonValidationSettings.Default, omitted);

            Assert.AreEqual(1, removed);
            StringAssert.Contains("Crest cannot build a ribbon", omitted[0]);
        }

        /// <summary>
        /// Omission is selective. Dropping the whole set would be indistinguishable from a filter that
        /// rejects everything, which is the failure mode this whole plan exists to undo.
        /// </summary>
        [Test]
        public void RemoveInvalidFeatures_OmitsOnlyTheBrokenFeature()
        {
            var footprint = BuildFootprint(
                MakeRiver(11, Cell * 12f),
                MakeRiver(22, Cell * 18f));
            Assert.AreEqual(2, footprint.Features.Count);

            for (var f = 0; f < footprint.Features.Count; f++)
            {
                var feature = footprint.Features[f];
                if (feature.StableId != 22UL)
                    continue;
                for (var i = 0; i < feature.Points.Count; i++)
                    feature.Points[i].TargetWetHalfWidthMeters = 0f;
            }

            var omitted = new List<string>();
            var removed = footprint.RemoveInvalidFeatures(WaterRibbonValidationSettings.Default, omitted);

            Assert.AreEqual(1, removed);
            Assert.AreEqual(1, footprint.Features.Count);
            Assert.AreEqual(11UL, footprint.Features[0].StableId, "the healthy river must survive");
            StringAssert.Contains("22", omitted[0], "the diagnostic must name the omitted feature");
        }

        // ---- fixtures -------------------------------------------------------------------------

        private static InlandWaterFootprintPlan BuildFootprint(params RiverPolyline[] rivers)
        {
            var plan = new HydrologyPlan(24, 24, Cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);
            plan.ReplaceWaterFeatures(rivers, null);

            // The canonical profile from the shared fixture, then the one override this fixture needs: a straight spine,
            // so "zero-length spine" is the only geometry change under test.
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            var so = new SerializedObject(profile);
            var meander = so.FindProperty("meanderMaximumBankWidths");
            if (meander != null)
            {
                meander.floatValue = 0f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            var footprint = plan.EnsureFootprintPlan(profile);
            Object.DestroyImmediate(profile);
            return footprint;
        }

        private static RiverPolyline MakeRiver(
            ulong stableId,
            float rowZ,
            int pointCount = 3,
            float widthMeters = 64f)
        {
            var points = new Vector2[pointCount];
            var widths = new float[pointCount];
            var depths = new float[pointCount];
            for (var i = 0; i < pointCount; i++)
            {
                points[i] = new Vector2(Cell * (3f + i * 4f), rowZ);
                widths[i] = widthMeters;
                depths[i] = 4f;
            }

            return new RiverPolyline
            {
                StableId = stableId,
                RiverSystemStableId = stableId,
                PointsXZ = points,
                WidthMeters = widths,
                DepthMeters = depths,
                FlowAccumulation = 100f
            };
        }
    }
}
#endif
