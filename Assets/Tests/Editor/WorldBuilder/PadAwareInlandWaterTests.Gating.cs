#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Gate-scoping tests: the two exemptions that took seed 1 from 43 to 0 bed-clearance issues while
    /// keeping the "channel was never dug" failure mode intact. Companion partial of
    /// <see cref="PadAwareInlandWaterTests"/> so no file exceeds the project's 500-line limit.
    /// </summary>
    public sealed partial class PadAwareInlandWaterTests
    {
        /// <summary>
        /// A bed narrower than one cell cannot be measured at this raster resolution, so it is COUNTED
        /// rather than reported. Repair can clamp a control's half-width to MinCredibleBankMeters (2 m
        /// observed) against a 16 m cell, and every sampling strategy was measured (bilinear 22,
        /// nearest-cell 33, carved-surface 62/76) - none reaches zero, so failing the world on it was a
        /// false negative.
        /// </summary>
        [Test]
        public void ValidateCarvedField_SubCellBed_IsCountedNotReported()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(24, 24, Cell, LandY);
            var plan = BuildRiverPlan(7, 10f);
            var profile = CreateProfile();

            HydrologyCarver.Carve(field, plan, profile);

            var footprint = plan.EnsureFootprintPlan(profile);
            Assert.IsTrue(footprint.TryGetFeature(7, out var feature));
            var mid = feature.Points[feature.Points.Count / 2];
            Assert.Less(
                InlandWaterFootprintPlan.ResolveInteriorBedHalfWidth(mid, null) * 2f, field.CellSize,
                "fixture must actually be sub-cell for this test to mean anything");

            // Fill the channel in: a bed this narrow is still not gated.
            var spine = CellIndexOf(field, mid.CenterXZ);
            field.WorldHeights[spine] = mid.SurfaceWorldY + 10f;

            var report = footprint.ValidateCarvedField(field, InlandWaterFootprintOptions.Default);

            Assert.AreEqual(0, report.CountOf(InlandWaterFootprintFailure.BedClearance),
                "a sub-cell bed must not fail the build");
            Assert.Greater(report.SubCellBedSamples, 0,
                "the unmeasurable sample must still be counted and surfaced");

            Object.DestroyImmediate(profile);
        }

        /// <summary>
        /// Rasterisation and carving both skip pad-protected cells, so validation must skip them too -
        /// otherwise it demands a bed in terrain the carve was never allowed to dig. That was the last
        /// bed-clearance class on seed 1 (every sample reported cell=None). The second half of this test
        /// is the important one: the gate must still fire once the exclusion is lifted, or this would be
        /// a guard that silences the very failure mode the check exists for.
        /// </summary>
        [Test]
        public void ValidateCarvedField_ExcludedCells_AreNotGatedButGateStillFires()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(24, 24, Cell, LandY);
            var plan = BuildRiverPlan(8, 200f);
            var profile = CreateProfile();

            var exclusion = new bool[field.Width * field.Height];
            for (var i = 0; i < exclusion.Length; i++)
                exclusion[i] = true;

            HydrologyCarver.Carve(field, plan, profile, exclusionMask: exclusion);

            var footprint = plan.EnsureFootprintPlan(profile);
            Assert.IsTrue(footprint.TryGetFeature(8, out var feature));
            Assert.IsNotNull(footprint.CarveExclusionMask,
                "the carve must publish the mask it was given");

            var mid = feature.Points[feature.Points.Count / 2];
            var spine = CellIndexOf(field, mid.CenterXZ);
            field.WorldHeights[spine] = mid.SurfaceWorldY + 10f;

            var report = footprint.ValidateCarvedField(field, InlandWaterFootprintOptions.Default);
            Assert.AreEqual(0, report.CountOf(InlandWaterFootprintFailure.BedClearance),
                "cells the carve was forbidden to touch must not be gated");

            // Same field, exclusion lifted: the violation must now be reported.
            footprint.CarveExclusionMask = null;
            report = footprint.ValidateCarvedField(field, InlandWaterFootprintOptions.Default);
            Assert.Greater(report.CountOf(InlandWaterFootprintFailure.BedClearance), 0,
                "the gate must still fire when nothing is excluded");

            Object.DestroyImmediate(profile);
        }
    }
}
#endif
