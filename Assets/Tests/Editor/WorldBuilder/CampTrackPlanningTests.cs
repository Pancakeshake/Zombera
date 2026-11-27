#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class CampTrackPlanningTests
    {
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void PlanningWithNoLandmarksAddsOneSeededDrySpurAndWeldsItsJunction(bool waterNorth, bool noBuildNorth)
        {
            var settings = ScriptableObject.CreateInstance<RoadNetworkSettings>();
            var profile = ScriptableObject.CreateInstance<WorldGenerationProfile>();
            try
            {
                typeof(WorldGenerationProfile).GetField("roadNetworkSettings", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(profile, settings);
                var world = new WorldMapSession(new WorldMapSessionArgs { Seed = 42 });
                var network = new RoadNetworkRuntime(world.Seed);
                var mainRoad = new RoadPolyline
                {
                    id = 200025,
                    roadClass = RoadClass.Highway,
                    isRegionalConnector = true,
                    widthMeters = 8f,
                    pointsXZ = new List<Vector2> { new(500f, 500f), new(1000f, 500f), new(1500f, 500f) }
                };
                network.AddRoad(mainRoad);
                var city = new WorldCitySite { CenterXZ = new Vector2(-500f, -500f) };
                var sites = new WorldSitePlan(new[] { city }, (WorldCitySite[])null);
                var terrain = new TestField(waterNorth, noBuildNorth);
                var planner = new WorldRoadPlanner();
                planner.Plan(world, sites, profile, terrain, network);
                var track = network.Roads.Single(road => road.isDirtTrack);
                var start = track.pointsXZ[0];
                var end = track.pointsXZ[^1];
                Assert.AreEqual(500f, start.y, 0.01f);
                Assert.That(Vector2.Distance(start, end), Is.GreaterThan(100f));
                Assert.AreEqual(settings.DirtTrackWidthMeters, track.widthMeters, 0.01f);
                if (waterNorth || noBuildNorth)
                    Assert.That(track.pointsXZ.All(point => point.y <= 510f), Is.True);

                planner.Plan(world, sites, profile, terrain, network);
                var rerun = network.Roads.Single(road => road.isDirtTrack);
                Assert.AreEqual(track.id, rerun.id);
                Assert.That(rerun.pointsXZ, Is.EqualTo(track.pointsXZ));
                Assert.AreEqual(200025, network.Roads[0].id);
                Assert.AreEqual(3, mainRoad.pointsXZ.Count);

                var junction = JunctionRegistry.Detect(network.Roads).Single(result => result.PositionXZ == start);
                Assert.AreEqual(JunctionKind.T, junction.Kind);
                Assert.IsTrue(junction.HasTerminalJoin);
                Assert.IsTrue(junction.Arms.Any(arm => arm.IsValid && network.Roads[arm.RoadIndex] == rerun));
                Assert.That(RoadJunctionPlan.Build(network.Roads, settings).Fills.Any(fill => fill.CentreXZ == start), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(settings);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void LargeWorldAddsSeparatedCampSpursInBothServedAreas()
        {
            var settings = ScriptableObject.CreateInstance<RoadNetworkSettings>();
            var profile = ScriptableObject.CreateInstance<WorldGenerationProfile>();
            try
            {
                typeof(WorldGenerationProfile).GetField("roadNetworkSettings", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(profile, settings);
                var world = new WorldMapSession(new WorldMapSessionArgs
                {
                    Seed = 42, WorldBoundsXZ = new Rect(0f, 0f, 12000f, 12000f)
                });
                var network = new RoadNetworkRuntime(world.Seed);
                network.AddRoad(CampCarrier(200025, 1500f));
                network.AddRoad(CampCarrier(200026, 8500f));
                var sites = new WorldSitePlan(new[] { new Vector2(10500f, 4500f) });
                var terrain = new TestField(false, false);
                var planner = new WorldRoadPlanner();
                planner.Plan(world, sites, profile, terrain, network);

                var tracks = network.Roads.Where(road => road.isDirtTrack).ToArray();
                Assert.That(tracks.Length, Is.InRange(8, 12));
                Assert.That(tracks.Select(track => track.id).Distinct().Count(), Is.EqualTo(tracks.Length));
                Assert.That(tracks.All(track => track.pointsXZ[0].y == 1500f || track.pointsXZ[0].y == 8500f), Is.True);
                Assert.That(tracks.Any(track => track.pointsXZ[0].y == 1500f), Is.True);
                Assert.That(tracks.Any(track => track.pointsXZ[0].y == 8500f), Is.True);
                AssertCampSpacing(tracks);

                planner.Plan(world, sites, profile, terrain, network);
                var repeated = network.Roads.Where(road => road.isDirtTrack).ToArray();
                Assert.That(repeated.Select(track => track.id), Is.EqualTo(tracks.Select(track => track.id)));
                for (var i = 0; i < tracks.Length; i++)
                    Assert.That(repeated[i].pointsXZ, Is.EqualTo(tracks[i].pointsXZ));
            }
            finally
            {
                Object.DestroyImmediate(settings);
                Object.DestroyImmediate(profile);
            }
        }

        private static RoadPolyline CampCarrier(int id, float z) => new()
        {
            id = id, roadClass = RoadClass.Highway, isRegionalConnector = true, widthMeters = 8f,
            pointsXZ = new List<Vector2> { new(1000f, z), new(4000f, z), new(7000f, z), new(10000f, z) }
        };

        private static void AssertCampSpacing(IReadOnlyList<RoadPolyline> tracks)
        {
            for (var i = 0; i < tracks.Count; i++)
            for (var j = i + 1; j < tracks.Count; j++)
                Assert.That(Vector2.Distance(tracks[i].pointsXZ[0], tracks[j].pointsXZ[0]),
                    Is.GreaterThanOrEqualTo(1100f));
        }

        private sealed class TestField : IWorldTerrainQuery
        {
            private readonly bool _waterNorth;
            private readonly bool _noBuildNorth;

            public TestField(bool waterNorth, bool noBuildNorth)
            {
                _waterNorth = waterNorth;
                _noBuildNorth = noBuildNorth;
            }

            public bool TrySample(Vector2 point, out WorldTerrainSample sample) { sample = default; return true; }
            public bool TrySampleHeight(Vector2 point, out float height) { height = 20f; return true; }
            public bool TrySampleNormal(Vector2 point, out Vector3 normal) { normal = Vector3.up; return true; }
            public bool TrySampleSlope(Vector2 point, out float degrees) { degrees = 0f; return true; }
            public bool TrySampleBiome(Vector2 point, out WorldBiomeSample sample) { sample = default; return false; }
            public bool TrySampleWater(Vector2 point, out WorldWaterSample sample)
            {
                sample = _waterNorth && point.y > 510f ? new WorldWaterSample(WorldWaterClass.River, 21f, 1f, 0f) : default;
                return true;
            }
            public float SampleBuildability(Vector2 point) => 1f;
            public float SampleNoBuildMask(Vector2 point) => _noBuildNorth && point.y > 510f ? 1f : 0f;

            public bool TryBuildCostField(Rect bounds, WorldCostFieldOptions options, out IWorldCostField field)
            {
                var width = Mathf.CeilToInt(bounds.width / options.CellSizeMeters);
                var depth = Mathf.CeilToInt(bounds.height / options.CellSizeMeters);
                var count = width * depth;
                var water = new float[count];
                var noBuild = new float[count];
                for (var z = 0; z < depth; z++)
                {
                    var sampleZ = bounds.yMin + (z + 0.5f) * options.CellSizeMeters;
                    if (sampleZ > 510f && _waterNorth)
                        System.Array.Fill(water, 1f, z * width, width);
                    if (sampleZ > 510f && _noBuildNorth)
                        System.Array.Fill(noBuild, 1f, z * width, width);
                }
                field = new WorldCostField(bounds, options.CellSizeMeters, width, depth,
                    Enumerable.Repeat(20f, count).ToArray(), new float[count],
                    Enumerable.Repeat(1f, count).ToArray(), noBuild, water,
                    Enumerable.Repeat(1f, count).ToArray(), Enumerable.Repeat(true, count).ToArray(), options);
                return true;
            }
        }
    }
}
#endif
