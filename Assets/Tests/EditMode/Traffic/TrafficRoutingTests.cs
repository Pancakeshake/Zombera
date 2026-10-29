using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Synthetic-grid coverage for <see cref="TrafficRouting" /> and for directed cars in the pure
    ///     simulation: A* against a reference Dijkstra, unreachable and budget failures, estimate
    ///     monotonicity, and a real kerb arrival with the door side on the left-hand kerb.
    /// </summary>
    [TestFixture]
    public sealed class TrafficRoutingTests
    {
        private const float GridSpacing = 60f;

        private static TrafficLaneGraphSettings LaneSettings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 8f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                MinimumLaneLengthMeters = 0.25f,
                LeftHandTraffic = true,
                RoadClassFilter = TrafficRoadClassFilter.All
            };
        }

        private static RoadPolyline Road(int id, params Vector2[] points)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = RoadClass.Local,
                widthMeters = 8f,
                pointsXZ = new List<Vector2>(points)
            };
        }

        private static TrafficLaneGraph BuildGrid(int columns = 3, int rows = 3)
        {
            var roads = new List<RoadPolyline>();
            var id = 0;
            for (var z = 0; z < rows; z++)
            {
                for (var x = 0; x + 1 < columns; x++)
                {
                    roads.Add(Road(id++,
                        new Vector2(x * GridSpacing, z * GridSpacing),
                        new Vector2((x + 1) * GridSpacing, z * GridSpacing)));
                }
            }

            for (var x = 0; x < columns; x++)
            {
                for (var z = 0; z + 1 < rows; z++)
                {
                    roads.Add(Road(id++,
                        new Vector2(x * GridSpacing, z * GridSpacing),
                        new Vector2(x * GridSpacing, (z + 1) * GridSpacing)));
                }
            }

            return TrafficLaneGraphBuilder.Build(roads, LaneSettings());
        }

        private static TrafficLaneGraph BuildLoop()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(200f, 0f)),
                Road(1, new Vector2(200f, 0f), new Vector2(200f, 200f)),
                Road(2, new Vector2(200f, 200f), new Vector2(0f, 200f)),
                Road(3, new Vector2(0f, 200f), new Vector2(0f, 0f))
            };
            return TrafficLaneGraphBuilder.Build(roads, LaneSettings());
        }

        private static TrafficSimulationSettings DirectedSettings()
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = 4,
                SpawnIntervalSeconds = 0.2f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 120f,
                DespawnSoftRadiusMeters = 400f,
                DespawnHardRadiusMeters = 800f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                MaxDirectedCars = 2,
                DirectedSpawnMinDistanceMeters = 20f,
                DirectedSpawnMaxDistanceMeters = 260f,
                DirectedCandidateCount = 16,
                CurbOffsetMeters = 2.5f,
                LeftHandTraffic = true,
                Motion = new TrafficMotionSettings()
            };
        }

        [Test]
        public void AStarMatchesDijkstraOnASyntheticGrid()
        {
            var graph = BuildGrid();
            Assert.That(graph.LaneCount, Is.GreaterThan(8), "the grid should produce several lanes");

            var pairs = new[]
            {
                (new Vector3(2f, 0f, 2f), new Vector3(GridSpacing * 2f, 0f, GridSpacing * 2f)),
                (new Vector3(0f, 0f, 0f), new Vector3(GridSpacing * 2f, 0f, GridSpacing * 2f)),
                (new Vector3(GridSpacing * 2f, 0f, 0f), new Vector3(0f, 0f, GridSpacing * 2f)),
                (new Vector3(GridSpacing, 0f, GridSpacing * 2f), new Vector3(0f, 0f, GridSpacing))
            };

            var route = new TrafficRoute(graph.LaneCount);
            foreach (var (from, to) in pairs)
            {
                var shortest = ReferenceDijkstra(graph, from, to);
                Assert.That(TrafficRouting.TryFindRoute(graph, from, to, route), Is.True,
                    $"no A* route from {from} to {to}");
                Assert.That(route.LengthMeters, Is.EqualTo(shortest.LengthMeters).Within(0.05f),
                    $"A* length {route.LengthMeters:F3} != Dijkstra {shortest.LengthMeters:F3}");
                Assert.That(route.Count, Is.GreaterThan(0));
            }
        }

        [Test]
        public void UnreachableDestinationReturnsFalseAndMinusOne()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 100f)),
                Road(1, new Vector2(600f, 0f), new Vector2(600f, 100f))
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());

            var route = new TrafficRoute(64);
            Assert.That(TrafficRouting.TryFindRoute(graph, new Vector3(0f, 0f, 50f),
                new Vector3(600f, 0f, 50f), route), Is.False);
            Assert.That(route.IsEmpty, Is.True);
            Assert.That(TrafficRouting.RouteLengthMeters(graph, new Vector3(0f, 0f, 50f),
                new Vector3(600f, 0f, 50f), route), Is.EqualTo(-1f));
        }

        [Test]
        public void NodeBudgetExceededReturnsFalse()
        {
            var graph = BuildGrid();
            var route = new TrafficRoute(graph.LaneCount);
            var from = new Vector3(0f, 0f, 0f);
            var to = new Vector3(GridSpacing * 2f, 0f, GridSpacing * 2f);

            var settings = new TrafficRoutingSettings { MaxExpandedNodes = 1 };
            Assert.That(TrafficRouting.TryFindRoute(graph, from, to, route, settings), Is.False,
                "a route needing more than one expansion must fail on a one-node budget");
            Assert.That(route.IsEmpty, Is.True);

            settings.MaxExpandedNodes = 4096;
            Assert.That(TrafficRouting.TryFindRoute(graph, from, to, route, settings), Is.True);
        }

        [Test]
        public void EstimateIsMonotonicInRouteLength()
        {
            // A single long lane keeps the nearest-lane result unambiguous: the query points are sampled
            // ON the lane, so start and goal are the same directed lane and the route is a direct run.
            var graph = TrafficLaneGraphBuilder.Build(new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 300f))
            }, LaneSettings());

            var laneId = -1;
            var bestLength = 0f;
            for (var i = 0; i < graph.LaneCount; i++)
            {
                if (graph.Lanes[i].Length <= bestLength) continue;
                bestLength = graph.Lanes[i].Length;
                laneId = i;
            }

            Assert.That(laneId, Is.GreaterThanOrEqualTo(0));
            var lane = graph.Lanes[laneId];
            var from = lane.SamplePosition(20f);
            var near = new TrafficRoute(graph.LaneCount);
            var far = new TrafficRoute(graph.LaneCount);

            Assert.That(TrafficRouting.TryFindRoute(graph, from, lane.SamplePosition(120f), near), Is.True);
            Assert.That(TrafficRouting.TryFindRoute(graph, from, lane.SamplePosition(260f), far), Is.True);
            Assert.That(far.LengthMeters, Is.GreaterThan(near.LengthMeters));

            var nearSeconds = TrafficRouting.EstimateTravelSeconds(near, 10f);
            var farSeconds = TrafficRouting.EstimateTravelSeconds(far, 10f);
            Assert.That(farSeconds, Is.GreaterThan(nearSeconds),
                $"estimate must grow with length ({nearSeconds:F2}s vs {farSeconds:F2}s)");
        }

        [Test]
        public void DirectedCarArrivesAtTheLeftKerbAndParks()
        {
            var graph = BuildLoop();
            var settings = DirectedSettings();
            var simulation = new TrafficSimulation(graph, LoopRoads(), settings, 17)
            {
                DesiredCount = 0
            };

            var focus = new Vector3(2f, 0f, 2f);
            simulation.Step(1f / 30f, focus, false, Vector3.zero, 0f);
            var destination = new Vector3(100f, 0f, 200f);
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, destination, 2f);
            Assert.That(carId, Is.GreaterThan(0), "the loop should offer a spawn lane with a route");

            var arrived = false;
            TrafficArrivalEvent arrival = default;
            for (var tick = 0; tick < 6000 && !arrived; tick++)
            {
                simulation.Step(1f / 30f, focus, false, Vector3.zero, 0f);
                if (simulation.ArrivedThisStep.Count == 0) continue;
                arrival = simulation.ArrivedThisStep[0];
                arrived = true;
            }

            Assert.That(arrived, Is.True, "directed car did not arrive within 200 simulated seconds");
            Assert.That(arrival.CarId, Is.EqualTo(carId));

            TrafficSimCar car = null;
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                if (simulation.Cars[i].Id == carId) car = simulation.Cars[i];
            }

            Assert.That(car, Is.Not.Null);
            Assert.That(car.IsParked, Is.True);
            Assert.That(car.Kinematics.Speed, Is.EqualTo(0f).Within(0.0001f));

            // The park point is the destination projection clamped clear of the corner, not the lane end.
            var lane = graph.Lanes[car.Kinematics.LaneId];
            var park = lane.SamplePosition(car.Kinematics.DistanceAlong);
            var tangent = lane.SampleTangent(car.Kinematics.DistanceAlong);
            var right = Vector3.Cross(Vector3.up, tangent).normalized;
            Assert.That(Vector3.Dot(arrival.DoorSide, right), Is.LessThan(-0.5f),
                "left-hand traffic must park with the door side on the driver's left");
            Assert.That(car.Kinematics.DistanceAlong, Is.GreaterThanOrEqualTo(
                settings.JunctionClearanceMeters - 0.01f));
            Assert.That(lane.Length - car.Kinematics.DistanceAlong, Is.GreaterThanOrEqualTo(
                settings.JunctionClearanceMeters - 0.01f));

            var offset = arrival.CurbPoint - park;
            Assert.That(offset.magnitude, Is.EqualTo(settings.CurbOffsetMeters).Within(0.05f));
            Assert.That(Vector3.Dot(offset.normalized, arrival.DoorSide), Is.GreaterThan(0.9f));

            // Release returns the car to ambient traffic instead of leaving it parked forever.
            Assert.That(simulation.ReleaseDirectedCar(carId), Is.True);
            Assert.That(car.IsDirected, Is.False);
            Assert.That(car.IsParked, Is.False);
            Assert.That(simulation.ReleaseDirectedCar(carId), Is.False);
        }

        [Test]
        public void DirectedCapRefusesTheExtraRequest()
        {
            var graph = BuildLoop();
            var settings = DirectedSettings();
            settings.MaxDirectedCars = 1;
            var simulation = new TrafficSimulation(graph, LoopRoads(), settings, 23)
            {
                DesiredCount = 0
            };
            var focus = new Vector3(2f, 0f, 2f);
            simulation.Step(1f / 30f, focus, false, Vector3.zero, 0f);

            var first = simulation.RequestDirectedCar(VehicleKind.Police, new Vector3(100f, 0f, 200f), 1f);
            var second = simulation.RequestDirectedCar(VehicleKind.ArmedResponse,
                new Vector3(0f, 0f, 100f), 2f);
            Assert.That(first, Is.GreaterThan(0));
            Assert.That(second, Is.EqualTo(-1));
        }

        private static List<RoadPolyline> LoopRoads()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(200f, 0f)),
                Road(1, new Vector2(200f, 0f), new Vector2(200f, 200f)),
                Road(2, new Vector2(200f, 200f), new Vector2(0f, 200f)),
                Road(3, new Vector2(0f, 200f), new Vector2(0f, 0f))
            };
        }

        private readonly struct ReferenceRoute
        {
            public ReferenceRoute(float length, int laneCount)
            {
                LengthMeters = length;
                LaneCount = laneCount;
            }

            public float LengthMeters { get; }
            public int LaneCount { get; }
        }

        /// <summary>
        ///     Independent Dijkstra over the same lane graph and cost model. Used as the oracle for A*; the
        ///     test fails with both numbers so a cost-model disagreement is visible.
        /// </summary>
        private static ReferenceRoute ReferenceDijkstra(TrafficLaneGraph graph, Vector3 from, Vector3 to)
        {
            Assert.That(graph.TryGetNearestLane(from, out var startLane, out var startAlong), Is.True);
            Assert.That(graph.TryGetNearestLane(to, out var goalLane, out var goalAlong), Is.True);
            if (startLane == goalLane)
                return new ReferenceRoute(goalAlong - startAlong, 1);

            var distance = new float[graph.LaneCount];
            var previous = new int[graph.LaneCount];
            var entry = new float[graph.LaneCount];
            var closed = new bool[graph.LaneCount];
            for (var i = 0; i < graph.LaneCount; i++)
            {
                distance[i] = float.PositiveInfinity;
                previous[i] = -1;
            }

            distance[startLane] = 0f;
            entry[startLane] = startAlong;
            for (var iteration = 0; iteration < graph.LaneCount; iteration++)
            {
                var current = -1;
                var best = float.PositiveInfinity;
                for (var i = 0; i < graph.LaneCount; i++)
                {
                    if (closed[i] || distance[i] >= best) continue;
                    best = distance[i];
                    current = i;
                }

                if (current < 0) break;
                closed[current] = true;
                if (current == goalLane) break;

                var lane = graph.Lanes[current];
                var remaining = lane.Length - entry[current];
                var successors = lane.Successors;
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = successors[i].LaneId;
                    if (closed[next]) continue;
                    var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, current, next);
                    if (gap > 1.5f) continue;
                    var candidate = distance[current] + remaining + gap;
                    if (candidate >= distance[next]) continue;
                    distance[next] = candidate;
                    previous[next] = current;
                    entry[next] = 0f;
                }
            }

            Assert.That(float.IsPositiveInfinity(distance[goalLane]), Is.False, "reference Dijkstra found no route");
            var lanes = 1;
            var cursor = goalLane;
            var guard = 0;
            while (cursor != startLane && guard++ <= graph.LaneCount)
            {
                cursor = previous[cursor];
                if (cursor < 0) break;
                lanes++;
            }

            return new ReferenceRoute(distance[goalLane] + goalAlong, lanes);
        }
    }
}
