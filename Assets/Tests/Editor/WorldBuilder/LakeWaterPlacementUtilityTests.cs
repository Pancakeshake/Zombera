#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Lake eligibility, footprint bounds and scope, plus the owned lake mesh generator that replaced the previous
    /// backend's lake spline builder.
    /// </summary>
    /// <remarks>
    ///     Retargeted from the removed third-party lake placement utility. The eligibility, bounds and scope rules were
    ///     never about the backend and are kept; the assertions about generated spline objects were replaced by
    ///     assertions about the owned mesh builder, which is what actually draws a lake now.
    /// </remarks>
    public sealed class LakeWaterPlacementUtilityTests
    {
        [Test]
        public void IsEligible_RequiresUsableGeometryAndFiniteSurface()
        {
            var lake = CreateRectangleLake(4, 1f);
            Assert.IsTrue(WaterBodyPlacementUtility.IsEligible(lake, 0f, 2f));
            Assert.IsTrue(WaterBodyPlacementUtility.IsEligible(lake, 20f, 2f));
        }

        [Test]
        public void IsEligible_NullLakeIsIneligible() =>
            Assert.IsFalse(WaterBodyPlacementUtility.IsEligible(null, 0f, 100f));

        [Test]
        public void IsEligible_RejectsNonFiniteSurface()
        {
            var lake = CreateRectangleLake(4, 0f);
            lake.SurfaceWorldY = float.NaN;
            Assert.IsFalse(WaterBodyPlacementUtility.IsEligible(lake, 0f, 1f));
        }

        [Test]
        public void TryComputeBoundsXZ_PrefersStoredBounds()
        {
            var lake = CreateRectangleLake(4, 0f);

            Assert.IsTrue(WaterBodyPlacementUtility.TryComputeBoundsXZ(lake, out var bounds));
            Assert.AreEqual(0f, bounds.xMin, 1e-3f);
            Assert.AreEqual(200f, bounds.width, 1e-3f);
            Assert.AreEqual(60f, bounds.height, 1e-3f);
        }

        [Test]
        public void TryComputeBoundsXZ_FallsBackToOutline()
        {
            var lake = CreateRectangleLake(4, 0f);
            lake.BoundsXZ = default;

            Assert.IsTrue(WaterBodyPlacementUtility.TryComputeBoundsXZ(lake, out var bounds));
            Assert.AreEqual(200f, bounds.width, 1e-3f);
            Assert.AreEqual(60f, bounds.height, 1e-3f);
        }

        [Test]
        public void TryComputeBoundsXZ_FallsBackToBasinCells()
        {
            var lake = CreateRectangleLake(4, 0f);
            lake.BoundsXZ = default;
            lake.OutlineXZ = System.Array.Empty<Vector2>();

            Assert.IsTrue(WaterBodyPlacementUtility.TryComputeBoundsXZ(lake, out var bounds));
            // The outermost basin centers are at x 20..180 and z 20..40.
            Assert.AreEqual(160f, bounds.width, 1e-3f);
            Assert.AreEqual(20f, bounds.height, 1e-3f);
        }

        [Test]
        public void TryComputeBoundsXZ_EnforcesMinimumExtent()
        {
            var lake = CreateRectangleLake(4, 0f);
            lake.BoundsXZ = new Rect(0f, 0f, 4f, 4f);
            lake.OutlineXZ = System.Array.Empty<Vector2>();
            lake.BasinCellCentersXZ = System.Array.Empty<Vector2>();

            Assert.IsFalse(WaterBodyPlacementUtility.TryComputeBoundsXZ(lake, out _));
        }

        [Test]
        public void TryComputeBoundsXZ_RejectsLakeWithoutGeometry()
        {
            var lake = new LakeRecord { StableId = 9 };
            lake.OutlineXZ = System.Array.Empty<Vector2>();
            lake.BasinCellCentersXZ = System.Array.Empty<Vector2>();

            Assert.IsFalse(WaterBodyPlacementUtility.TryComputeBoundsXZ(lake, out _));
        }

        [Test]
        public void IsInScope_RequiresLakeInsideTheScopeBounds()
        {
            var scope = WorldBuildScope.Bounds(new Rect(0f, 0f, 200f, 200f));

            Assert.IsTrue(WaterBodyPlacementUtility.IsInScope(scope, CreateRectangleLake(1, 0f)));
            Assert.IsFalse(WaterBodyPlacementUtility.IsInScope(
                scope,
                new LakeRecord
                {
                    StableId = 2,
                    CenterXZ = new Vector2(5000f, 5000f),
                    BoundsXZ = new Rect(4900f, 4900f, 200f, 200f)
                }));
        }

        [Test]
        public void IsInScope_FullMapAlwaysContains()
        {
            Assert.IsTrue(WaterBodyPlacementUtility.IsInScope(
                WorldBuildScope.FullMap(new Rect(0f, 0f, 100f, 100f)),
                CreateRectangleLake(1, 0f)));
        }

        [TestCase(0f)]
        [TestCase(0.05f)]
        [TestCase(-0.05f)]
        public void TryBuildPlacement_SnapsSeaLevelLakeToSeaLevel(float lakeHeight)
        {
            var lake = CreateRectangleLake(91, lakeHeight);

            Assert.IsTrue(TryBuild(lake, 0f, 0.05f, out var placement));
            Assert.AreEqual(lake.StableId, placement.StableId);
            Assert.IsFalse(placement.IsElevated);
            Assert.AreEqual(0f, placement.SurfaceWorldY, 0.0001f);
        }

        [TestCase(0.051f)]
        [TestCase(-0.051f)]
        [TestCase(4f)]
        public void TryBuildPlacement_KeepsElevatedLakeSurface(float lakeHeight)
        {
            var lake = CreateRectangleLake(91, lakeHeight);

            Assert.IsTrue(TryBuild(lake, 0f, 0.05f, out var placement));
            Assert.IsTrue(placement.IsElevated);
            Assert.AreEqual(lakeHeight, placement.SurfaceWorldY, 0.0001f);
        }

        [Test]
        public void TryBuildPlacement_FloorsToleranceAtElevationEpsilon()
        {
            Assert.IsTrue(TryBuild(CreateRectangleLake(1, 0.04f), 0f, 0f, out var near));
            Assert.IsFalse(near.IsElevated);

            Assert.IsTrue(TryBuild(CreateRectangleLake(1, 0.06f), 0f, 0f, out var far));
            Assert.IsTrue(far.IsElevated);
            Assert.AreEqual(0.06f, far.SurfaceWorldY, 0.0001f);
        }

        [Test]
        public void TryBuildPlacement_UsesAuthoredToleranceOverride()
        {
            var lake = CreateRectangleLake(91, 5f);

            Assert.IsTrue(TryBuild(lake, 0f, 2f, out var tight));
            Assert.IsTrue(tight.IsElevated);

            Assert.IsTrue(TryBuild(lake, 0f, 8f, out var loose));
            Assert.IsFalse(loose.IsElevated);
            Assert.AreEqual(0f, loose.SurfaceWorldY, 0.0001f);
        }

        [Test]
        public void TryBuildPlacement_RejectsOutOfScopeLake()
        {
            var lake = CreateRectangleLake(91, 4f);
            var scope = WorldBuildScope.Bounds(new Rect(2000f, 2000f, 100f, 100f));

            Assert.IsFalse(WaterBodyPlacementUtility.TryBuildPlacement(lake, 0f, 0.05f, scope, out _));
        }

        // ---------------------------------------------------------------------------------------------------------
        // Owned lake mesh generation, replacing the removed backend's spline assertions.
        // ---------------------------------------------------------------------------------------------------------

        [Test]
        public void LakeMesh_LevelSurfaceAndClosedVolume()
        {
            var lake = CreateRectangleLake(91, 22f);
            var mesh = new WaterMeshData();

            Assert.IsTrue(WaterLakeMeshBuilder.TryBuild(lake.OutlineXZ, lake.SurfaceWorldY, lake.MaxDepthMeters, mesh));

            // The surface is one LEVEL height, which is what the carve shapes the shore to meet.
            var sawSurfaceVertex = false;
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                var y = mesh.Vertices[i].y;
                if (Mathf.Abs(y - lake.SurfaceWorldY) < 1e-3f)
                    sawSurfaceVertex = true;
                else
                    Assert.AreEqual(
                        lake.SurfaceWorldY - lake.MaxDepthMeters, y, 1e-3f,
                        "Every generated vertex is either on the level surface or on the bed.");
            }

            Assert.IsTrue(sawSurfaceVertex, "The lake must have surface vertices at its recorded surface height.");
            Assert.Greater(mesh.TriangleCount, 0);
        }

        [Test]
        public void LakeMesh_IsConcaveAware_DoesNotFillABay()
        {
            // An L-shaped shoreline: a convex fan would triangulate straight across the notch, filling a bay the lake does
            // not occupy. The triangulated surface area is the check that it did not.
            var outline = new[]
            {
                new Vector2(0f, 0f), new Vector2(200f, 0f), new Vector2(200f, 60f),
                new Vector2(100f, 60f), new Vector2(100f, 140f), new Vector2(0f, 140f)
            };
            var mesh = new WaterMeshData();

            Assert.IsTrue(WaterLakeMeshBuilder.TryBuild(outline, 10f, 5f, mesh));

            var area = 0f;
            for (var t = 0; t < mesh.Triangles.Count; t += 3)
            {
                var a = mesh.Vertices[mesh.Triangles[t]];
                var b = mesh.Vertices[mesh.Triangles[t + 1]];
                var c = mesh.Vertices[mesh.Triangles[t + 2]];
                // Only the level surface contributes; the bed cap sits at a different height.
                if (Mathf.Abs(a.y - 10f) > 1e-3f || Mathf.Abs(b.y - 10f) > 1e-3f || Mathf.Abs(c.y - 10f) > 1e-3f)
                    continue;
                area += Mathf.Abs((b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z)) * 0.5f;
            }

            // The L covers 200x60 plus 100x80, i.e. 20000 m^2. A fan across the notch would report ~48000.
            Assert.AreEqual(20000f, area, 50f, "The lake surface must not bridge its own concave notch.");
        }

        [Test]
        public void LakeMesh_RejectsDegenerateOutline()
        {
            var mesh = new WaterMeshData();
            Assert.IsFalse(WaterLakeMeshBuilder.TryBuild(new[] { Vector2.zero, Vector2.right }, 0f, 1f, mesh));
            Assert.IsTrue(mesh.IsEmpty, "A rejected lake must leave the buffer untouched.");
        }

        private static bool TryBuild(
            LakeRecord lake,
            float seaLevelWorldY,
            float toleranceMeters,
            out WaterBodyPlacementUtility.LakePlacement placement) =>
            WaterBodyPlacementUtility.TryBuildPlacement(
                lake,
                seaLevelWorldY,
                toleranceMeters,
                WorldBuildScope.FullMap(new Rect(-500f, -500f, 1000f, 1000f)),
                out placement);

        private static LakeRecord CreateRectangleLake(ulong stableId, float surfaceWorldY) => new()
        {
            StableId = stableId,
            CenterXZ = new Vector2(100f, 30f),
            SurfaceWorldY = surfaceWorldY,
            MaxDepthMeters = 6f,
            AreaMetersSq = 12000f,
            BoundsXZ = new Rect(0f, 0f, 200f, 60f),
            OutlineXZ = new[]
            {
                new Vector2(0f, 0f), new Vector2(200f, 0f),
                new Vector2(200f, 60f), new Vector2(0f, 60f)
            },
            BasinCellCentersXZ = new[]
            {
                new Vector2(20f, 20f), new Vector2(100f, 20f), new Vector2(180f, 20f),
                new Vector2(20f, 40f), new Vector2(100f, 40f), new Vector2(180f, 40f)
            }
        };
    }
}
#endif
