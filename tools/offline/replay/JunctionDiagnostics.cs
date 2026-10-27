// Cause analysis for the disconnected lane graph: T endpoints on another road's interior, proper
// interior/interior crossings (X), whether those links join the graph's components, and what the
// city's own JunctionRegistry.Detect reports for the same dump.
//
// This is deliberately a brute-force O(endpoints * segments + segments^2) analysis over 335 roads:
// it is an independent oracle for the pre-pass, not a second implementation of it.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineReplay
{
    internal sealed class JunctionLink
    {
        public int RoadA;
        public int RoadB;
        public Vector2 Position;
        public float Distance;
    }

    internal sealed class JunctionDiagnostics
    {
        public const float TToleranceMeters = 1f;
        public int EndpointCount;
        public int TPairs;
        public int XPairs;
        public int TIncidences;
        public int XCrossings;
        public int GraphComponents;
        public int RoadComponents;
        public int ComponentsAfterT;
        public int ComponentsAfterTAndX;
        public int TPairsJoiningDifferentComponents;
        public int XPairsJoiningDifferentComponents;
        public int RegistryCount;
        public int RegistryT;
        public int RegistryX;
        public int RegistryCorner;
        public readonly List<JunctionLink> TLinks = new();
        public readonly List<JunctionLink> XLinks = new();
        public readonly Dictionary<int, int> RegistryKinds = new();

        public static JunctionDiagnostics Analyze(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph)
        {
            var result = new JunctionDiagnostics { EndpointCount = roads.Count * 2 };
            var tPairs = new HashSet<long>();
            var xPairs = new HashSet<long>();
            for (var i = 0; i < roads.Count; i++)
            {
                if (roads[i]?.pointsXZ == null || roads[i].pointsXZ.Count < 2) continue;
                FindEndpointLinks(roads, i, tPairs, result);
            }

            for (var i = 0; i < roads.Count; i++) FindCrossingLinks(roads, i, xPairs, result);

            var parent = BuildRoadComponents(roads, graph, out var active);
            result.RoadComponents = CountRoots(parent, active);
            result.GraphComponents = CountGraphComponents(graph);
            result.ComponentsAfterT = CountRoots(UnionPairs(parent, tPairs), active);
            result.ComponentsAfterTAndX = CountRoots(UnionPairs(parent, tPairs, xPairs), active);
            result.TPairs = tPairs.Count;
            result.XPairs = xPairs.Count;
            CountComponentJoins(roads, graph, result);

            var records = JunctionRegistry.Detect(roads);
            result.RegistryCount = records.Count;
            foreach (var record in records)
            {
                result.RegistryKinds.TryGetValue((int)record.Kind, out var count);
                result.RegistryKinds[(int)record.Kind] = count + 1;
                if (record.Kind == JunctionKind.T) result.RegistryT++;
                else if (record.Kind == JunctionKind.X) result.RegistryX++;
                else result.RegistryCorner++;
            }

            return result;
        }

        private static void FindEndpointLinks(
            IReadOnlyList<RoadPolyline> roads,
            int roadIndex,
            HashSet<long> pairs,
            JunctionDiagnostics result)
        {
            var points = roads[roadIndex].pointsXZ;
            AddEndpointLinks(roads, roadIndex, points[0], pairs, result);
            AddEndpointLinks(roads, roadIndex, points[^1], pairs, result);
        }

        private static void AddEndpointLinks(
            IReadOnlyList<RoadPolyline> roads,
            int endpointRoad,
            Vector2 endpoint,
            HashSet<long> pairs,
            JunctionDiagnostics result)
        {
            var toleranceSq = TToleranceMeters * TToleranceMeters;
            for (var other = 0; other < roads.Count; other++)
            {
                if (other == endpointRoad) continue;
                var points = roads[other].pointsXZ;
                if (points == null || points.Count < 2) continue;
                for (var segment = 1; segment < points.Count; segment++)
                {
                    var distanceSq = DistanceToSegmentSq(endpoint, points[segment - 1], points[segment]);
                    if (distanceSq > toleranceSq) continue;
                    result.TIncidences++;
                    var key = PairKey(Math.Min(endpointRoad, other), Math.Max(endpointRoad, other));
                    if (!pairs.Add(key)) continue;
                    result.TLinks.Add(new JunctionLink
                    {
                        RoadA = endpointRoad,
                        RoadB = other,
                        Position = endpoint,
                        Distance = Mathf.Sqrt(distanceSq)
                    });
                }
            }
        }

        private static void FindCrossingLinks(
            IReadOnlyList<RoadPolyline> roads,
            int first,
            HashSet<long> pairs,
            JunctionDiagnostics result)
        {
            var a = roads[first]?.pointsXZ;
            if (a == null || a.Count < 2) return;
            for (var second = first + 1; second < roads.Count; second++)
            {
                var b = roads[second]?.pointsXZ;
                if (b == null || b.Count < 2) continue;
                for (var i = 1; i < a.Count; i++)
                {
                    for (var j = 1; j < b.Count; j++)
                    {
                        if (!TryCross(a[i - 1], a[i], b[j - 1], b[j], out var position)) continue;
                        result.XCrossings++;
                        if (!pairs.Add(PairKey(first, second))) continue;
                        result.XLinks.Add(new JunctionLink
                        {
                            RoadA = first,
                            RoadB = second,
                            Position = position,
                            Distance = 0f
                        });
                    }
                }
            }
        }

        private static bool TryCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 position)
        {
            position = default;
            var ab = b - a;
            var cd = d - c;
            var denominator = ab.x * cd.y - ab.y * cd.x;
            if (Mathf.Abs(denominator) < 1e-9f) return false;
            var delta = c - a;
            var t = (delta.x * cd.y - delta.y * cd.x) / denominator;
            var u = (delta.x * ab.y - delta.y * ab.x) / denominator;
            if (t <= 0f || t >= 1f || u <= 0f || u >= 1f) return false;
            position = a + ab * t;
            return true;
        }

        private static float DistanceToSegmentSq(Vector2 point, Vector2 a, Vector2 b)
        {
            var segment = b - a;
            var lengthSq = segment.sqrMagnitude;
            if (lengthSq < 1e-8f) return (point - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / lengthSq);
            return (point - (a + segment * t)).sqrMagnitude;
        }

        /// <summary>Union road indices that share a welded node in the built graph.</summary>
        private static int[] BuildRoadComponents(
            IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph,
            out bool[] active)
        {
            var parent = new int[roads.Count];
            for (var i = 0; i < parent.Length; i++) parent[i] = i;
            active = new bool[roads.Count];
            if (graph == null) return parent;
            for (var node = 0; node < graph.NodeCount; node++)
            {
                var trafficNode = graph.Nodes[node];
                var first = -1;
                for (var s = 0; s < trafficNode.LaneStarts.Count; s++)
                    first = ConnectLaneRoad(graph, trafficNode.LaneStarts[s], parent, active, first);
                for (var e = 0; e < trafficNode.LaneEnds.Count; e++)
                    first = ConnectLaneRoad(graph, trafficNode.LaneEnds[e], parent, active, first);
            }

            return parent;
        }

        private static int ConnectLaneRoad(
            TrafficLaneGraph graph,
            int laneId,
            int[] parent,
            bool[] active,
            int first)
        {
            if (!graph.IsValidLane(laneId)) return first;
            var road = graph.Lanes[laneId].RoadIndex;
            if (road < 0 || road >= parent.Length) return first;
            active[road] = true;
            if (first < 0) return road;
            Union(parent, first, road);
            return first;
        }

        private static int[] UnionPairs(int[] parent, params HashSet<long>[] pairSets)
        {
            var copy = (int[])parent.Clone();
            foreach (var pairs in pairSets)
            {
                foreach (var key in pairs)
                {
                    var a = (int)(key >> 32);
                    var b = (int)(key & 0xFFFFFFFF);
                    Union(copy, a, b);
                }
            }

            return copy;
        }

        private static void CountComponentJoins(
            IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph,
            JunctionDiagnostics result)
        {
            var parent = BuildRoadComponents(roads, graph, out var active);
            var roots = new int[roads.Count];
            for (var i = 0; i < roots.Length; i++) roots[i] = active[i] ? Find(parent, i) : -1;
            foreach (var link in result.TLinks)
                if (roots[link.RoadA] >= 0 && roots[link.RoadB] >= 0 && roots[link.RoadA] != roots[link.RoadB])
                    result.TPairsJoiningDifferentComponents++;
            foreach (var link in result.XLinks)
                if (roots[link.RoadA] >= 0 && roots[link.RoadB] >= 0 && roots[link.RoadA] != roots[link.RoadB])
                    result.XPairsJoiningDifferentComponents++;
        }

        private static int CountRoots(int[] parent, bool[] active)
        {
            var roots = new HashSet<int>();
            for (var i = 0; i < parent.Length; i++)
                if (active[i]) roots.Add(Find(parent, i));
            return roots.Count;
        }

        /// <summary>Undirected lane components: every lane joins its start and end node.</summary>
        private static int CountGraphComponents(TrafficLaneGraph graph)
        {
            if (graph == null || graph.NodeCount == 0) return 0;
            var parent = new int[graph.NodeCount];
            for (var i = 0; i < parent.Length; i++) parent[i] = i;
            for (var lane = 0; lane < graph.LaneCount; lane++)
            {
                var edge = graph.Lanes[lane];
                if (edge.StartNodeId < 0 || edge.EndNodeId < 0) continue;
                Union(parent, edge.StartNodeId, edge.EndNodeId);
            }

            var roots = new HashSet<int>();
            for (var node = 0; node < parent.Length; node++) roots.Add(Find(parent, node));
            return roots.Count;
        }

        private static int Find(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        private static void Union(int[] parent, int a, int b)
        {
            var rootA = Find(parent, a);
            var rootB = Find(parent, b);
            if (rootA == rootB) return;
            if (rootA < rootB) parent[rootB] = rootA;
            else parent[rootA] = rootB;
        }

        private static long PairKey(int a, int b) => ((long)a << 32) | (uint)b;

        /// <summary>
        ///     Closest distance between the graph's smallest road component and every other road, measured
        ///     vertex-to-segment in both directions. If this exceeds the 1 m T tolerance, no split could
        ///     ever join the island and it is a genuinely separate network in the source data.
        /// </summary>
        public static float SmallestComponentGap(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph)
        {
            var parent = BuildRoadComponents(roads, graph, out var active);
            var byRoot = new Dictionary<int, List<int>>();
            for (var i = 0; i < roads.Count; i++)
            {
                if (!active[i]) continue;
                var root = Find(parent, i);
                if (!byRoot.TryGetValue(root, out var group)) byRoot[root] = group = new List<int>();
                group.Add(i);
            }

            if (byRoot.Count < 2) return -1f;
            List<int> smallest = null;
            foreach (var group in byRoot.Values)
                if (smallest == null || group.Count < smallest.Count) smallest = group;

            var best = float.MaxValue;
            foreach (var road in smallest)
            {
                var points = roads[road]?.pointsXZ;
                if (points == null || points.Count < 2) continue;
                for (var other = 0; other < roads.Count; other++)
                {
                    if (!active[other] || Find(parent, other) == Find(parent, road)) continue;
                    var otherPoints = roads[other]?.pointsXZ;
                    if (otherPoints == null || otherPoints.Count < 2) continue;
                    best = Math.Min(best, MinVertexToPolyline(points, otherPoints));
                    best = Math.Min(best, MinVertexToPolyline(otherPoints, points));
                }
            }

            return best == float.MaxValue ? -1f : Mathf.Sqrt(best);
        }

        private static float MinVertexToPolyline(IReadOnlyList<Vector2> vertices, IReadOnlyList<Vector2> polyline)
        {
            var best = float.MaxValue;
            for (var i = 0; i < vertices.Count; i++)
                for (var s = 1; s < polyline.Count; s++)
                    best = Math.Min(best, DistanceToSegmentSq(vertices[i], polyline[s - 1], polyline[s]));
            return best;
        }
    }
}
