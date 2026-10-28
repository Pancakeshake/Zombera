using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The shared road source's pure half: the wait-reason table and the gameplay-graph → polyline
    ///     conversion. Both are scene-free, so a session's silent give-up path is pinned by assertions.
    /// </summary>
    [TestFixture]
    public sealed class CityRoadSourceTests
    {
        private static CityRoadWaitReason Decide(
            bool hasGameState = true,
            bool isPlaying = true,
            bool hasBuilder = true,
            bool hasBuilderPolylines = true,
            bool hasRoadService = true,
            bool graphHasSegments = true,
            bool graphConverted = true) =>
            CityRoadReadiness.Decide(
                hasGameState,
                isPlaying,
                hasBuilder,
                hasBuilderPolylines,
                hasRoadService,
                graphHasSegments,
                graphConverted);

        [Test]
        public void NoGameManager_WaitsForGameState()
        {
            Assert.AreEqual(CityRoadWaitReason.NoGameState, Decide(hasGameState: false));
        }

        [Test]
        public void LoadedButNotPlaying_WaitsForPlaying()
        {
            Assert.AreEqual(CityRoadWaitReason.NotPlaying, Decide(isPlaying: false));
        }

        [Test]
        public void BuilderPolylines_AreReadyEvenWithoutTheRoadService()
        {
            Assert.AreEqual(CityRoadWaitReason.Ready,
                Decide(hasRoadService: false, graphHasSegments: false, graphConverted: false));
        }

        [Test]
        public void ConvertedGameplayGraph_IsReadyWithoutABuilder()
        {
            Assert.AreEqual(CityRoadWaitReason.Ready,
                Decide(hasBuilder: false, hasBuilderPolylines: false, graphHasSegments: true, graphConverted: true));
        }

        [Test]
        public void NothingFound_NamesTheMissingBuilderFirst()
        {
            Assert.AreEqual(CityRoadWaitReason.NoBuilder,
                Decide(hasBuilder: false, hasBuilderPolylines: false, hasRoadService: false,
                    graphHasSegments: false, graphConverted: false));
        }

        [Test]
        public void BuilderWithoutPolylines_NamesTheMissingRoadService()
        {
            Assert.AreEqual(CityRoadWaitReason.NoRoadService,
                Decide(hasBuilderPolylines: false, hasRoadService: false, graphHasSegments: false,
                    graphConverted: false));
        }

        [Test]
        public void ServiceWithAnEmptyGraph_ReportsRoadGraphEmpty()
        {
            Assert.AreEqual(CityRoadWaitReason.RoadGraphEmpty,
                Decide(hasBuilderPolylines: false, graphHasSegments: false, graphConverted: false));
        }

        [Test]
        public void GraphWhoseSegmentsCannotConvert_ReportsNoPolylines()
        {
            Assert.AreEqual(CityRoadWaitReason.NoPolylines,
                Decide(hasBuilderPolylines: false, graphHasSegments: true, graphConverted: false));
        }

        [Test]
        public void ControlPoints_ConvertWithMappedClassAndWidth()
        {
            var segments = new List<RoadGraphSegment>
            {
                new()
                {
                    roadType = GameplayRoadType.Highway,
                    widthMeters = 8f,
                    controlPoints = new List<Vector3>
                    {
                        new(0f, 12f, 0f),
                        new(10f, 12f, 0f),
                        new(10f, 12f, 20f)
                    }
                }
            };

            var destination = new List<RoadPolyline>();
            Assert.IsTrue(GameplayRoadPolylineConverter.TryConvert(segments, null, destination, out var skipped));
            Assert.AreEqual(0, skipped);
            Assert.AreEqual(1, destination.Count);

            var road = destination[0];
            Assert.AreEqual(0, road.id);
            Assert.AreEqual(RoadClass.Highway, road.roadClass);
            Assert.AreEqual(8f, road.widthMeters);
            CollectionAssert.AreEqual(
                new[] { new Vector2(0f, 0f), new Vector2(10f, 0f), new Vector2(10f, 20f) },
                road.pointsXZ);
        }

        [TestCase(GameplayRoadType.Arterial, RoadClass.Arterial)]
        [TestCase(GameplayRoadType.Local, RoadClass.Local)]
        [TestCase(GameplayRoadType.DirtTrack, RoadClass.Local)]
        [TestCase(GameplayRoadType.ServiceRoad, RoadClass.Local)]
        [TestCase(GameplayRoadType.Footpath, RoadClass.Local)]
        public void GameplayRoadType_MapsToTheNearestRoadClass(GameplayRoadType roadType, RoadClass expected)
        {
            var destination = ConvertOne(new RoadGraphSegment
            {
                roadType = roadType,
                widthMeters = 6f,
                controlPoints = new List<Vector3> { new(0f, 0f, 0f), new(5f, 0f, 5f) }
            });

            Assert.AreEqual(expected, destination[0].roadClass);
        }

        [Test]
        public void NodeEndpoints_ConvertWhenControlPointsAreAbsent()
        {
            var nodes = new List<RoadGraphNode>
            {
                new() { id = "start", position = new Vector3(1f, 5f, 2f) },
                new() { id = "end", position = new Vector3(11f, 5f, 22f) }
            };
            var segments = new List<RoadGraphSegment>
            {
                new() { startNodeId = "start", endNodeId = "end", widthMeters = 7f }
            };

            var destination = new List<RoadPolyline>();
            Assert.IsTrue(GameplayRoadPolylineConverter.TryConvert(segments, nodes, destination, out _));
            CollectionAssert.AreEqual(
                new[] { new Vector2(1f, 2f), new Vector2(11f, 22f) },
                destination[0].pointsXZ);
        }

        [Test]
        public void WidthFallsBackToLaneTopology()
        {
            var destination = ConvertOne(new RoadGraphSegment
            {
                widthMeters = 0f,
                laneCount = 2,
                laneWidthMeters = 3.25f,
                controlPoints = new List<Vector3> { new(0f, 0f, 0f), new(5f, 0f, 0f) }
            });

            Assert.AreEqual(6.5f, destination[0].widthMeters, 0.001f);
        }

        [Test]
        public void UnconvertibleSegments_AreSkippedAndReported()
        {
            var segments = new List<RoadGraphSegment>
            {
                null,
                new() { startNodeId = "missing", endNodeId = "also-missing", widthMeters = 6f },
                new()
                {
                    widthMeters = 0f,
                    laneCount = 0,
                    controlPoints = new List<Vector3> { new(0f, 0f, 0f), new(5f, 0f, 0f) }
                },
                new()
                {
                    widthMeters = 6f,
                    controlPoints = new List<Vector3> { new(1f, 0f, 1f), new(1f, 0f, 1f) }
                }
            };

            var destination = new List<RoadPolyline>();
            Assert.IsFalse(GameplayRoadPolylineConverter.TryConvert(segments, null, destination, out var skipped));
            Assert.AreEqual(4, skipped);
            Assert.IsEmpty(destination);
        }

        [Test]
        public void ConvertedIdsAreUniqueAcrossSegments()
        {
            var segments = new List<RoadGraphSegment>
            {
                new()
                {
                    widthMeters = 6f,
                    controlPoints = new List<Vector3> { new(0f, 0f, 0f), new(5f, 0f, 0f) }
                },
                new()
                {
                    widthMeters = 6f,
                    controlPoints = new List<Vector3> { new(0f, 0f, 5f), new(5f, 0f, 5f) }
                }
            };

            var destination = new List<RoadPolyline>();
            Assert.IsTrue(GameplayRoadPolylineConverter.TryConvert(segments, null, destination, out _));
            Assert.AreNotEqual(destination[0].id, destination[1].id);
        }

        private static List<RoadPolyline> ConvertOne(RoadGraphSegment segment)
        {
            var destination = new List<RoadPolyline>();
            Assert.IsTrue(GameplayRoadPolylineConverter.TryConvert(
                new List<RoadGraphSegment> { segment }, null, destination, out _));
            return destination;
        }
    }
}
