using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;

namespace Zombera.Tests.Crowd
{
    [TestFixture]
    public sealed class CivilianWalkerTests
    {
        private const float Epsilon = 0.01f;

        [Test]
        public void WalkerAdvancesAlongItsPathAndUsesTheSampledHeight()
        {
            var graph = SidewalkGraphBuilder.Build(
                new[] { CrowdTestData.StraightRoad(1, 4f, 20f) }, 2f, 10f);

            var walker = new CivilianWalker(
                graph, 0, 0, 1, CrowdTestData.WalkSettings(1f), new System.Random(7), _ => 5f);

            walker.Tick(1f);

            // 1 m/s reached over a 0.5 s ramp: the tick's average speed is 0.5 m/s, so it advances 0.5 m.
            Assert.AreEqual(0.5f, walker.Position.x, Epsilon);
            Assert.AreEqual(3f, walker.Position.z, Epsilon);
            Assert.AreEqual(5.2f, walker.Position.y, 0.001f);
            Assert.AreEqual(1f, walker.Speed01, 0.001f);
            Assert.AreEqual(0, walker.CurrentPathIndex);
            Assert.AreEqual(1, walker.Direction);
        }

        [Test]
        public void WalkerTurnsAroundAtADeadEnd()
        {
            var graph = SidewalkGraphBuilder.Build(
                new[] { CrowdTestData.StraightRoad(1, 4f, 20f) }, 2f, 10f);
            var path = graph.GetPath(0);

            var walker = new CivilianWalker(
                graph, 0, path.LastIndex, 1, CrowdTestData.WalkSettings(1f), new System.Random(3), null);

            Assert.AreEqual(1, walker.Direction);
            walker.Tick(0.1f);
            Assert.AreEqual(-1, walker.Direction, "a path end with no link must reverse direction");

            var xAfterTurn = walker.Position.x;
            walker.Tick(1f);
            Assert.Less(walker.Position.x, xAfterTurn);
        }

        [TestCase(0, 1, 0.5f)]
        [TestCase(1, -1, 0f)]
        public void WalkerFleesAfterUsingItsExactBudgetAtAnEndpoint(int pointIndex, int direction, float endpoint)
        {
            var graph = SidewalkGraphBuilder.Build(
                new[] { CrowdTestData.StraightRoad(1, 4f, 0.5f) }, 2f, 0f);
            var walker = new CivilianWalker(
                graph, 0, pointIndex, direction, CrowdTestData.WalkSettings(1f), new System.Random(7), null);

            walker.Tick(1f);
            Assert.AreEqual(endpoint, walker.Position.x, Epsilon);

            walker.SetThreatFleeing(true, new Vector3(endpoint + direction * 0.25f, 0f, walker.Position.z));
            Assert.IsTrue(walker.IsThreatFleeing);
            walker.Tick(0.1f);
            Assert.Less(direction * (walker.Position.x - endpoint), 0f);
        }

        [Test]
        public void WalkerTakesACornerLinkAtAJunctionEnd()
        {
            var graph = SidewalkGraphBuilder.Build(
                CrowdTestData.FourWayJunction(), CrowdTestData.SidewalkWidthMeters, CrowdTestData.CornerLinkRadiusMeters);

            var path = graph.GetPath(0);
            var junctionIsEnd = path.EndpointAt(true).sqrMagnitude < path.EndpointAt(false).sqrMagnitude;
            var pointIndex = junctionIsEnd ? path.LastIndex : 0;
            var direction = junctionIsEnd ? 1 : -1;

            var walker = new CivilianWalker(
                graph, 0, pointIndex, direction, CrowdTestData.WalkSettings(1.6f), new System.Random(11), null);

            walker.Tick(0.05f);

            Assert.IsTrue(walker.IsCrossingLink || walker.CurrentPathIndex != 0,
                "the walker should leave the path through a corner link instead of turning around");
        }

        [Test]
        public void PausedWalkerHoldsStillAndReportsIdleSpeed()
        {
            var settings = CrowdTestData.WalkSettings(1f);
            settings.IdlePauseChancePerSecond = 1f;

            var graph = SidewalkGraphBuilder.Build(
                new[] { CrowdTestData.StraightRoad(1, 4f, 100f) }, 2f, 10f);
            var walker = new CivilianWalker(graph, 0, 0, 1, settings, new System.Random(5), null);

            walker.Tick(1.01f);
            Assert.IsTrue(walker.IsPaused);

            var pausedPosition = walker.Position;
            walker.Tick(0.5f);

            Assert.AreEqual(0f, walker.Speed01, 0.001f);
            Assert.AreEqual(pausedPosition.x, walker.Position.x, 0.001f);
        }
    }
}
