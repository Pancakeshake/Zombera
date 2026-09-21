#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// End to end through the real pipeline: an authored CLOSED lake and an authored river, solved on a GENERATED
    /// coastal landform, then carved - and the rendered mesh built from the same record.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     This is the only test that drives <c>HydrologySolver.Solve</c> itself. Every other water test builds a
    ///     <c>HydrologyPlan</c> by hand, which is why the lake path could be dead for so long without anything
    ///     failing: a hand-built plan never asks the solver whether it can produce a lake at all.
    ///     </para>
    ///     <para>
    ///     The landform is generated rather than flat on purpose. The router needs a real COAST to find an ocean
    ///     mouth, and the carve ceiling needs real relief to have something to reject, so a flat fixture would
    ///     silently stop testing either.
    ///     </para>
    /// </remarks>
    public sealed class LakeRiverOceanIntegrationTests
    {
        private const int Seed = 7;
        private const int TilesPerSide = 3;
        private const float TileSizeMeters = 1000f;
        private const float CellSize = 24f;

        /// <summary>Half the square lake ring's edge, in metres. 400 m across at a 24 m cell is ~16 cells.</summary>
        private const float LakeHalfExtent = 200f;

        /// <summary>
        ///     Ground at or above this is treated as genuine land rather than coast or ocean. The lake site is then the
        ///     LOWEST such cell, so its absolute height comes from the terrain's own scale instead of a hardcoded band -
        ///     measured on one generated field the interior ran from -80 m to 800 m with almost nothing between, which
        ///     is exactly the shape a fixed band gets wrong.
        /// </summary>
        private const float LandFloorMeters = 30f;

        /// <summary>Generous, so the ceiling is never what stops the route; the site choice does the constraining.</summary>
        private const float WaterCeilingMeters = 700f;

        [Test]
        public void Solve_AuthoredLakeAndRiver_CarvesOneLakeLinkedToARiverThatReachesTheSea()
        {
            var landforms = WorldBuilderTestFixtures.CreateAssetLikeLandformProfile();
            var hydro = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                seaLevel: 0f,
                minRiverBedDepthBelowSea: 2f,
                minLakeBedDepthBelowSea: 4f,
                maxRiverLandElevationAboveSeaMeters: WaterCeilingMeters,
                carveShoulderWidthMeters: 36f,
                carveStrength: 1f,
                bankFreeboardMeters: 1f,
                edgeBurialMeters: 4f);
            var grid = ScriptableObject.CreateInstance<TerrainGridProfile>();
            try
            {
                var worldPlan = CreateTinyPlan(Seed);
                var session = worldPlan.Session;
                var field = LandformGenerator.GenerateWithOrogen(
                    worldPlan, landforms, hydro, grid, Seed, fastLandforms: false, out _);

                var site = FindLakeSite(field);
                Assert.IsTrue(
                    site.HasValue,
                    "the generated field must offer inland ground in the site band. " +
                    DescribeInteriorHeights(field));

                var centre = field.CellCenterXZ(site.Value.x, site.Value.y);
                var lake = ClosedLakeCourse(centre);
                var river = RiverCourse(centre, session.WorldBoundsXZ.xMax);

                var hydrology = HydrologySolver.Solve(
                    field, hydro, landforms, session, null, new StubWaterSource(lake, river));

                Assert.AreEqual(1, hydrology.Lakes.Length, "the authored closed course must become exactly one lake");
                Assert.GreaterOrEqual(
                    hydrology.Rivers.Length, 1,
                    "a river must be routed to carry the lake's water away. Router said: " +
                    RiverRouteDiagnosticsCache.Last.omissionReason);

                var routed = hydrology.Rivers[0];
                Assert.IsTrue(routed.HasOceanMouth, "the river that drains the lake must reach the sea");

                // THE CONNECTION. The river leaves the lake, so its upstream end links to the lake and the lake
                // publishes that river as its outlet. Without this the footprint plan never tags the river's end
                // with LakeConnection, and the carve raises a concealed bank across the junction.
                Assert.AreEqual(
                    hydrology.Lakes[0].StableId, routed.SourceLakeStableId,
                    "the river must be linked to the lake it drains");
                Assert.IsTrue(hydrology.Lakes[0].HasOutlet, "a draining river IS the lake's outlet");
                Assert.AreEqual(routed.StableId, hydrology.Lakes[0].OutletRiverStableId);

                HydrologyCarver.Carve(field, hydrology, hydro);

                var lakeCells = CountClassified(field, hydrology, WorldWaterClass.Lake);
                Assert.Greater(lakeCells, 0, "the lake basin must actually be carved and classified");

                var submerged = CountSubmerged(field, hydrology, WorldWaterClass.Lake);
                Assert.AreEqual(
                    lakeCells, submerged,
                    "every carved lake cell must have its bed below the surface, or the water floats on dry ground");

                // RENDERS. The mesh the runtime builds comes from the same outline the carve was fitted to, which is
                // the whole point of the outline-fitted spine.
                var mesh = new WaterMeshData();
                Assert.IsTrue(
                    WaterLakeMeshBuilder.TryBuild(
                        hydrology.Lakes[0].OutlineXZ,
                        hydrology.Lakes[0].SurfaceWorldY,
                        hydrology.Lakes[0].MaxDepthMeters,
                        mesh),
                    "the lake record the solver produced must be buildable as a rendered mesh");
            }
            finally
            {
                Object.DestroyImmediate(landforms);
                Object.DestroyImmediate(hydro);
                Object.DestroyImmediate(grid);
            }
        }

        /// <summary>
        ///     The interior field's height distribution, so a failing site search reports the terrain it was looking at
        ///     instead of only that it found nothing.
        /// </summary>
        private static string DescribeInteriorHeights(LandformField field)
        {
            var margin = Mathf.RoundToInt(field.Width * 0.2f);
            var heights = new List<float>();
            for (var z = margin; z < field.Height - margin; z++)
            {
                for (var x = margin; x < field.Width - margin; x++)
                    heights.Add(field.WorldHeights[field.Index(x, z)]);
            }

            if (heights.Count == 0)
                return "the field has no interior cells at all";

            heights.Sort();
            return $"interior ground m: min={heights[0]:F0} p25={heights[heights.Count / 4]:F0} " +
                   $"median={heights[heights.Count / 2]:F0} p75={heights[heights.Count * 3 / 4]:F0} " +
                   $"max={heights[heights.Count - 1]:F0}";
        }

        /// <summary>
        ///     The LOWEST cell that is still genuine land, at least a quarter of the map in from each edge. Low ground
        ///     sits closest to the coast, which gives the river draining the lake the shortest and gentlest run to the
        ///     sea; a peak-top lake would have to descend the whole landform. Null when the field has no such cell,
        ///     which would mean the generated landform is all coast or all mountain.
        /// </summary>
        private static Vector2Int? FindLakeSite(LandformField field)
        {
            var margin = Mathf.RoundToInt(field.Width * 0.25f);
            var bestX = -1;
            var bestZ = -1;
            var bestY = float.MaxValue;
            for (var z = margin; z < field.Height - margin; z++)
            {
                for (var x = margin; x < field.Width - margin; x++)
                {
                    var height = field.WorldHeights[field.Index(x, z)];
                    if (height < LandFloorMeters || height >= bestY)
                        continue;
                    bestY = height;
                    bestX = x;
                    bestZ = z;
                }
            }

            return bestX < 0 ? null : new Vector2Int(bestX, bestZ);
        }

        /// <summary>
        ///     A closed square ring around <paramref name="centre" />. No authored level: the converter derives one from
        ///     the lowest ground on the ring, which is the only level the drawn basin can hold.
        /// </summary>
        private static AuthoredWaterCourse ClosedLakeCourse(Vector2 centre) => new()
        {
            SourceGuid = "integration-lake",
            SplineIndex = 0,
            Closed = true,
            PointsXZ = new[]
            {
                centre + new Vector2(-LakeHalfExtent, -LakeHalfExtent),
                centre + new Vector2(LakeHalfExtent, -LakeHalfExtent),
                centre + new Vector2(LakeHalfExtent, LakeHalfExtent),
                centre + new Vector2(-LakeHalfExtent, LakeHalfExtent)
            },
            DepthMeters = new[] { 6f, 6f, 6f, 6f }
        };

        /// <summary>
        ///     An open course from the lake's centre out to the map edge, which the boundary layout makes ocean. The
        ///     first control sits INSIDE the ring, which is what makes the solver link the two.
        /// </summary>
        private static AuthoredWaterCourse RiverCourse(Vector2 centre, float worldXMax) => new()
        {
            SourceGuid = "integration-river",
            SplineIndex = 1,
            Closed = false,
            PointsXZ = new[]
            {
                centre,
                new Vector2(Mathf.Lerp(centre.x, worldXMax, 0.33f), centre.y),
                new Vector2(Mathf.Lerp(centre.x, worldXMax, 0.66f), centre.y),
                new Vector2(worldXMax - CellSize, centre.y)
            },
            WidthMeters = new[] { 40f, 40f, 40f, 40f },
            DepthMeters = new[] { 4f, 4f, 4f, 4f }
        };

        private static int CountClassified(LandformField field, HydrologyPlan plan, WorldWaterClass kind)
        {
            var count = 0;
            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                if (plan.WaterClass[i] == kind)
                    count++;
            }

            return count;
        }

        /// <summary>Carved cells of a kind whose bed was actually excavated below their own surface.</summary>
        private static int CountSubmerged(LandformField field, HydrologyPlan plan, WorldWaterClass kind)
        {
            var count = 0;
            var limit = Mathf.Min(plan.WaterClass.Length, field.WorldHeights.Length);
            for (var i = 0; i < limit; i++)
            {
                if (plan.WaterClass[i] != kind)
                    continue;
                if (field.WorldHeights[i] < plan.SurfaceWorldY[i])
                    count++;
            }

            return count;
        }

        private static WorldPlan CreateTinyPlan(int seed)
        {
            var session = WorldMapSession.Create(
                WorldMapSizeTier.Small,
                seed,
                profileVersion: 1,
                originXZ: Vector2.zero,
                tilesPerSide: TilesPerSide,
                tileSizeMeters: TileSizeMeters);
            var width = Mathf.Max(8, Mathf.CeilToInt(session.WorldBoundsXZ.width / CellSize));
            var height = Mathf.Max(8, Mathf.CeilToInt(session.WorldBoundsXZ.height / CellSize));
            return new WorldPlan(
                session,
                session.WorldBoundsXZ.position,
                CellSize,
                width,
                height,
                new Dictionary<string, int> { { WorldSubsystemSeeds.Landforms, seed } },
                fingerprint: 1);
        }

        /// <summary>Minimal authored-water source, so the solve runs the AUTHORED path rather than the invented one.</summary>
        private sealed class StubWaterSource : IWorldWaterSourceProvider
        {
            private readonly List<AuthoredWaterCourse> _courses;

            public StubWaterSource(params AuthoredWaterCourse[] courses) =>
                _courses = new List<AuthoredWaterCourse>(courses);

            public IReadOnlyList<AuthoredWaterCourse> BuildRiverCourses() => _courses;
        }
    }
}
#endif
