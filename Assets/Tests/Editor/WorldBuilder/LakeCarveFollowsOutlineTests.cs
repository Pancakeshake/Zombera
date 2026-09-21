#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Measures how much of an AUTHORED lake outline the carve actually digs.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     This is a MEASUREMENT, not a passing guard, and it is deliberately sharp where the existing
    ///     <c>PadAwareInlandWaterTests.Carve_LakeWithOutline_FollowsTheOutlineSpineNotTheBasinCells</c> is blunt.
    ///     That test only asserts that SOME water lands near the outline and none near the basin cells, which a
    ///     narrow straight capsule crossing a wide outline satisfies - so it cannot see the mismatch at all.
    ///     </para>
    ///     <para>
    ///     THE MISMATCH: <c>InlandWaterFootprintPlan.BuildLakeFeature</c> carves a lake as a four-control STRAIGHT
    ///     spine along the outline's principal axis carrying ONE uniform half-width taken from
    ///     <c>HydrologyProfile.LakeWidthMeters</c> - the authored outline's own width profile is used only as a
    ///     fallback when that setting is zero. The RENDERED mesh, however, is built from
    ///     <c>LakeRecord.OutlineXZ</c> exactly. So a hand-drawn lake is dug as a capsule and drawn as its outline,
    ///     and wherever the outline is wider than the capsule there is water rendered over ground that was never
    ///     excavated.
    ///     </para>
    ///     <para>
    ///     The fixture makes that unmissable: a 400 x 400 m outline with <c>lakeWidthMeters</c> set to 60 digs a
    ///     corridor roughly <c>2 * (30 + shoulder)</c> wide through the middle of it and leaves the rest of the
    ///     basin as dry, undug ground under the water mesh.
    ///     </para>
    /// </remarks>
    public sealed class LakeCarveFollowsOutlineTests
    {
        private const float Cell = 16f;
        private const int Side = 60;
        private const float LandY = 40f;

        /// <summary>Outline square, in metres, centred in the 960 m fixture.</summary>
        private const float OutlineMin = 280f;
        private const float OutlineMax = 680f;

        /// <summary>Narrow enough that the uniform capsule cannot cover the authored outline.</summary>
        private const float NarrowLakeWidthMeters = 60f;

        [Test]
        public void Carve_LakeOutlineWiderThanLakeWidth_DigsTheWholeAuthoredOutline()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, LandY);
            var plan = new HydrologyPlan(Side, Side, Cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);

            // The lake record comes from the REAL authored-course path, not a hand-built record, so this also
            // covers closed-course conversion and basin-cell rasterisation.
            var lakes = AuthoredWaterSourceConverter.BuildLakes(
                new[] { AuthoredSquareLake(OutlineMin, OutlineMax) }, field, null);
            Assert.AreEqual(1, lakes.Length, "the authored closed course must convert to exactly one lake");
            plan.ReplaceWaterFeatures(null, lakes);

            var profile = NarrowLakeProfile();
            HydrologyCarver.Carve(field, plan, profile);

            var interior = 0;
            var interiorDug = 0;
            var cornerDug = 0;
            var cornerTotal = 0;
            for (var z = 0; z < plan.Height; z++)
            {
                for (var x = 0; x < plan.Width; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    if (center.x < OutlineMin || center.x > OutlineMax ||
                        center.y < OutlineMin || center.y > OutlineMax)
                        continue;

                    interior++;
                    var isLake = plan.WaterClass[plan.Index(x, z)] == WorldWaterClass.Lake;
                    if (isLake)
                        interiorDug++;

                    // The corners are the furthest points from the principal axis, so they are exactly where a
                    // straight capsule falls short of a square outline.
                    var nearCorner = Mathf.Min(
                        Vector2.Distance(center, new Vector2(OutlineMin, OutlineMin)),
                        Vector2.Distance(center, new Vector2(OutlineMax, OutlineMax)));
                    if (nearCorner > 120f)
                        continue;

                    cornerTotal++;
                    if (isLake)
                        cornerDug++;
                }
            }

            Assert.Greater(interior, 0, "the fixture outline must cover planning cells");
            var dugFraction = interiorDug / (float)interior;
            var measured =
                $"outline={OutlineMax - OutlineMin:F0}m square lakeWidth={NarrowLakeWidthMeters:F0}m " +
                $"interiorCells={interior} dugCells={interiorDug} ({dugFraction:P1}) " +
                $"cornerCells={cornerTotal} cornerDug={cornerDug}";

            // Logged as well as asserted: the REPORT only lists passed test names, so the measured fraction has to
            // reach Unity's own log to be readable after a green run.
            Debug.Log("[LakeCarveFollowsOutline] " + measured);

            Assert.Greater(
                cornerDug, 0,
                $"the carve must excavate the authored outline's corners, which a straight capsule misses [{measured}]");

            Assert.Greater(
                dugFraction, 0.9f,
                $"the carve must dig the authored outline, not a capsule through it [{measured}]");

            Object.DestroyImmediate(profile);
        }

        /// <summary>
        ///     Carve profile whose lake radius is far narrower than the outline under test.
        /// </summary>
        /// <remarks>
        ///     <c>followTerrain: false</c> because this test's subject is the AUTHORED level: with terrain
        ///     following on, the solve overwrites the very surface value under test and a failure would read as a
        ///     broken assertion rather than a profile in the wrong mode.
        /// </remarks>
        private static HydrologyProfile NarrowLakeProfile()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                seaLevel: 0f,
                minRiverBedDepthBelowSea: 2f,
                minLakeBedDepthBelowSea: 4f,
                maxRiverLandElevationAboveSeaMeters: 120f,
                carveShoulderWidthMeters: 36f,
                carveStrength: 1f,
                bankFreeboardMeters: 1f,
                edgeBurialMeters: 4f,
                followTerrain: false);

            var so = new SerializedObject(profile);
            var width = so.FindProperty("lakeWidthMeters");
            Assert.IsNotNull(width, "lakeWidthMeters must still be a serialized field for this test to mean anything");
            width.floatValue = NarrowLakeWidthMeters;
            so.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        /// <summary>A closed square course whose ring is <paramref name="min"/>..<paramref name="max"/> on both axes.</summary>
        private static AuthoredWaterCourse AuthoredSquareLake(float min, float max) => new()
        {
            SourceGuid = "authored-square-lake",
            SplineIndex = 0,
            Closed = true,
            PointsXZ = new[]
            {
                new Vector2(min, min), new Vector2(max, min),
                new Vector2(max, max), new Vector2(min, max)
            },
            // A level every control agrees on, so the lake is a level body.
            SurfaceWorldYMeters = new[] { LandY, LandY, LandY, LandY },
            DepthMeters = new[] { 6f, 6f, 6f, 6f }
        };
    }
}
#endif
