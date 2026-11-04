using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Pins the weld-group contract: a group inside <see cref="HighwayCityJoinBuilder.WeldGroupJoinMeters" />
    ///     moves as one unit, a group beyond it stays untouched, a lone terminal keeps the old single-end
    ///     behaviour, and a second pass changes nothing.
    /// </summary>
    [TestFixture]
    public sealed class HighwayCityJoinBuilderWeldTests
    {
        private const float LimitMeters = HighwayCityJoinBuilder.WeldGroupJoinMeters;

        [Test]
        public void WeldGroup_InsideLimit_JoinsAllEndsToTheSameCityVertex()
        {
            var network = BuildWeldGroup(30f);
            var city = City(network);
            var incoming = HighwayIncoming(network);
            var outgoing = HighwayOutgoing(network);

            var result = HighwayCityJoinBuilder.Apply(network);

            Assert.AreEqual(1, result.WeldGroupsMoved);
            Assert.AreEqual(2, result.Moved);
            Assert.AreEqual(new Vector2(40f, 0f), incoming.pointsXZ[^1]);
            Assert.AreEqual(new Vector2(40f, 0f), outgoing.pointsXZ[0]);
            Assert.AreEqual(3, city.pointsXZ.Count);
            Assert.IsTrue(city.pointsXZ.Contains(new Vector2(40f, 0f)));
        }

        [Test]
        public void WeldGroup_BeyondLimit_IsLeftUntouched()
        {
            var network = BuildWeldGroup(LimitMeters + 6f);
            var incoming = HighwayIncoming(network);
            var outgoing = HighwayOutgoing(network);

            var result = HighwayCityJoinBuilder.Apply(network);

            Assert.AreEqual(0, result.WeldGroupsMoved);
            Assert.AreEqual(0, result.Moved);
            Assert.AreEqual(2, result.Welded);
            Assert.AreEqual(new Vector2(40f, LimitMeters + 6f), incoming.pointsXZ[^1]);
            Assert.AreEqual(new Vector2(40f, LimitMeters + 6f), outgoing.pointsXZ[0]);
            Assert.AreEqual(2, City(network).pointsXZ.Count);
        }

        [Test]
        public void SingleTerminal_KeepsItsExistingJoinBehaviour()
        {
            var network = new RoadNetworkRuntime(7);
            var city = Road(100, RoadClass.Arterial, new Vector2(0f, 0f), new Vector2(100f, 0f));
            var highway = Road(200, RoadClass.Highway, new Vector2(40f, 330f), new Vector2(40f, 30f));
            network.AddRoad(city);
            network.AddRoad(highway);

            var result = HighwayCityJoinBuilder.Apply(network);

            Assert.AreEqual(0, result.WeldGroupsMoved);
            Assert.AreEqual(1, result.Moved);
            Assert.AreEqual(new Vector2(40f, 0f), highway.pointsXZ[^1]);
            Assert.AreEqual(3, city.pointsXZ.Count);
        }

        [Test]
        public void SecondPass_DoesNothing()
        {
            var network = BuildWeldGroup(30f);
            var city = City(network);
            HighwayCityJoinBuilder.Apply(network);
            var vertexCount = city.pointsXZ.Count;

            var second = HighwayCityJoinBuilder.Apply(network);

            Assert.AreEqual(0, second.Moved);
            Assert.AreEqual(0, second.WeldGroupsMoved);
            Assert.AreEqual(vertexCount, city.pointsXZ.Count);
            Assert.AreEqual(new Vector2(40f, 0f), HighwayIncoming(network).pointsXZ[^1]);
            Assert.AreEqual(new Vector2(40f, 0f), HighwayOutgoing(network).pointsXZ[0]);
        }

        private static RoadNetworkRuntime BuildWeldGroup(float height)
        {
            var network = new RoadNetworkRuntime(7);
            var city = Road(100, RoadClass.Arterial, new Vector2(0f, 0f), new Vector2(100f, 0f));
            var first = Road(200, RoadClass.Highway, new Vector2(40f, height + 300f), new Vector2(40f, height));
            var second = Road(201, RoadClass.Highway, new Vector2(40f, height), new Vector2(40f, height - 300f));
            network.AddRoad(city);
            network.AddRoad(first);
            network.AddRoad(second);
            return network;
        }

        private static RoadPolyline City(RoadNetworkRuntime network) =>
            network.Roads[0];

        private static RoadPolyline HighwayIncoming(RoadNetworkRuntime network) =>
            network.Roads[1];

        private static RoadPolyline HighwayOutgoing(RoadNetworkRuntime network) =>
            network.Roads[2];

        private static RoadPolyline Road(int id, RoadClass roadClass, params Vector2[] points)
        {
            var road = new RoadPolyline { id = id, roadClass = roadClass, widthMeters = 12f };
            road.pointsXZ.AddRange(points);
            return road;
        }
    }
}
