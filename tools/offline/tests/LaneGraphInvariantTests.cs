// Randomised lane-graph invariant tests (520 seeded cases across 13 families). Each family is its own
// NUnit test so a failure names the family; the assertion message carries seed + full coordinates.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class LaneGraphInvariantTests
    {
        private static List<LaneCase> _cases;

        [OneTimeSetUp]
        public void GenerateCases()
        {
            TestPaths.EnsureDirs();
            _cases = LaneGraphGenerator.GenerateAll();
            TestContext.Progress.WriteLine($"LEDGER generated cases={_cases.Count}");
        }

        [Test] public void Grid() => RunFamily("grid");
        [Test] public void TJunction() => RunFamily("t-junction");
        [Test] public void FourWay() => RunFamily("four-way");
        [Test] public void FiveStar() => RunFamily("five-star");
        [Test] public void DeadEnds() => RunFamily("dead-ends");
        [Test] public void NearTouch() => RunFamily("near-touch");
        [Test] public void Duplicates() => RunFamily("duplicates");
        [Test] public void Degenerate() => RunFamily("degenerate");
        [Test] public void ShortSegments() => RunFamily("short-segments");
        [Test] public void Switchbacks() => RunFamily("switchbacks");
        [Test] public void MixedClasses() => RunFamily("mixed-classes");
        [Test] public void RandomSoup() => RunFamily("random-soup");
        [Test] public void WeldChain() => RunFamily("weld-chain");

        private static void RunFamily(string family)
        {
            var ledger = new CheckLedger();
            var run = 0;
            foreach (var c in _cases.Where(x => x.Family == family))
            {
                run++;
                TrafficLaneGraph graph;
                try
                {
                    graph = LaneGraphOracle.Build(c);
                }
                catch (Exception ex)
                {
                    ledger.Check("build-does-not-throw", c, false,
                        "threw " + ex.GetType().Name + ": " + ex.Message);
                    continue;
                }

                ledger.Check("build-does-not-throw", c, true);
                LaneGraphOracle.CheckCase(c, graph, ledger);
            }

            TestContext.Progress.WriteLine(
                $"LEDGER family={family} cases={run} passed={ledger.PassedCounts.Values.Sum()} " +
                $"failed={ledger.FailedCounts.Values.Sum()}");
            ledger.PrintSummary();
            ledger.AssertNoFailures("lane-graph family '" + family + "'");
        }

        [Test]
        public void EmptyInput_IsEmptyGraph()
        {
            var empty = TrafficLaneGraphBuilder.Build(new List<Zombera.World.Roads.RoadPolyline>(), Fixtures.Settings());
            Assert.AreEqual(0, empty.LaneCount);
            Assert.AreEqual(0, empty.NodeCount);
            Assert.AreEqual(0, empty.CountOrphanLanes());
            Assert.IsFalse(empty.TryGetNearestLane(UnityEngine.Vector3.zero, out var lane, out var along));
            Assert.AreEqual(-1, lane);
            Assert.AreEqual(0f, along, 0f);

            var nullGraph = TrafficLaneGraphBuilder.Build(null, null);
            Assert.AreEqual(0, nullGraph.LaneCount);
        }
    }
}
