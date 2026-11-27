using NUnit.Framework;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    [TestFixture]
    public sealed class SidewalkGraphBuilderTests
    {
        private const float Epsilon = 0.02f;

        private static SidewalkPath RequirePath(SidewalkGraph graph, int roadId, int side)
        {
            for (var i = 0; i < graph.PathCount; i++)
            {
                var path = graph.GetPath(i);
                if (path.RoadId == roadId && path.Side == side) return path;
            }

            Assert.Fail($"No sidewalk path for road {roadId} side {side}.");
            return null;
        }

        private static bool HasPoint(SidewalkPath path, float x, float z)
        {
            for (var i = 0; i < path.Points.Count; i++)
            {
                var point = path.Points[i];
                if (Mathf.Abs(point.x - x) <= Epsilon && Mathf.Abs(point.y - z) <= Epsilon) return true;
            }

            return false;
        }

        [Test]
        public void StraightRoadOffsetsBothSidewalksAtHalfWidthPlusHalfSidewalk()
        {
            var road = CrowdTestData.StraightRoad(1, 8f, 20f);
            var graph = SidewalkGraphBuilder.Build(new[] { road }, 5f, 10f);

            Assert.AreEqual(2, graph.PathCount);

            var positive = RequirePath(graph, 1, 1);
            var negative = RequirePath(graph, 1, -1);

            for (var i = 0; i < positive.Points.Count; i++)
                Assert.AreEqual(6.5f, positive.Points[i].y, Epsilon);

            for (var i = 0; i < negative.Points.Count; i++)
                Assert.AreEqual(-6.5f, negative.Points[i].y, Epsilon);

            Assert.AreEqual(0f, positive.Points[0].x, Epsilon);
            Assert.AreEqual(20f, positive.Points[positive.Points.Count - 1].x, Epsilon);
        }

        [Test]
        public void LShapedRoadKeepsEachSidewalkOnItsOwnSideOfTheTurn()
        {
            var road = CrowdTestData.Road(2, 8f,
                new Vector2(0f, 0f), new Vector2(20f, 0f), new Vector2(20f, 20f));
            var graph = SidewalkGraphBuilder.Build(new[] { road }, 5f, 10f);

            var positive = RequirePath(graph, 2, 1);
            var negative = RequirePath(graph, 2, -1);

            // The left turn's inside miter is on the positive side, the outside miter on the negative.
            Assert.IsTrue(HasPoint(positive, 13.5f, 6.5f), "positive side should miter inside the corner");
            Assert.IsTrue(HasPoint(negative, 26.5f, -6.5f), "negative side should miter outside the corner");

            Assert.AreEqual(6.5f, positive.Points[0].y, Epsilon);
            Assert.AreEqual(-6.5f, negative.Points[0].y, Epsilon);
            Assert.AreEqual(0f, positive.Points[0].x, Epsilon);
        }

        [Test]
        public void FourWayJunctionLinksTheSidewalkEndsAroundTheCorners()
        {
            var graph = SidewalkGraphBuilder.Build(
                CrowdTestData.FourWayJunction(), CrowdTestData.SidewalkWidthMeters, CrowdTestData.CornerLinkRadiusMeters);

            Assert.AreEqual(8, graph.PathCount);
            Assert.AreEqual(8, CountLinkedJunctionEnds(graph));
            Assert.AreEqual(8, CountReachablePaths(graph));
        }

        [Test]
        public void CrowdWidthFollowsProceduralBandCentreNotNativeSidewalk()
        {
            var settings = ScriptableObject.CreateInstance<RoadNetworkSettings>();
            try
            {
                settings.spawnProceduralSidewalkMeshes = true;
                settings.sidewalkWidthMeters = 5f;
                settings.kerbWidthMeters = 0.4f;
                settings.proceduralSidewalkWidthMeters = 2f;
                settings.proceduralSidewalkExtraWidthMeters = 0.1f;

                // Band margin = 2.4 m, grown 0.1 m toward the road: the exact centre is
                // (2.4 - 0.1) / 2 = 1.15 m, so the graph width is 2.3 m.
                Assert.AreEqual(2.3f, CityMathBlockLayoutGenerator.ResolveCrowdSidewalkWidthMeters(settings),
                    Epsilon);
                Assert.AreEqual(
                    CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings)
                    - settings.ResolveCarriagewayHalfWidthMeters()
                    - settings.proceduralSidewalkExtraWidthMeters,
                    CityMathBlockLayoutGenerator.ResolveCrowdSidewalkWidthMeters(settings), Epsilon);

                var graph = SidewalkGraphBuilder.Build(
                    new[] { CrowdTestData.StraightRoad(1, 8f, 20f) },
                    CityMathBlockLayoutGenerator.ResolveCrowdSidewalkWidthMeters(settings), 10f);
                var positive = RequirePath(graph, 1, 1);
                Assert.AreEqual(5.15f, positive.Points[0].y, Epsilon);

                settings.spawnProceduralSidewalkMeshes = false;
                Assert.AreEqual(5f, CityMathBlockLayoutGenerator.ResolveCrowdSidewalkWidthMeters(settings),
                    Epsilon);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        private static int CountLinkedJunctionEnds(SidewalkGraph graph)
        {
            var linked = 0;
            for (var i = 0; i < graph.PathCount; i++)
                linked += CountLinkedEnds(graph.GetPath(i));

            return linked;
        }

        private static int CountLinkedEnds(SidewalkPath path)
        {
            var linked = 0;
            for (var end = 0; end < 2; end++)
            {
                var isEnd = end == 1;
                if (path.EndpointAt(isEnd).sqrMagnitude > 12f * 12f) continue;
                Assert.GreaterOrEqual(path.LinksAt(isEnd).Length, 1,
                    $"sidewalk end {isEnd} of road {path.RoadId} should link to another road");
                linked++;
            }

            return linked;
        }

        private static int CountReachablePaths(SidewalkGraph graph)
        {
            var visited = new bool[graph.PathCount];
            var queue = new System.Collections.Generic.Queue<int>();
            visited[0] = true;
            queue.Enqueue(0);

            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var path = graph.GetPath(index);
                VisitLinks(path.StartLinks, visited, queue);
                VisitLinks(path.EndLinks, visited, queue);
            }

            var reachable = 0;
            for (var i = 0; i < visited.Length; i++)
                if (visited[i]) reachable++;

            return reachable;
        }

        private static void VisitLinks(
            SidewalkLink[] links,
            bool[] visited,
            System.Collections.Generic.Queue<int> queue)
        {
            for (var i = 0; i < links.Length; i++)
            {
                var target = links[i].TargetPath;
                if (visited[target]) continue;
                visited[target] = true;
                queue.Enqueue(target);
            }
        }
    }
}
