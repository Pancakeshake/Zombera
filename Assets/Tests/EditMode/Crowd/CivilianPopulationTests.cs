using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;

namespace Zombera.Tests.Crowd
{
    [TestFixture]
    public sealed class CivilianPopulationTests
    {
        [Test]
        public void TargetCountTracksOutbreakProgress()
        {
            Assert.AreEqual(24, CivilianPopulation.ResolveTargetCount(24, 0f));
            Assert.AreEqual(12, CivilianPopulation.ResolveTargetCount(24, 0.5f));
            Assert.AreEqual(0, CivilianPopulation.ResolveTargetCount(24, 1f));
        }

        [TestCase(24.9f, false)]
        [TestCase(25f, true)]
        [TestCase(57.5f, true)]
        [TestCase(90f, true)]
        [TestCase(90.1f, false)]
        public void SpawnRingKeepsOnlyPointsBetween25And90Meters(float distance, bool expected)
        {
            Assert.AreEqual(expected, CivilianPopulation.IsWithinSpawnRing(distance, 25f, 90f));
        }

        [Test]
        public void AboveTargetCiviliansLeaveAtSeventyMeters()
        {
            Assert.IsFalse(CivilianPopulation.ShouldLeave(70f, true, 120f, 70f));
            Assert.IsTrue(CivilianPopulation.ShouldLeave(70.1f, true, 120f, 70f));
        }

        [Test]
        public void AtOrBelowTargetCiviliansStayUntilOneHundredTwentyMeters()
        {
            Assert.IsFalse(CivilianPopulation.ShouldLeave(119.9f, false, 120f, 70f));
            Assert.IsTrue(CivilianPopulation.ShouldLeave(120.1f, false, 120f, 70f));
        }

        [Test]
        public void SpawnPointSearchFindsASidewalkPointInsideTheRing()
        {
            var graph = SidewalkGraphBuilder.Build(
                new[]
                {
                    CrowdTestData.Road(1, 8f, new Vector2(0f, 0f), new Vector2(60f, 0f), new Vector2(120f, 0f))
                },
                5f,
                0f);

            Assert.IsTrue(CivilianPopulation.TryFindSpawnPoint(
                graph, Vector2.zero, 25f, 90f, new System.Random(7), out var spawnPoint));

            var distance = Vector2.Distance(Vector2.zero, spawnPoint.Position);
            Assert.GreaterOrEqual(distance, 25f);
            Assert.LessOrEqual(distance, 90f);
        }

        [Test]
        public void SpawnPointsAreSampledAlongSegmentsNotOnlyAtVertices()
        {
            // One 120 m straight sidewalk segment: 4 m sampling must offer points near the middle,
            // where the old vertex scan had nothing between two 60 m vertices.
            var graph = SidewalkGraphBuilder.Build(
                new[]
                {
                    CrowdTestData.Road(1, 8f, new Vector2(0f, 0f), new Vector2(120f, 0f))
                },
                5f,
                0f);

            Assert.GreaterOrEqual(graph.SpawnIndex.PointCount, 30);

            var below = CivilianPopulation.TryFindSpawnPoint(
                graph, new Vector2(50f, 0f), 0f, 8f, new System.Random(11), out var nearMiddle);
            Assert.IsTrue(below);
            Assert.LessOrEqual(Vector2.Distance(new Vector2(50f, 0f), nearMiddle.Position), 8f);

            var ring = CivilianPopulation.TryFindSpawnPoint(
                graph, new Vector2(50f, 0f), 25f, 40f, new System.Random(13), out var inRing);
            Assert.IsTrue(ring);
            var distance = Vector2.Distance(new Vector2(50f, 0f), inRing.Position);
            Assert.GreaterOrEqual(distance, 25f);
            Assert.LessOrEqual(distance, 40f);
        }

        [Test]
        public void SpawnPointSearchReportsNoCandidateWhenTheRingMissesTheGraph()
        {
            var graph = SidewalkGraphBuilder.Build(
                new[]
                {
                    CrowdTestData.Road(1, 8f, new Vector2(0f, 0f), new Vector2(60f, 0f), new Vector2(120f, 0f))
                },
                5f,
                0f);

            Assert.IsFalse(CivilianPopulation.TryFindSpawnPoint(
                graph, new Vector2(1000f, 1000f), 25f, 90f, new System.Random(3), out var spawnPoint));
            Assert.IsFalse(spawnPoint.IsValid);
        }

        [TestCase(false, 1, 0.5f, 2, 4f, 0f)]
        [TestCase(true, 1, 0.5f, 2, 4f, 0f)]
        [TestCase(true, 4, 0.5f, 2, 4f, 0.625f)]
        [TestCase(true, 7, 0f, 2, 4f, 1f)]
        public void CrowdProgressFailsClosedWithoutAClock(
            bool hasClock, int day, float dayFraction01, int startDay, float rampDays, float expected)
        {
            Assert.AreEqual(expected,
                CivilianPopulation.ResolveCrowdProgress(hasClock, day, dayFraction01, startDay, rampDays),
                0.0001f);
        }

        [Test]
        public void ClocklessWorldKeepsItsPreOutbreakCrowd()
        {
            var progress = CivilianPopulation.ResolveCrowdProgress(false, 1, 0.9f, 2, 4f);

            Assert.AreEqual(24, CivilianPopulation.ResolveTargetCount(24, progress));
        }
    }
}
