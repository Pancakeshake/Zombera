#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Ocean;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Guards the shared inland water footprint contract at its two consumers:
    /// <list type="bullet">
    /// <item>the city road builder, which must never refill a carved channel (public protection API only),</item>
    /// <item>the owned river and lake mesh builders, which must produce deterministic geometry at the width the carve
    /// was validated against.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    ///     Retargeted from the removed backend's spline builders. The road-protection half is unchanged, because the
    ///     footprint contract it exercises was never about the renderer. The generation half now asserts mesh geometry
    ///     rather than a generated object graph.
    /// </remarks>
    public sealed class InlandWaterRoadProtectionTests
    {
        private const float SeaLevelWorldY = 5f;
        private const float LakeSurfaceWorldY = 22f;
        private const float RoadBedClearanceMeters = 2f;
        private const ulong RiverStableId = 1UL;
        private const ulong LakeStableId = 9UL;

        // ---------------------------------------------------------------- A. road / city refinement

        /// <summary>
        /// A1-A6: the footprint instance round-trips, inside points are protected, outside points are
        /// untouched, the bed floor clamps a filling candidate and never raises a lowering one.
        /// </summary>
        [Test]
        public void RoadBuilder_ClampsRefillInsideFootprint()
        {
            var profile = CreateHydrologyProfile();
            var roadRoot = new GameObject("RoadBuilder");
            try
            {
                var plan = CreatePlan(CreateRiver(), null, profile);
                var footprint = InlandWaterFootprintPlan.Build(plan, profile);
                var feature = RequireFeature(footprint, RiverStableId);

                var builder = roadRoot.AddComponent<CityPrefabRoadNetworkBuilder>();
                builder.SetWaterFootprintPlan(footprint, minimumBedClearanceMeters: RoadBedClearanceMeters);

                Assert.AreSame(footprint, builder.InlandWaterFootprintPlan);

                var centerline = feature.Points[0].CenterXZ;
                var offFootprint = new Vector2(centerline.x, centerline.y + 200f);
                Assert.Greater(
                    Vector2.Distance(centerline, offFootprint),
                    feature.Points[0].TargetWetHalfWidthMeters + feature.Points[0].BankShoulderMeters,
                    "The outside probe must clear the wet span plus the bank shoulder.");

                Assert.IsTrue(builder.IsWaterProtected(centerline), "River centreline must be protected.");
                Assert.IsFalse(builder.IsWaterProtected(offFootprint), "Ground beyond the footprint is unprotected.");

                var bedFloorY = feature.Points[0].SurfaceWorldY - RoadBedClearanceMeters;
                Assert.AreEqual(bedFloorY, builder.ResolveProtectedGroundHeight(centerline, 100f), 0.01f);
                Assert.AreEqual(-500f, builder.ResolveProtectedGroundHeight(centerline, -500f), 0.01f);
                Assert.AreEqual(100f, builder.ResolveProtectedGroundHeight(offFootprint, 100f), 0.01f);
            }
            finally
            {
                DestroyAll(profile, roadRoot);
            }
        }

        /// <summary>A7: clearing the plan (null) removes every protection.</summary>
        [Test]
        public void RoadBuilder_NullFootprintClearsProtection()
        {
            var profile = CreateHydrologyProfile();
            var roadRoot = new GameObject("RoadBuilder");
            try
            {
                var plan = CreatePlan(CreateRiver(), null, profile);
                var footprint = InlandWaterFootprintPlan.Build(plan, profile);
                var centerline = RequireFeature(footprint, RiverStableId).Points[0].CenterXZ;

                var builder = roadRoot.AddComponent<CityPrefabRoadNetworkBuilder>();
                builder.SetWaterFootprintPlan(footprint, RoadBedClearanceMeters);
                Assert.IsTrue(builder.IsWaterProtected(centerline));

                builder.SetWaterFootprintPlan(null);

                Assert.IsNull(builder.InlandWaterFootprintPlan);
                Assert.IsFalse(builder.IsWaterProtected(centerline));
                Assert.AreEqual(100f, builder.ResolveProtectedGroundHeight(centerline, 100f), 0.01f);
            }
            finally
            {
                DestroyAll(profile, roadRoot);
            }
        }

        /// <summary>A8: a river feature and a lake feature both protect their own centreline.</summary>
        [Test]
        public void RoadBuilder_BothRiverAndLakeProtect()
        {
            var profile = CreateHydrologyProfile();
            var roadRoot = new GameObject("RoadBuilder");
            try
            {
                var plan = CreatePlan(CreateRiver(), CreateLake(), profile);
                var footprint = InlandWaterFootprintPlan.Build(plan, profile);
                var river = RequireFeature(footprint, RiverStableId);
                var lake = RequireFeature(footprint, LakeStableId);

                Assert.AreEqual(InlandWaterFootprintPlan.FeatureKind.River, river.Kind);
                Assert.AreEqual(InlandWaterFootprintPlan.FeatureKind.Lake, lake.Kind);
                Assert.GreaterOrEqual(lake.Points.Count, 2, "The lake medial spine must be non-degenerate.");
                Assert.IsTrue(lake.Points[0].TargetWetHalfWidthMeters > 1f, "Lake spine needs a real half width.");

                var builder = roadRoot.AddComponent<CityPrefabRoadNetworkBuilder>();
                builder.SetWaterFootprintPlan(footprint, RoadBedClearanceMeters);

                Assert.IsTrue(builder.IsWaterProtected(river.Points[0].CenterXZ), "River centreline.");
                Assert.IsTrue(builder.IsWaterProtected(lake.Points[0].CenterXZ), "Lake spine endpoint.");
                Assert.IsTrue(builder.IsWaterProtected(Midpoint(lake)), "Lake spine midpoint.");
            }
            finally
            {
                DestroyAll(profile, roadRoot);
            }
        }

        // ------------------------------------------------- B. owned ribbon and lake generation

        /// <summary>
        ///     The owned river ribbon builder is deterministic, emits a closed volume, and reproduces the authored
        ///     rendered width rather than the fit's narrowed working datum.
        /// </summary>
        /// <remarks>
        ///     Replaces the previous backend's assertions about generated spline hierarchies. What mattered in those is
        ///     still asserted here: one reach produces one ribbon, an identical rebuild produces identical geometry, and
        ///     the width drawn equals the width the carve was validated against. What is gone is the object-graph shape -
        ///     wrapper folders and per-point component stacks - because the owned builder emits mesh geometry directly.
        /// </remarks>
        [Test]
        public void RiverRibbon_BuildsDeterministicVolumeAtTheRenderedWidth()
        {
            var profile = CreateHydrologyProfile();
            try
            {
                var plan = CreatePlan(CreateRiver(), null, profile);
                var footprint = InlandWaterFootprintPlan.Build(plan, profile);
                var feature = RequireFeature(footprint, RiverStableId);

                var first = BuildRibbon(feature);
                var second = BuildRibbon(feature);

                Assert.IsNotNull(first, "A river reach with two controls must produce a ribbon.");
                Assert.AreEqual(first.Centers.Count, second.Centers.Count, "Sample count must be deterministic.");
                Assert.AreEqual(first.Mesh.VertexCount, second.Mesh.VertexCount, "Vertex count must be deterministic.");
                Assert.AreEqual(first.Mesh.TriangleCount, second.Mesh.TriangleCount, "Topology must be deterministic.");
                for (var i = 0; i < first.Mesh.VertexCount; i++)
                {
                    Assert.AreEqual(
                        first.Mesh.Vertices[i].x, second.Mesh.Vertices[i].x, 1e-4f,
                        $"Vertex {i} X drifted between identical rebuilds.");
                    Assert.AreEqual(
                        first.Mesh.Vertices[i].z, second.Mesh.Vertices[i].z, 1e-4f,
                        $"Vertex {i} Z drifted between identical rebuilds.");
                }

                // Three vertices per sample - left bank, surface centre, right bank - which is what makes the ribbon a
                // closed volume rather than a single-sided surface that reads as a hole from below the water.
                Assert.AreEqual(first.Centers.Count * 3, first.Mesh.VertexCount);

                for (var i = 0; i < first.HalfWidths.Count; i++)
                {
                    Assert.AreEqual(
                        20f, first.HalfWidths[i], 0.5f,
                        "40 m of authored width renders a 20 m half-width; the sampler halves what it calls the radius.");
                }
            }
            finally
            {
                DestroyAll(profile);
            }
        }

        /// <summary>A degenerate reach is refused rather than producing a sliver.</summary>
        [Test]
        public void RiverRibbon_RejectsADegenerateReach()
        {
            var singlePoint = new List<Vector3> { new(0f, 0f, 0f) };
            Assert.IsNull(
                WaterRiverRibbonMeshBuilder.TryBuild(
                    singlePoint, 20f, new[] { 2f }, new[] { 1f }, 1, closed: false),
                "A one-control reach cannot form a ribbon and must be refused.");
        }

        /// <summary>
        ///     The owned lake mesh is generated at one level surface height across the whole outline, which is the
        ///     contract a lake carries instead of a per-point spline stack.
        /// </summary>
        [Test]
        public void LakeMesh_UsesOnePlacementSurfaceHeight()
        {
            var mesh = new WaterMeshData();
            var lake = CreateLake();

            Assert.IsTrue(WaterLakeMeshBuilder.TryBuild(lake.OutlineXZ, LakeSurfaceWorldY, lake.MaxDepthMeters, mesh));

            var surfaceVertices = 0;
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                if (Mathf.Abs(mesh.Vertices[i].y - LakeSurfaceWorldY) < 1e-3f)
                    surfaceVertices++;
            }

            Assert.Greater(surfaceVertices, 0, "Every lake control shares one placement surface height.");
            Assert.Greater(mesh.TriangleCount, 0);
        }

        // ------------------------------------------------------------------------------- helpers

        /// <summary>
        ///     Builds the owned ribbon for a footprint feature, using the same per-control depth the system uses.
        /// </summary>
        private static RiverRibbonResult BuildRibbon(InlandWaterFootprintPlan.Feature feature)
        {
            var controls = new List<Vector3>(feature.Points.Count);
            var depths = new List<float>(feature.Points.Count);
            var speeds = new List<float>(feature.Points.Count);
            for (var i = 0; i < feature.Points.Count; i++)
            {
                var point = feature.Points[i];
                controls.Add(new Vector3(point.CenterXZ.x, point.SurfaceWorldY, point.CenterXZ.y));
                depths.Add(Mathf.Max(0.05f, point.RequestedBedClearanceMeters));
                // A constant speed keeps this test about geometry; the system's own ramp is exercised by the query tests.
                speeds.Add(2f);
            }

            return WaterRiverRibbonMeshBuilder.TryBuild(controls, 40f, depths, speeds, 1, closed: false);
        }

        private static Vector2 Midpoint(InlandWaterFootprintPlan.Feature feature)
        {
            var first = feature.Points[0].CenterXZ;
            var last = feature.Points[feature.Points.Count - 1].CenterXZ;
            return (first + last) * 0.5f;
        }

        private static InlandWaterFootprintPlan.Feature RequireFeature(
            InlandWaterFootprintPlan footprint,
            ulong stableId)
        {
            Assert.IsTrue(
                footprint.TryGetFeature(stableId, out var feature),
                $"Footprint is missing feature {stableId}.");
            Assert.IsNotNull(feature);
            return feature;
        }

        private static RiverPolyline CreateRiver() => new()
        {
            StableId = RiverStableId,
            RiverSystemStableId = RiverStableId,
            Kind = RiverKind.MainStem,
            PointsXZ = new[] { new Vector2(32f, 32f), new Vector2(112f, 32f) },
            WidthMeters = new[] { 40f, 40f },
            DepthMeters = new[] { 2f, 2f },
            FlowAccumulation = 100f,
            HasOceanMouth = false
        };

        private static LakeRecord CreateLake() => new()
        {
            StableId = LakeStableId,
            CenterXZ = new Vector2(350f, 20f),
            SurfaceWorldY = LakeSurfaceWorldY,
            AreaMetersSq = 10000f,
            MaxDepthMeters = 4f,
            BoundsXZ = new Rect(300f, 0f, 100f, 40f),
            OutlineXZ = new[]
            {
                new Vector2(300f, 0f),
                new Vector2(400f, 0f),
                new Vector2(400f, 40f),
                new Vector2(300f, 40f)
            },
            BasinCellCentersXZ = new[]
            {
                new Vector2(310f, 6f), new Vector2(330f, 6f), new Vector2(350f, 6f), new Vector2(370f, 6f),
                new Vector2(310f, 20f), new Vector2(330f, 20f), new Vector2(350f, 20f), new Vector2(370f, 20f),
                new Vector2(310f, 34f), new Vector2(330f, 34f), new Vector2(350f, 34f), new Vector2(370f, 34f)
            },
            ConnectedRiverSystemStableId = RiverStableId
        };

        /// <summary>Row-major hydrology with a wet surface everywhere, so river surfaces are sampled, not guessed.</summary>
        private static HydrologyPlan CreatePlan(
            RiverPolyline river,
            LakeRecord lake,
            HydrologyProfile profile)
        {
            var plan = new HydrologyPlan(32, 16, 16f, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);
            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                plan.WaterClass[i] = WorldWaterClass.River;
                plan.SurfaceWorldY[i] = profile.SeaLevelWorldY;
            }

            plan.ReplaceWaterFeatures(
                river != null ? new[] { river } : System.Array.Empty<RiverPolyline>(),
                lake != null ? new[] { lake } : System.Array.Empty<LakeRecord>());
            return plan;
        }

        /// <summary>
        ///     The canonical inland-water hydrology profile, from the shared fixture.
        /// </summary>
        /// <remarks>
        ///     Delegates rather than writing serialized fields by name. The inline version this replaced named fields that
        ///     had since been renamed or turned into constants, so every test that needed a profile died with a bare
        ///     NullReferenceException instead of saying which field was gone. The fixture reports the missing field itself.
        /// </remarks>
        private static HydrologyProfile CreateHydrologyProfile() =>
            WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(seaLevel: SeaLevelWorldY);
        private static void DestroyAll(params Object[] objects)
        {
            for (var i = 0; i < objects.Length; i++)
            {
                if (objects[i] != null)
                    Object.DestroyImmediate(objects[i]);
            }
        }
    }
}
#endif
