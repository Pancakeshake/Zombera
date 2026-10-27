// Six representative SVG dumps required by the brief: 4-way, T, dead end, 2x3 grid, near-touch weld,
// and the previously failing duplicate case (now deduped before welding, so it must pass).

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class SvgDumpTests
    {
        private static RoadPolyline R(int id, params Vector2[] points)
        {
            return Fixtures.Road(id, RoadClass.Local, 6f, points);
        }

        private static List<RoadPolyline> FourWay()
        {
            return new List<RoadPolyline>
            {
                R(0, new Vector2(0f, 0f), new Vector2(0f, 50f)),
                R(1, new Vector2(0f, 0f), new Vector2(0f, -50f)),
                R(2, new Vector2(0f, 0f), new Vector2(50f, 0f)),
                R(3, new Vector2(0f, 0f), new Vector2(-50f, 0f))
            };
        }

        private static List<RoadPolyline> TJunction()
        {
            return new List<RoadPolyline>
            {
                R(0, new Vector2(0f, 0f), new Vector2(50f, 0f)),
                R(1, new Vector2(0f, 0f), new Vector2(-50f, 0f)),
                R(2, new Vector2(0f, 0f), new Vector2(0f, 40f))
            };
        }

        private static List<RoadPolyline> DeadEnd()
        {
            return new List<RoadPolyline>
            {
                R(0, new Vector2(0f, 0f), new Vector2(0f, 40f))
            };
        }

        private static List<RoadPolyline> Grid2x3()
        {
            var roads = new List<RoadPolyline>();
            var id = 0;
            const float spacing = 25f;
            for (var row = 0; row < 3; row++)
            {
                roads.Add(R(id++, new Vector2(0f, row * spacing), new Vector2(spacing, row * spacing)));
            }

            for (var col = 0; col < 2; col++)
            {
                for (var row = 0; row < 2; row++)
                {
                    roads.Add(R(id++, new Vector2(col * spacing, row * spacing),
                        new Vector2(col * spacing, (row + 1) * spacing)));
                }
            }

            return roads;
        }

        private static List<RoadPolyline> NearTouch()
        {
            return new List<RoadPolyline>
            {
                R(0, new Vector2(-20f, 0f), new Vector2(2.9f, 0f)),
                R(1, new Vector2(3.3f, 0f), new Vector2(20f, 0f))
            };
        }

        private static List<RoadPolyline> DuplicateRoads()
        {
            return new List<RoadPolyline>
            {
                R(0, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                R(1, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                // Reverse duplicate starts at the shared end heading back, so every outgoing lane at
                // that degree-3 node is a near-reversal; the empty candidate set hits the fallback.
                R(2, new Vector2(10f, 0f), new Vector2(0f, 0f))
            };
        }

        [Test]
        public void WritesRepresentativeCases()
        {
            TestPaths.EnsureDirs();
            var settings = Fixtures.Settings();
            Dump("4way", FourWay(), settings, false);
            Dump("t-junction", TJunction(), settings, false);
            Dump("dead-end", DeadEnd(), settings, false);
            Dump("grid-2x3", Grid2x3(), settings, false);
            Dump("near-touch-weld", NearTouch(), settings, false);
            Dump("duplicate-uturn-resolved", DuplicateRoads(), settings, false);
        }

        private static void Dump(string name, List<RoadPolyline> roads, TrafficLaneGraphSettings settings, bool expectFailure)
        {
            var graph = TrafficLaneGraphBuilder.Build(roads, settings);
            var failures = FindFailures(graph);
            if (expectFailure)
                Assert.IsNotEmpty(failures, "expected the duplicate-road case to violate an invariant");

            var path = System.IO.Path.Combine(TestPaths.SvgDir, name + ".svg");
            SvgWriter.Write(path, graph, roads,
                name + "  lanes=" + graph.LaneCount + " nodes=" + graph.NodeCount, failures);
            TestContext.Progress.WriteLine($"SVG {path} lanes={graph.LaneCount} nodes={graph.NodeCount} failures={failures.Count}");
        }

        private static List<FailureMark> FindFailures(TrafficLaneGraph graph)
        {
            var marks = new List<FailureMark>();
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (!graph.IsValidLane(lane.EndNodeId)) continue;
                var node = graph.Nodes[lane.EndNodeId];
                if (node.Degree < 3) continue;

                foreach (var successor in lane.Successors)
                {
                    var isUturn = successor.Turn == TrafficTurnKind.UTurn ||
                                  Mathf.Abs(successor.TurnAngleDegrees) >= 150f - 1e-3f;
                    if (!isUturn) continue;
                    var road = graph.Lanes[i].RoadIndex;
                    marks.Add(new FailureMark(
                        new Vector2(node.Position.x, node.Position.z),
                        "UTurn lane " + i + " (road " + road + ") -> lane " + successor.LaneId +
                        " at degree " + node.Degree));
                    break;
                }
            }

            return marks;
        }
    }
}
