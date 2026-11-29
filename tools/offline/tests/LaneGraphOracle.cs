// Brute-force oracles and the invariant checker. Everything here re-derives an answer independently of
// the production implementation (BFS, point-to-segment distance, signed offset) so an invariant failure
// is a disagreement between two implementations, not a restatement of the same code.

using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    internal static class LaneGraphOracle
    {
        public static TrafficLaneGraph Build(LaneCase c)
        {
            return TrafficLaneGraphBuilder.Build(c.Roads, c.Settings);
        }

        public static void CheckCase(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            CheckSuccessorLanes(c, g, ledger);
            CheckSuccessorNodes(c, g, ledger);
            CheckUTurns(c, g, ledger);
            CheckSelfReferences(c, g, ledger);
            CheckNonDeadEndCoverage(c, g, ledger);
            CheckStrandedLaneCount(c, g, ledger);
            CheckLaneNodeBackReferences(c, g, ledger);
            CheckReachability(c, g, ledger);
            CheckOrphans(c, g, ledger);
            CheckGeometry(c, g, ledger);
            CheckNearestLane(c, g, ledger);
            if (c.CheckHandedness) CheckHandedness(c, ledger);
            CheckOrderIndependence(c, g, ledger);
        }

        private static void CheckSuccessorLanes(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                foreach (var s in g.Lanes[i].Successors)
                {
                    var ok = g.IsValidLane(s.LaneId);
                    ledger.Check("successor-id-valid", c, ok,
                        "lane " + i + " -> successor " + s.LaneId + " (laneCount=" + g.LaneCount + ")");
                }
            }
        }

        private static void CheckSuccessorNodes(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                if (!g.IsValidLane(lane.EndNodeId)) continue;
                foreach (var s in lane.Successors)
                {
                    if (!g.IsValidLane(s.LaneId)) continue;
                    var next = g.Lanes[s.LaneId];
                    var ok = next.StartNodeId == lane.EndNodeId;
                    ledger.Check("successor-starts-at-end-node", c, ok,
                        "lane=" + i + " endNode=" + lane.EndNodeId + " successor=" + s.LaneId +
                        " startNode=" + next.StartNodeId);
                }
            }
        }

        private static void CheckUTurns(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                if (!g.IsValidLane(lane.EndNodeId)) continue;
                var node = g.Nodes[lane.EndNodeId];
                if (node.Degree < 3) continue;

                foreach (var s in lane.Successors)
                {
                    var isUTurn = s.Turn == TrafficTurnKind.UTurn ||
                                  Mathf.Abs(s.TurnAngleDegrees) >= c.Settings.UTurnAngleDegrees - 1e-3f;
                    ledger.Check("no-uturn-at-degree3plus", c, !isUTurn,
                        "lane=" + i + " node=" + node.Id + " degree=" + node.Degree +
                        " successor=" + s.LaneId + " turn=" + s.Turn + " angle=" +
                        Fixtures.X(s.TurnAngleDegrees));
                }
            }
        }

        private static void CheckSelfReferences(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                var degree = g.IsValidLane(lane.EndNodeId) ? g.Nodes[lane.EndNodeId].Degree : 0;
                foreach (var s in lane.Successors)
                {
                    if (s.LaneId != i) continue;
                    var allowed = degree <= 1 && s.Turn == TrafficTurnKind.UTurn;
                    ledger.Check("no-self-successor", c, allowed,
                        "lane=" + i + " nodeDegree=" + degree + " turn=" + s.Turn);
                }
            }
        }

        private static void CheckNonDeadEndCoverage(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                if (!g.IsValidLane(lane.EndNodeId)) continue;
                var node = g.Nodes[lane.EndNodeId];
                // A lane whose end node offers no other outgoing lane is the degenerate self-loop of a
                // road shorter than the weld radius with one lane dropped; no legal successor exists.
                if (node.Degree < 2 || node.LaneStarts.Count <= 1) continue;
                // At degree 3+ every candidate can be a forbidden U-turn (for example the middle arm of
                // a fan-out). The architect's rule then gives the lane none; CheckStrandedLaneCount is
                // the invariant that covers exactly that set.
                if (lane.Successors.Count == 0 && node.Degree >= 3) continue;
                ledger.Check("non-dead-end-has-successor", c, lane.Successors.Count >= 1,
                    "lane=" + i + " node=" + node.Id + " degree=" + node.Degree +
                    " successors=" + lane.Successors.Count);
            }
        }

        private static void CheckStrandedLaneCount(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            var expected = 0;
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                if (lane.Successors.Count > 0) continue;
                if (lane.EndNodeId < 0 || lane.EndNodeId >= g.NodeCount) continue;
                if (g.Nodes[lane.EndNodeId].Degree <= 1) continue;
                expected++;
            }

            ledger.Check("stranded-lane-count-matches-brute-force", c, expected == g.StrandedLaneCount,
                "expected=" + expected + " observed=" + g.StrandedLaneCount);
        }

        private static void CheckLaneNodeBackReferences(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                var startOk = g.IsValidLane(lane.StartNodeId) &&
                              g.Nodes[lane.StartNodeId].LaneStarts.Contains(i);
                var endOk = g.IsValidLane(lane.EndNodeId) &&
                            g.Nodes[lane.EndNodeId].LaneEnds.Contains(i);
                ledger.Check("lane-node-back-reference", c, startOk && endOk,
                    "lane=" + i + " startNode=" + lane.StartNodeId + " endNode=" + lane.EndNodeId +
                    " startOk=" + startOk + " endOk=" + endOk);
            }
        }

        private static void CheckReachability(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                var expected = BruteReach(g, i).Count;
                var observed = g.ComputeReachability(i);
                ledger.Check("reachability-matches-bfs", c, expected == observed,
                    "seed lane=" + i + " expected=" + expected + " observed=" + observed);
            }
        }

        private static void CheckOrphans(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            var expected = LaneCountMinusLargestReach(g);
            var observed = g.CountOrphanLanes();
            ledger.Check("orphans-matches-brute-force", c, expected == observed,
                "expected=" + expected + " observed=" + observed + " lanes=" + g.LaneCount);
        }

        private static void CheckGeometry(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                var ok = lane.Points != null && lane.Points.Length >= 2 &&
                         lane.CumulativeDistances != null &&
                         lane.CumulativeDistances.Length == lane.Points.Length &&
                         lane.CumulativeDistances[0] == 0f;
                var bad = !ok;
                if (ok)
                {
                    for (var p = 0; p < lane.Points.Length; p++)
                    {
                        if (!IsFinite(lane.Points[p]) || !IsFinite(lane.CumulativeDistances[p])) bad = true;
                        if (p > 0 && lane.CumulativeDistances[p] < lane.CumulativeDistances[p - 1]) bad = true;
                    }
                }

                ledger.Check("lane-geometry-finite-monotonic", c, !bad, "lane=" + i);
            }
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
                   !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static void CheckNearestLane(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            if (g.LaneCount == 0) return;

            var rng = new Random(c.Seed ^ 0x2545F491);
            var samples = Math.Min(8, g.LaneCount);
            for (var n = 0; n < samples; n++)
            {
                var laneId = rng.Next(g.LaneCount);
                var lane = g.Lanes[laneId];
                var along = (float)rng.NextDouble() * lane.Length;
                var point = lane.SamplePosition(along);
                var tangent = lane.SampleTangent(along);
                var side = new Vector3(-tangent.z, 0f, tangent.x) *
                           ((float)rng.NextDouble() * 20f - 10f);
                var query = point + side + new Vector3(0f, 0f, (float)rng.NextDouble() * 4f - 2f);

                var expected = BruteNearestDistance(g, query);
                var found = g.TryGetNearestLane(query, out var foundLane, out var foundAlong);
                if (!found)
                {
                    ledger.Check("nearest-lane-matches-brute-force", c, false,
                        "query=" + Fixtures.P(new Vector2(query.x, query.z)) +
                        " expectedLaneDistance=" + Fixtures.X(expected) + " observed=not-found");
                    continue;
                }

                var observed = Vector3.Distance(query, g.Lanes[foundLane].SamplePosition(foundAlong));
                ledger.Check("nearest-lane-matches-brute-force", c,
                    Mathf.Abs(observed - expected) <= 1e-3f,
                    "query=" + Fixtures.P(new Vector2(query.x, query.z)) +
                    " expectedDistance=" + Fixtures.X(expected) +
                    " observedDistance=" + Fixtures.X(observed) +
                    " lane=" + foundLane + " along=" + Fixtures.X(foundAlong));
            }
        }

        private static void CheckHandedness(LaneCase c, CheckLedger ledger)
        {
            foreach (var leftHand in new[] { true, false })
            {
                var settings = Fixtures.Settings(leftHand);
                var graph = TrafficLaneGraphBuilder.Build(c.Roads, settings);
                for (var i = 0; i < graph.LaneCount; i++)
                {
                    var lane = graph.Lanes[i];
                    if (lane.Length < 1f) continue;
                    if (lane.RoadIndex < 0 || lane.RoadIndex >= c.Roads.Count) continue;
                    var road = c.Roads[lane.RoadIndex];
                    if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                    if (!IsSimpleCentreline(road.pointsXZ)) continue;

                    // In road-forward coordinates a left-hand forward lane sits on the right, and a
                    // left-hand reverse lane sits on the left (both keep to the left of travel).
                    var expectedSign = (lane.Direction == TrafficLane.ForwardDirection) ? 1f : -1f;
                    if (!leftHand) expectedSign = -expectedSign;

                    for (var s = 1; s <= 4; s++)
                    {
                        var index = (int)((lane.Points.Length - 1) * s / 5.0);
                        // LaneEndsAtJunctionNodes welds a lane's end vertices onto its node on the centreline by
                        // design, and after a junction split that node sits mid-road on the source road.
                        if (settings.LaneEndsAtJunctionNodes && (index == 0 || index == lane.Points.Length - 1)) continue;
                        var point = lane.Points[index];
                        if (!NearestOnRoad(road.pointsXZ, point, out var closest, out var dir, out var t)) continue;
                        // Miter-capped corners add bevel points whose nearest centreline point is the
                        // corner vertex itself; a vertex has no single left side, so only interior
                        // projections are meaningful for a handedness check.
                        if (t < 0.02f || t > 0.98f) continue;
                        var offset = new Vector2(point.x - closest.x, point.z - closest.y);
                        var halfLane = Mathf.Max(0.1f,
                            c.Settings.ResolveRoadWidth(road) / c.Settings.ResolveLaneCount(c.Settings.ResolveRoadWidth(road)) * 0.5f);
                        var offsetLength = offset.magnitude;
                        // Do NOT skip a too-small offset: a lane that fell back to the un-offset
                        // centreline has offset ~0, and that is exactly the failure this check exists for.
                        // Only a miter spike (which can legitimately reach ~2.5x the lane offset at a
                        // capped corner) is out of scope.
                        if (offsetLength > halfLane * 1.6f) continue;
                        var leftNormal = new Vector2(-dir.y, dir.x);
                        var signed = Vector2.Dot(offset, leftNormal) * expectedSign;
                        ledger.Check(leftHand ? "left-hand-lane-side" : "right-hand-lane-side",
                            c, signed > halfLane * 0.5f,
                            "lane=" + i + " dir=" + lane.Direction +
                            " point=" + Fixtures.P(new Vector2(point.x, point.z)) +
                            " offsetSigned=" + Fixtures.X(signed) +
                            " expectedSign=" + Fixtures.X(expectedSign));
                    }
                }
            }
        }

        /// <summary>
        ///     A centreline that crosses or closes on itself has no single "left" side: a lane vertex on
        ///     one leg can be nearest to another leg, where the signed offset flips. Handedness is only
        ///     meaningful for a simple (non-self-intersecting, non-closed) centreline.
        /// </summary>
        private static bool IsSimpleCentreline(IReadOnlyList<Vector2> points)
        {
            var n = points.Count;
            if (n < 3) return true;
            if ((points[0] - points[n - 1]).sqrMagnitude < 1e-8f) return false;

            for (var i = 1; i < n; i++)
            {
                for (var j = i + 2; j < n; j++)
                {
                    if (SegmentsIntersect(points[i - 1], points[i], points[j - 1], points[j]))
                        return false;
                }
            }

            // Beyond ~150 degrees the centreline doubles back onto the same ground, so both legs share
            // the same "left" side; that is geometric degeneracy, not a handedness question.
            for (var i = 2; i < n; i++)
            {
                var a = points[i - 1] - points[i - 2];
                var b = points[i] - points[i - 1];
                if (a.sqrMagnitude < 1e-6f || b.sqrMagnitude < 1e-6f) continue;
                if (Vector2.Dot(a.normalized, b.normalized) < -0.866f) return false;
            }

            return true;
        }

        private static bool SegmentsIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var d1 = Cross(c, d, a);
            var d2 = Cross(c, d, b);
            var d3 = Cross(a, b, c);
            var d4 = Cross(a, b, d);
            if (d1 * d2 < 0f && d3 * d4 < 0f) return true;
            const float eps = 1e-6f;
            if (Mathf.Abs(d1) <= eps && OnSegment(c, d, a)) return true;
            if (Mathf.Abs(d2) <= eps && OnSegment(c, d, b)) return true;
            if (Mathf.Abs(d3) <= eps && OnSegment(a, b, c)) return true;
            if (Mathf.Abs(d4) <= eps && OnSegment(a, b, d)) return true;
            return false;
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 p)
        {
            return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
        }

        private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p)
        {
            return p.x >= Mathf.Min(a.x, b.x) - 1e-5f && p.x <= Mathf.Max(a.x, b.x) + 1e-5f &&
                   p.y >= Mathf.Min(a.y, b.y) - 1e-5f && p.y <= Mathf.Max(a.y, b.y) + 1e-5f;
        }
        private static bool NearestOnRoad(
            IReadOnlyList<Vector2> road,
            Vector3 point,
            out Vector2 closest,
            out Vector2 direction,
            out float t)
        {
            closest = default;
            direction = default;
            t = 0f;
            var bestSq = float.MaxValue;
            var p = new Vector2(point.x, point.z);
            for (var i = 1; i < road.Count; i++)
            {
                var a = road[i - 1];
                var b = road[i];
                var ab = b - a;
                var lengthSq = ab.sqrMagnitude;
                if (lengthSq < 1e-8f) continue;
                var segmentT = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq);
                var candidate = a + ab * segmentT;
                var distanceSq = (p - candidate).sqrMagnitude;
                if (distanceSq >= bestSq) continue;
                bestSq = distanceSq;
                closest = candidate;
                direction = ab.normalized;
                t = segmentT;
            }

            return bestSq < float.MaxValue;
        }

        private static void CheckOrderIndependence(LaneCase c, TrafficLaneGraph g, CheckLedger ledger)
        {
            var shuffled = new List<RoadPolyline>(c.Roads);
            var rng = new Random(c.Seed ^ 0x5F3759DF);
            for (var i = shuffled.Count - 1; i > 0; i--)
            {
                var j = rng.Next(i + 1);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }

            var second = TrafficLaneGraphBuilder.Build(shuffled, c.Settings);
            if (second.LaneCount != g.LaneCount)
            {
                ledger.Check("order-independent-weld", c, false,
                    "laneCount base=" + g.LaneCount + " shuffled=" + second.LaneCount);
                return;
            }

            var degrees = Degrees(g);
            var shuffledDegrees = Degrees(second);
            var sameCount = g.NodeCount == second.NodeCount;
            var sameDegrees = sameCount && SameMultiset(degrees, shuffledDegrees);
            ledger.Check("order-independent-weld", c, sameCount && sameDegrees,
                "nodeCount base=" + g.NodeCount + " shuffled=" + second.NodeCount +
                " degrees base=[" + Join(degrees) + "] shuffled=[" + Join(shuffledDegrees) + "]");
        }

        private static List<int> Degrees(TrafficLaneGraph g)
        {
            var degrees = new List<int>(g.NodeCount);
            for (var i = 0; i < g.NodeCount; i++) degrees.Add(g.Nodes[i].Degree);
            return degrees;
        }

        private static bool SameMultiset(List<int> a, List<int> b)
        {
            if (a.Count != b.Count) return false;
            var sa = new List<int>(a);
            var sb = new List<int>(b);
            sa.Sort();
            sb.Sort();
            for (var i = 0; i < sa.Count; i++)
                if (sa[i] != sb[i]) return false;
            return true;
        }

        private static string Join(List<int> values)
        {
            var copy = new List<int>(values);
            copy.Sort();
            return string.Join(",", copy);
        }

        public static HashSet<int> BruteReach(TrafficLaneGraph g, int seedLane)
        {
            var visited = new HashSet<int>();
            if (!g.IsValidLane(seedLane)) return visited;
            var stack = new Stack<int>();
            stack.Push(seedLane);
            visited.Add(seedLane);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                foreach (var s in g.Lanes[current].Successors)
                {
                    if (!g.IsValidLane(s.LaneId) || !visited.Add(s.LaneId)) continue;
                    stack.Push(s.LaneId);
                }
            }

            return visited;
        }

        public static int LaneCountMinusLargestReach(TrafficLaneGraph g)
        {
            var best = 0;
            for (var i = 0; i < g.LaneCount; i++)
            {
                var reach = BruteReach(g, i).Count;
                if (reach > best) best = reach;
            }

            return g.LaneCount - best;
        }

        public static float BruteNearestDistance(TrafficLaneGraph g, Vector3 query)
        {
            var best = float.MaxValue;
            for (var i = 0; i < g.LaneCount; i++)
            {
                var lane = g.Lanes[i];
                for (var s = 1; s < lane.Points.Length; s++)
                {
                    var distance = DistancePointSegmentSq(query, lane.Points[s - 1], lane.Points[s]);
                    if (distance < best) best = distance;
                }
            }

            return Mathf.Sqrt(best);
        }

        private static float DistancePointSegmentSq(Vector3 point, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-8f) return (point - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / lengthSq);
            return (point - (a + ab * t)).sqrMagnitude;
        }
    }
}
