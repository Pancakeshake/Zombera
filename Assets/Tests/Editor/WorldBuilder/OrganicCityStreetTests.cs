using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class OrganicCityStreetTests
    {
        [TestCase(1, 300f)]
        [TestCase(7, 760f)]
        [TestCase(42, 50f)]
        public void OrganicLayout_IsConnectedAndSeeded(int seed, float radius)
        {
            var layout = new CityMathRoadLayout
            {
                UseOrganicStreetLayout = true,
                centerXZ = new Vector2(1550f, -1320f),
                randomizeCityExtents = false,
                cityRadiusMeters = radius
            };
            var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
            var repeat = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
            var other = CityMathRoadLayoutGenerator.Generate(layout, null, seed + 1).Roads;

            Assert.That(roads, Is.Not.Empty);
            Assert.That(roads.All(road => road.roadClass == RoadClass.Local && road.widthMeters == 6f), Is.True);
            Assert.That(repeat.SelectMany(road => road.pointsXZ), Is.EqualTo(roads.SelectMany(road => road.pointsXZ)));
            Assert.That(other.SelectMany(road => road.pointsXZ), Is.Not.EqualTo(roads.SelectMany(road => road.pointsXZ)));
            Assert.That(JunctionRegistry.Detect(roads).Any(junction => junction.Kind == JunctionKind.X), Is.True);
            if (radius >= 300f)
                Assert.That(JunctionRegistry.Detect(roads).Any(junction => junction.Kind == JunctionKind.T), Is.True);
            AssertConnected(roads);
        }

        [Test]
        public void OrganicLayout_UsesStreetEndpointsForAllFourHighwayApproaches()
        {
            var center = new Vector2(500f, -300f);
            var layout = CityRegionSiteLayoutUtility.ApplySiteToLayout(
                new CityMathRoadLayout { UseOrganicStreetLayout = true },
                new CityHubSite { centerXZ = center, halfWidthMeters = 700f, halfDepthMeters = 450f });
            var resolved = layout.Resolve(42);
            var roads = CityMathRoadLayoutGenerator.Generate(layout, null, resolved.Seed).Roads;
            Assert.That(resolved.HalfDepthMeters, Is.EqualTo(450f));
            foreach (var direction in new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down })
            {
                Assert.That(CityMathRoadLayoutGenerator.TryResolveOrganicHighwayAnchor(layout, resolved,
                    center + direction, out var anchor, out var outward), Is.True);
                Assert.That(outward, Is.EqualTo(direction));
                Assert.That(roads.Any(road => road.pointsXZ[^1].Equals(anchor) &&
                    Vector2.Dot((anchor - road.pointsXZ[0]).normalized, outward) > 0.999f), Is.True);
            }
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void OrganicCityRiver_PassesOnlySelectedBridgesAndKeepsParcelsDry(int seed)
        {
            var layout = new CityMathRoadLayout
            {
                UseOrganicStreetLayout = true, randomizeCityExtents = false, cityRadiusMeters = 760f,
                blockSpacingMinMeters = 72f, blockSpacingMaxMeters = 120f
            };
            const float riverZ = 110f;
            var feature = new InlandWaterFootprintPlan.Feature { Kind = InlandWaterFootprintPlan.FeatureKind.River };
            foreach (var x in new[] { -1200f, -500f, 0f, 500f, 1200f })
                feature.Points.Add(new InlandWaterFootprintPlan.Point
                {
                    CenterXZ = new Vector2(x, riverZ), TargetWetHalfWidthMeters = 18f
                });
            var footprint = new InlandWaterFootprintPlan();
            var features = (List<InlandWaterFootprintPlan.Feature>)footprint.Features;
            features.Add(feature);

            var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed, footprint).Roads;
            var bridges = roads.Where(road => road.isOrganicRiverBridge).ToArray();
            Assert.That(bridges.Length, Is.InRange(1, 2));
            Assert.That(roads.Where(road => !road.isOrganicRiverBridge).Any(road =>
                road.pointsXZ.Any(p => Mathf.Abs(p.y - riverZ) < 17.9f) ||
                road.pointsXZ.Zip(road.pointsXZ.Skip(1), (a, b) => (a.y - riverZ) * (b.y - riverZ))
                    .Any(product => product < 0f)), Is.False);

            var parcels = CityMathBlockLayoutGenerator.Generate(layout, null, seed, null, footprint);
            Assert.That(parcels, Is.Not.Empty);
            Assert.That(parcels.All(parcel => parcel.outlineXZ.All(p => p.y > riverZ + 17.9f) ||
                                              parcel.outlineXZ.All(p => p.y < riverZ - 17.9f)), Is.True);
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void OrganicCityCoast_ConnectsDryDocksAndClipsSeaEdge(int seed)
        {
            var layout = new CityMathRoadLayout
            {
                UseOrganicStreetLayout = true, randomizeCityExtents = false, cityRadiusMeters = 760f,
                blockSpacingMinMeters = 72f, blockSpacingMaxMeters = 120f
            };
            const int coastColumn = 89;
            var plan = new HydrologyPlan(168, 168, 15f, new Vector2(-900f, -1260f));
            var coastX = plan.OriginXZ.x + coastColumn * plan.CellSizeMeters;
            for (var z = 0; z < plan.Height; z++)
            for (var x = coastColumn; x < plan.Width; x++)
                plan.WaterClass[plan.Index(x, z)] = WorldWaterClass.Ocean;
            var footprint = new InlandWaterFootprintPlan();
            typeof(InlandWaterFootprintPlan).GetProperty(nameof(InlandWaterFootprintPlan.SourcePlan))
                .SetValue(footprint, plan);

            var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed, footprint).Roads;
            var dryLocalRoads = roads.Where(road => road.roadClass == RoadClass.Local).ToArray();
            var access = dryLocalRoads.Where(road => road.isOrganicHarborAccess).ToArray();
            Assert.That(access, Is.Not.Empty);
            var cityEndpoints = dryLocalRoads.Where(road => !road.isOrganicHarborAccess)
                .SelectMany(road => new[] { road.pointsXZ[0], road.pointsXZ[^1] }).ToHashSet();
            Assert.That(access.Any(road => cityEndpoints.Contains(road.pointsXZ[0]) ||
                cityEndpoints.Contains(road.pointsXZ[^1])), Is.True);
            Assert.That(dryLocalRoads.All(road => road.pointsXZ.All(point => point.x + road.widthMeters * 0.5f < coastX) &&
                road.pointsXZ[^1].x + road.turnaroundRadiusMeters < coastX), Is.True);

            var blocks = CityMathBlockLayoutGenerator.Generate(layout, null, seed, null, footprint);
            Assert.That(blocks.Any(block => block.clusterName == CityNamedArea.HarborClusterName &&
                block.districtType == CityDistrictType.Industrial), Is.True);
            Assert.That(blocks.All(block => block.outlineXZ.All(point => point.x < coastX)), Is.True);
            var organicInterior = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
            Assert.That(organicInterior.Any(road => road.pointsXZ.Any(point => point.x > coastX)), Is.True);
        }

        [Test]
        public void OrganicCityCoast_KeepsFrontageOnBothSidesOfInlet()
        {
            var coast = new HydrologyPlan(10, 8, 15f, Vector2.zero);
            for (var z = 0; z < coast.Height; z++)
            {
                coast.WaterClass[coast.Index(4, z)] = WorldWaterClass.Ocean;
                coast.WaterClass[coast.Index(5, z)] = WorldWaterClass.Ocean;
            }

            var owner = typeof(CityMathRoadLayoutGenerator);
            var clip = owner.GetMethod("ClipOrganicCoastBlock", BindingFlags.Static | BindingFlags.NonPublic);
            var blockType = owner.GetNestedType("OrganicStreetBlock", BindingFlags.NonPublic);
            var constructor = blockType.GetConstructor(new[] { typeof(int), typeof(int), typeof(List<Vector2>) });
            var west = ClipShoreBlock(32f, 82f);
            var east = ClipShoreBlock(70f, 124f);
            Assert.That(west.All(point => point.x < 57f), Is.True);
            Assert.That(east.All(point => point.x > 93f), Is.True);

            List<Vector2> ClipShoreBlock(float left, float right)
            {
                var outline = new List<Vector2> { new(left, 30f), new(right, 30f), new(right, 60f), new(left, 60f) };
                var block = constructor.Invoke(new object[] { 0, 0, outline });
                var clipped = clip.Invoke(null, new[] { block, coast, (object)3f });
                Assert.That(clipped, Is.Not.Null);
                Assert.That(blockType.GetProperty("OpenEdges").GetValue(clipped), Is.Not.Empty);
                return (List<Vector2>)blockType.GetProperty("Outline").GetValue(clipped);
            }
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void LargeCities_CanConnectHighwaysAtAdditionalDeadEnds(int seed)
        {
            var layout = new CityMathRoadLayout
            {
                UseOrganicStreetLayout = true,
                randomizeCityExtents = false,
                cityRadiusMeters = 2080f,
                blockSpacingMinMeters = 100f,
                blockSpacingMaxMeters = 150f,
                generateHighwayExits = true,
                highwayExitCount = 4
            };
            var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
            var highways = roads.Where(road => road.roadClass == RoadClass.Highway).ToArray();
            Assert.That(highways.Length, Is.EqualTo(4));
            var fixedEnds = new HashSet<Vector2>();
            foreach (var direction in new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down })
            {
                CityMathRoadLayoutGenerator.TryResolveOrganicHighwayAnchor(layout, layout.Resolve(seed),
                    layout.centerXZ + direction, out var fixedEnd, out _);
                fixedEnds.Add(fixedEnd);
            }
            Assert.That(highways.Any(road => !fixedEnds.Contains(road.pointsXZ[0])), Is.True);
            foreach (var highway in highways)
            {
                var start = highway.pointsXZ[0];
                Assert.That(roads.Count(road => road.roadClass == RoadClass.Local &&
                    (road.pointsXZ[0].Equals(start) || road.pointsXZ[^1].Equals(start))), Is.EqualTo(1));
                Assert.That(roads.Any(road => road.turnaroundRadiusMeters > 0f && road.pointsXZ[^1].Equals(start)), Is.False);
            }
        }

        [TestCase(760f, 660f)]
        [TestCase(950f, 240f)]
        [TestCase(240f, 950f)]
        [TestCase(1920f, 1680f)]
        public void OrganicNeighborhoods_HaveObliqueCrossStreetsAndNoUnsplitCrossings(float width, float depth)
        {
            var layout = CityRegionSiteLayoutUtility.ApplySiteToLayout(
                new CityMathRoadLayout { UseOrganicStreetLayout = true },
                new CityHubSite { halfWidthMeters = width, halfDepthMeters = depth });
            for (var seed = 1; seed <= 24; seed++)
            {
                var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
                Assert.That(roads.Count(road =>
                {
                    var delta = road.pointsXZ[^1] - road.pointsXZ[0];
                    return Mathf.Abs(delta.y) > 0.5f && Mathf.Abs(delta.x) > 4f * Mathf.Abs(delta.y);
                }), Is.GreaterThan(2), $"seed {seed}");
                AssertNoUnsplitCrossings(roads, seed);
                AssertJunctionArms(roads, seed);
            }
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void DoubledCity_DevelopsMoreBlocksAndCollectorConnections(int seed)
        {
            var template = new CityMathRoadLayout
            {
                UseOrganicStreetLayout = true,
                blockSpacingMinMeters = 100f, blockSpacingMaxMeters = 150f
            };
            var normal = CityRegionSiteLayoutUtility.ApplySiteToLayout(template,
                new CityHubSite { halfWidthMeters = 960f, halfDepthMeters = 840f });
            var doubled = CityRegionSiteLayoutUtility.ApplySiteToLayout(template,
                new CityHubSite { halfWidthMeters = 1920f, halfDepthMeters = 1680f });
            var roads = CityMathRoadLayoutGenerator.Generate(doubled, null, seed).Roads;
            var blocks = CityMathBlockLayoutGenerator.Generate(doubled, null, seed);
            Assert.That(blocks.Count, Is.GreaterThan(CityMathBlockLayoutGenerator.Generate(normal, null, seed).Count * 2));
            Assert.That(roads.Count(road => road.pointsXZ.Count > 4), Is.GreaterThanOrEqualTo(3));
            Assert.That(roads.Any(road => road.roadClass == RoadClass.Arterial), Is.False);
            Assert.That(blocks.Count(IsSquareBlock), Is.GreaterThanOrEqualTo(4));
            AssertConnected(roads);
        }

        private static bool IsSquareBlock(CityNamedArea block)
        {
            var bounds = block.boundsXZ;
            return bounds.width > 30f && Mathf.Abs(bounds.width - bounds.height) < 0.05f &&
                   block.outlineXZ.Length == 4 && block.outlineXZ.All(point =>
                       (Mathf.Abs(point.x - bounds.xMin) < 0.05f || Mathf.Abs(point.x - bounds.xMax) < 0.05f) &&
                       (Mathf.Abs(point.y - bounds.yMin) < 0.05f || Mathf.Abs(point.y - bounds.yMax) < 0.05f));
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void LargerCity_ReservesResidentialBlocksAlongCurvesAndTurnarounds(int seed)
        {
            var layout = CityRegionSiteLayoutUtility.ApplySiteToLayout(
                new CityMathRoadLayout { UseOrganicStreetLayout = true, blockSpacingMinMeters = 100f, blockSpacingMaxMeters = 150f },
                new CityHubSite { halfWidthMeters = 2080f, halfDepthMeters = 1840f, generateHighwayExits = false });
            var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
            var blocks = CityMathBlockLayoutGenerator.Generate(layout, null, seed);
            var curves = blocks.Where(block => block.gridZ == 101).ToArray();
            var bulbs = blocks.Where(block => block.gridZ == 102).ToArray();
            var edges = blocks.Where(block => block.gridZ == 105).ToArray();

            Assert.That(curves.Length, Is.GreaterThan(0));
            Assert.That(bulbs.Length, Is.GreaterThan(0));
            Assert.That(HasSharedParcelBoundary(edges.Where(block => block.centerXZ.y > 0f).ToArray()), Is.True);
            Assert.That(HasSharedParcelBoundary(edges.Where(block => block.centerXZ.y < 0f).ToArray()), Is.True);
            Assert.That(curves.Concat(bulbs).All(block =>
                block.districtType == CityDistrictType.Residential && block.areaSquareMeters > 400f), Is.True);
            Assert.That(HasSharedParcelBoundary(curves), Is.True, $"collector parcels in seed {seed}");
            Assert.That(HasSharedParcelBoundary(bulbs), Is.True, $"turnaround parcels in seed {seed}");
            AssertConnected(roads);
            AssertNoUnsplitCrossings(roads, seed);
        }

        private static bool HasSharedParcelBoundary(IReadOnlyList<CityNamedArea> blocks)
        {
            var edges = new HashSet<(Vector2 Start, Vector2 End)>();
            foreach (var block in blocks)
            {
                var outline = block.outlineXZ;
                for (var i = 0; i < outline.Length; i++)
                {
                    var start = outline[i];
                    var end = outline[(i + 1) % outline.Length];
                    if (edges.Contains((end, start)))
                        return true;

                    edges.Add((start, end));
                }
            }
            return false;
        }

        [Test]
        public void LargeCitySeeds_VaryStreetTopologyAndAddCurvesAndTurnarounds()
        {
            var layout = new CityMathRoadLayout
            {
                UseOrganicStreetLayout = true, randomizeCityExtents = false, cityRadiusMeters = 760f
            };
            var topologies = new HashSet<(int Roads, int T, int X)>();
            for (var seed = 1; seed <= 8; seed++)
            {
                var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
                var junctions = JunctionRegistry.Detect(roads);
                topologies.Add((roads.Count, junctions.Count(j => j.Kind == JunctionKind.T),
                    junctions.Count(j => j.Kind == JunctionKind.X)));
                Assert.That(roads.Any(road => road.pointsXZ.Count > 4), Is.True, $"seed {seed}");
                AssertCulDeSacs(roads, seed);
                AssertConnected(roads);
            }

            Assert.That(topologies.Count, Is.GreaterThanOrEqualTo(5));
        }

        private static void AssertCulDeSacs(IReadOnlyList<RoadPolyline> roads, int seed)
        {
            var turnarounds = roads.Where(road => road.turnaroundRadiusMeters > 0f).ToArray();
            Assert.That(turnarounds.Length, Is.InRange(1, 3), $"seed {seed}");
            var fills = RoadJunctionPlan.Build(roads, null).Fills;
            foreach (var road in turnarounds)
            {
                var end = road.pointsXZ[^1];
                Assert.That(roads.Count(other => other.pointsXZ[0].Equals(end) || other.pointsXZ[^1].Equals(end)),
                    Is.EqualTo(1), $"seed {seed}, road {road.id}");
                Assert.That(fills.Any(fill => fill.CentreXZ.Equals(end)), Is.True, $"seed {seed}, road {road.id}");
            }
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        public void LargerCities_DevelopLotsAlongOutlyingStreets(int seed)
        {
            var layout = CityRegionSiteLayoutUtility.ApplySiteToLayout(
                new CityMathRoadLayout { UseOrganicStreetLayout = true },
                new CityHubSite { halfWidthMeters = 960f, halfDepthMeters = 840f });
            var roads = CityMathRoadLayoutGenerator.Generate(layout, null, seed).Roads;
            var districts = CityMathBlockLayoutGenerator.Generate(layout, null, seed);
            var outskirts = districts.Where(block => block.gridZ == 100).ToArray();
            Assert.That(outskirts.Length, Is.GreaterThanOrEqualTo(3));
            foreach (var block in outskirts)
            {
                Assert.That(block.areaSquareMeters, Is.GreaterThan(600f));
                Assert.That(roads.Any(road =>
                {
                    var a = road.pointsXZ[0];
                    var b = road.pointsXZ[^1];
                    var line = b - a;
                    var t = Vector2.Dot(block.centerXZ - a, line) / line.sqrMagnitude;
                    return t >= 0f && t <= 1f &&
                           Vector2.Distance(block.centerXZ, a + line * t) < 20f;
                }), Is.True);
            }
            AssertConnected(roads);
            AssertNoUnsplitCrossings(roads, seed);
        }

        private static void AssertJunctionArms(IReadOnlyList<RoadPolyline> roads, int seed)
        {
            var junctions = JunctionRegistry.Detect(roads);
            foreach (var junction in junctions)
            {
                if (junction.Kind == JunctionKind.Corner)
                    continue;

                Assert.That(junction.Arms.Select(arm => arm.RoadIndex).Distinct().Count(),
                    Is.EqualTo(junction.OutwardDirs.Length), $"seed {seed}, junction {junction.PositionXZ}");
            }
        }

        private static void AssertNoUnsplitCrossings(IReadOnlyList<RoadPolyline> roads, int seed)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                for (var j = i + 1; j < roads.Count; j++)
                    AssertRoadsDoNotCross(roads[i], roads[j], seed);
            }
        }

        private static void AssertRoadsDoNotCross(RoadPolyline first, RoadPolyline second, int seed)
        {
            for (var i = 1; i < first.pointsXZ.Count; i++)
            for (var j = 1; j < second.pointsXZ.Count; j++)
                if (CrossWithoutSharedEndpoint(first.pointsXZ[i - 1], second.pointsXZ[j - 1],
                        first.pointsXZ[i], second.pointsXZ[j]))
                    Assert.Fail($"seed {seed}, road IDs {first.id} and {second.id}: " +
                        $"{first.pointsXZ[i - 1].ToString("F6")} -> {first.pointsXZ[i].ToString("F6")}, " +
                        $"{second.pointsXZ[j - 1].ToString("F6")} -> {second.pointsXZ[j].ToString("F6")}");
        }

        private static bool CrossWithoutSharedEndpoint(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            if (a.Equals(b) || a.Equals(d) || c.Equals(b) || c.Equals(d))
                return false;

            var first = c - a;
            var second = d - b;
            var denominator = Cross(first, second);
            if (Mathf.Abs(denominator) < first.magnitude * second.magnitude * 0.00001f)
                return false;

            var t = Cross(b - a, d - b) / denominator;
            var u = Cross(b - a, c - a) / denominator;
            return t >= -0.00001f && t <= 1.00001f && u >= -0.00001f && u <= 1.00001f;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static void AssertConnected(IReadOnlyList<RoadPolyline> roads)
        {
            var reachable = new HashSet<Vector2> { roads[0].pointsXZ[0] };
            var count = 0;
            while (reachable.Count != count)
            {
                count = reachable.Count;
                foreach (var road in roads)
                {
                    if (!reachable.Contains(road.pointsXZ[0]) && !reachable.Contains(road.pointsXZ[^1]))
                        continue;
                    reachable.Add(road.pointsXZ[0]);
                    reachable.Add(road.pointsXZ[^1]);
                }
            }
            Assert.That(roads.All(road =>
                reachable.Contains(road.pointsXZ[0]) && reachable.Contains(road.pointsXZ[^1])), Is.True);
        }
    }
}
