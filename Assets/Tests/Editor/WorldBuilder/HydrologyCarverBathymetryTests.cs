#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class HydrologyCarverBathymetryTests
    {
        [Test]
        public void Carve_OceanCells_LowerBedBelowSea()
        {
            const int size = 4;
            const float cell = 16f;
            const float landY = 0.1f;
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(size, size, cell, landY);
            var plan = new HydrologyPlan(size, size, cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);

            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                plan.WaterClass[i] = WorldWaterClass.Ocean;
                plan.SurfaceWorldY[i] = 17f;
            }

            var profile = CreateHydrologyProfile(seaLevel: 0f);
            HydrologyCarver.Carve(field, plan, profile);

            for (var i = 0; i < field.WorldHeights.Length; i++)
            {
                Assert.AreEqual(-0.25f, field.WorldHeights[i], 0.05f);
                Assert.AreEqual(WorldWaterClass.Ocean, plan.WaterClass[i]);
                Assert.AreEqual(0f, plan.SurfaceWorldY[i], 0.01f);
            }

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void Carve_LowLandRiver_PreservesSurfaceAndCarvesClearance()
        {
            const int size = 8;
            const float cell = 16f;
            const float landY = 20f;
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(size, size, cell, landY);
            var plan = new HydrologyPlan(size, size, cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);

            var points = new[]
            {
                new Vector2(cell * 2f, cell * 2f),
                new Vector2(cell * 5f, cell * 2f),
                new Vector2(cell * 5f, cell * 5f)
            };
            // A 32 m wide channel is needed: the carver only stamps WorldWaterClass.River inside
            // the target wet footprint, so a narrower river never covers a planning-grid cell centre.
            plan.ReplaceWaterFeatures(new[]
            {
                new RiverPolyline
                {
                    StableId = 1,
                    RiverSystemStableId = 1,
                    PointsXZ = points,
                    WidthMeters = new[] { 32f, 32f, 32f },
                    DepthMeters = new[] { 2f, 2f, 2f },
                    FlowAccumulation = 100f,
                    HasOceanMouth = true,
                    OceanMouthXZ = points[points.Length - 1]
                }
            }, null);
            var preservedCell = plan.Index(2, 2);
            plan.WaterClass[preservedCell] = WorldWaterClass.River;
            plan.SurfaceWorldY[preservedCell] = 12f;

            // TERRAIN FOLLOWING OFF, on purpose: this test's subject is that a surface ALREADY MARKED on the plan is
            // preserved, and that is the branch ApplyBaseLevels leaves alone (`if (!profile.FollowTerrain ... continue`).
            // With the shipped default (followTerrain = 1) the solve legitimately replaces the marked 12 with the
            // ground less the ditch, so the assertion below would be testing the wrong mode.
            var profile = CreateHydrologyProfile(seaLevel: 0f, followTerrain: false);
            HydrologyCarver.Carve(field, plan, profile);

            var foundRiver = false;
            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                if (plan.WaterClass[i] != WorldWaterClass.River)
                    continue;
                foundRiver = true;
                Assert.LessOrEqual(field.WorldHeights[i], plan.SurfaceWorldY[i] - 2f + 0.05f);
                Assert.Greater(plan.DepthMeters[i], 0f);
                Assert.LessOrEqual(plan.DepthMeters[i], 8f + 0.01f);
            }

            Assert.IsTrue(foundRiver, "Expected stamped river cells.");
            Assert.AreEqual(12f, plan.SurfaceWorldY[preservedCell], 0.01f);
            Object.DestroyImmediate(profile);
        }

        [Test]
        public void Carve_HighLandMarkedRiver_DoesNotSeaClampThroughMountain()
        {
            const int size = 4;
            const float cell = 16f;
            const float mountainY = 220f;
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(size, size, cell, mountainY);
            var plan = new HydrologyPlan(size, size, cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);

            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                plan.WaterClass[i] = WorldWaterClass.River;
                plan.DepthMeters[i] = 3f;
                plan.SurfaceWorldY[i] = mountainY;
            }

            var profile = CreateHydrologyProfile(seaLevel: 0f);
            HydrologyCarver.Carve(field, plan, profile);

            for (var i = 0; i < field.WorldHeights.Length; i++)
            {
                Assert.Greater(field.WorldHeights[i], 100f, "Mountain cells must not be quarried to sea floor.");
                Assert.That(Mathf.Abs(plan.SurfaceWorldY[i]) > 0.01f);
            }

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void Carve_LakeCells_PreserveSurfaceAndCarveClearance()
        {
            const int size = 6;
            const float cell = 16f;
            const float landY = 25f;
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(size, size, cell, landY);
            var plan = new HydrologyPlan(size, size, cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);

            // A lake must span several cells: the carve now rasterises the footprint's medial spline
            // rather than stamping BasinCellCentersXZ directly (the plan's matched-ribbon contract),
            // so a sub-cell lake has no cell centre inside its waterline. Production lakes are gated by
            // lakeMinAreaMetersSq (40,000 m2 ~ 12x12 cells), so this is a fixture constraint, not a
            // behavioural limit. The original 2x2 / 16 m fixture also degenerated PCA (square point
            // set), dropping the plan to BuildBoundsSpine with an unset BoundsXZ and a 0.5 m width.
            var centers = new Vector2[12];
            var nextCenter = 0;
            for (var gx = 0; gx < 4; gx++)
            {
                for (var gy = 0; gy < 3; gy++)
                    centers[nextCenter++] = new Vector2((1.5f + gx) * cell, (2.5f + gy) * cell);
            }

            var lake = new LakeRecord
            {
                StableId = 9,
                CenterXZ = centers[0],
                SurfaceWorldY = 22f,
                MaxDepthMeters = 4f,
                BasinCellCentersXZ = centers,
                OutlineXZ = new[]
                {
                    new Vector2(1.5f * cell, 2.5f * cell),
                    new Vector2(4.5f * cell, 2.5f * cell),
                    new Vector2(4.5f * cell, 4.5f * cell),
                    new Vector2(1.5f * cell, 4.5f * cell),
                    new Vector2(1.5f * cell, 2.5f * cell)
                },
                ConnectedRiverSystemStableId = 1
            };
            plan.ReplaceWaterFeatures(null, new[] { lake });

            var profile = CreateHydrologyProfile(seaLevel: 0f);
            HydrologyCarver.Carve(field, plan, profile);

            Assert.AreEqual(22f, lake.SurfaceWorldY, 0.01f);
            var foundLake = false;
            var deepest = float.MaxValue;
            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                if (plan.WaterClass[i] != WorldWaterClass.Lake)
                    continue;
                foundLake = true;
                // EVERY claimed lake cell must be dug BELOW the lake's surface. This is the invariant the raise
                // closure and the carver's owner-wet-bed veto exist to protect: a claimed cell left above the
                // surface is the water plane standing proud of its own bed.
                Assert.Less(field.WorldHeights[i], lake.SurfaceWorldY,
                    "a cell claimed as lake water must be dug below the lake surface");
                Assert.AreEqual(lake.SurfaceWorldY, plan.SurfaceWorldY[i], 0.01f);
                Assert.LessOrEqual(plan.DepthMeters[i], 8f + 0.01f);
                deepest = Mathf.Min(deepest, field.WorldHeights[i]);
            }

            Assert.IsTrue(foundLake, "Expected stamped lake cells.");

            // AND THE BED ITSELF must still hold the configured clearance - asserted on the DEEPEST cell, not on
            // every cell. With LakeBedWidthFraction at 0 the lake keeps its "classic bed", which the tuning asset's
            // own tooltip defines as derived from ShoreBlendWidthMeters, i.e. an interior bed with a shore RAMP
            // outside it, so the cells on that ramp are correctly shallower than full clearance. Demanding full
            // clearance on every claimed cell would require a flat shelf across the whole lake, which is the opposite
            // of what the shipped asset asks for.
            Assert.LessOrEqual(deepest, lake.SurfaceWorldY - 4f + 0.05f,
                "the lake bed must hold its configured clearance; deepest was " + deepest.ToString("F2") +
                " against a surface of " + lake.SurfaceWorldY.ToString("F2"));
            Object.DestroyImmediate(profile);
        }

        /// <summary>The shared inland-water profile, so this class cannot go stale on its own.</summary>
        /// <remarks>
        ///     This used to be a second copy of the same SerializedObject field lookups. When HydrologyProfile
        ///     de-knobbed several fields, both copies went stale at once and both threw an unexplained
        ///     NullReferenceException from a fixture line; delegating leaves ONE place to track the profile.
        /// </remarks>
        private static HydrologyProfile CreateHydrologyProfile(float seaLevel, bool followTerrain = true) =>
            WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                seaLevel: seaLevel, followTerrain: followTerrain);
    }
}
#endif
