// Topology extraction plus independent partition oracles.
//
// The two builders weld road endpoints differently:
//   OLD  PolylineRoadGraphBuilder.cs:90-96 -> one node per quantised cell (RoundToInt(x * 2)),
//        i.e. a 0.5 m grid whose cell edges sit at x = 0.25 + 0.5 k.
//   OURS TrafficLaneGraphBuilder.Welding.cs:40-46,130-139 -> union-find over every endpoint pair
//        within WeldRadiusMeters (1.5 m), transitively.
//
// The oracles here re-derive both partitions from the raw polylines with no dependency on either
// builder, so "actual == predicted" is a real check of the builder, and the partition difference is
// what classifies a disagreement.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineCrosscheck
{
    internal sealed class Topology
    {
        public int NodeCount;
        public int ComponentCount;
        public int DeadEnds;
        public int Junctions;
        public int[] Degrees = Array.Empty<int>();
        public int EdgeCount;

        public string DegreeKey()
        {
            var copy = (int[])Degrees.Clone();
            Array.Sort(copy);
            return string.Join(",", copy);
        }

        public bool SameAs(Topology other)
        {
            return other != null
                   && NodeCount == other.NodeCount
                   && ComponentCount == other.ComponentCount
                   && DeadEnds == other.DeadEnds
                   && Junctions == other.Junctions
                   && DegreeKey() == other.DegreeKey();
        }

        public static string Differences(Topology a, Topology b)
        {
            var parts = new List<string>();
            if (a.NodeCount != b.NodeCount) parts.Add("nodes " + a.NodeCount + "!=" + b.NodeCount);
            if (a.DegreeKey() != b.DegreeKey()) parts.Add("degrees [" + a.DegreeKey() + "]!=[" + b.DegreeKey() + "]");
            if (a.ComponentCount != b.ComponentCount) parts.Add("components " + a.ComponentCount + "!=" + b.ComponentCount);
            if (a.DeadEnds != b.DeadEnds) parts.Add("deadEnds " + a.DeadEnds + "!=" + b.DeadEnds);
            if (a.Junctions != b.Junctions) parts.Add("junctions " + a.Junctions + "!=" + b.Junctions);
            return parts.Count == 0 ? "none" : string.Join("; ", parts);
        }

        public string Short()
        {
            return "nodes=" + NodeCount + " deg=[" + DegreeKey() + "] comps=" + ComponentCount +
                   " deadEnds=" + DeadEnds + " junctions=" + Junctions;
        }
    }

    internal sealed class UnionFind
    {
        private readonly int[] _parent;

        public UnionFind(int count)
        {
            _parent = new int[count];
            for (var i = 0; i < count; i++) _parent[i] = i;
        }

        public int Find(int index)
        {
            while (_parent[index] != index)
            {
                _parent[index] = _parent[_parent[index]];
                index = _parent[index];
            }

            return index;
        }

        public void Union(int a, int b)
        {
            var rootA = Find(a);
            var rootB = Find(b);
            if (rootA == rootB) return;
            if (rootA < rootB) _parent[rootB] = rootA;
            else _parent[rootA] = rootB;
        }

        public int[] Renumber()
        {
            var map = new Dictionary<int, int>();
            var result = new int[_parent.Length];
            for (var i = 0; i < _parent.Length; i++)
            {
                var root = Find(i);
                if (!map.TryGetValue(root, out var id))
                {
                    id = map.Count;
                    map[root] = id;
                }

                result[i] = id;
            }

            return result;
        }
    }

    internal static class TopologyBuilder
    {
        public static bool IsValidForOld(RoadPolyline road) =>
            road?.pointsXZ != null && road.pointsXZ.Count >= 2;

        /// <summary>Mirror of TrafficLaneGraphBuilder.TryCreateRoadPlan (Lanes.cs:33-58).</summary>
        public static bool AcceptedByOurs(RoadPolyline road, TrafficLaneGraphSettings settings)
        {
            if (!IsValidForOld(road)) return false;
            if (!settings.IncludesRoadClass(road.roadClass)) return false;
            var width = settings.ResolveRoadWidth(road);
            var laneCount = settings.ResolveLaneCount(width);
            if (laneCount < Mathf.Max(1, settings.MinimumLaneCount)) return false;
            var total = 0f;
            for (var i = 1; i < road.pointsXZ.Count; i++)
                total += Vector2.Distance(road.pointsXZ[i - 1], road.pointsXZ[i]);
            return total >= Mathf.Max(0.01f, settings.MinimumLaneLengthMeters);
        }

        /// <summary>Old builder's node identity: one node per RoundToInt(p * 2) cell.</summary>
        public static int[] PartitionByCells(IReadOnlyList<RoadPolyline> roads)
        {
            var keys = new Dictionary<(int, int), int>();
            var nodeOf = new int[roads.Count * 2];
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                nodeOf[r * 2] = NodeFor(points[0]);
                nodeOf[r * 2 + 1] = NodeFor(points[^1]);
            }

            return nodeOf;

            int NodeFor(Vector2 p)
            {
                var key = (Mathf.RoundToInt(p.x * 2f), Mathf.RoundToInt(p.y * 2f));
                if (keys.TryGetValue(key, out var id)) return id;
                id = keys.Count;
                keys[key] = id;
                return id;
            }
        }

        /// <summary>Ours: every endpoint pair within the radius, transitively (brute force = oracle).</summary>
        public static int[] PartitionByRadius(IReadOnlyList<RoadPolyline> roads, float radius)
        {
            var count = roads.Count * 2;
            var uf = new UnionFind(count);
            var radiusSq = radius * radius;
            var positions = new Vector2[count];
            for (var r = 0; r < roads.Count; r++)
            {
                positions[r * 2] = roads[r].pointsXZ[0];
                positions[r * 2 + 1] = roads[r].pointsXZ[^1];
            }

            for (var i = 0; i < count; i++)
            for (var j = i + 1; j < count; j++)
            {
                var dx = positions[i].x - positions[j].x;
                var dz = positions[i].y - positions[j].y;
                if (dx * dx + dz * dz <= radiusSq) uf.Union(i, j);
            }

            return uf.Renumber();
        }

        public static Topology FromPartition(IReadOnlyList<RoadPolyline> roads, int[] nodeOf)
        {
            var nodeCount = nodeOf.Length == 0 ? 0 : nodeOf.Max() + 1;
            var degrees = new int[nodeCount];
            var uf = new UnionFind(nodeCount);
            for (var r = 0; r < roads.Count; r++)
            {
                var a = nodeOf[r * 2];
                var b = nodeOf[r * 2 + 1];
                degrees[a]++;
                degrees[b]++;
                uf.Union(a, b);
            }

            return Summarise(degrees, uf, roads.Count);
        }

        public static Topology FromOld(GameplayRoadGraph graph, out List<string> issues)
        {
            issues = new List<string>();
            var nodes = graph.Nodes;
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i]?.id == null) continue;
                if (!index.ContainsKey(nodes[i].id)) index[nodes[i].id] = i;
            }

            var degrees = new int[nodes.Count];
            var uf = new UnionFind(nodes.Count);
            var edges = 0;
            foreach (var segment in graph.Segments)
            {
                if (segment == null)
                {
                    issues.Add("null segment");
                    continue;
                }

                if (!index.TryGetValue(segment.startNodeId ?? string.Empty, out var a) ||
                    !index.TryGetValue(segment.endNodeId ?? string.Empty, out var b))
                {
                    issues.Add("segment " + segment.id + " references an unknown node");
                    continue;
                }

                degrees[a]++;
                degrees[b]++;
                uf.Union(a, b);
                edges++;
            }

            return Summarise(degrees, uf, edges);
        }

        public static Topology FromOurs(TrafficLaneGraph graph, out HashSet<int> laneRoadIndices,
            out int degreeFieldMismatches, out List<string> issues)
        {
            issues = new List<string>();
            laneRoadIndices = new HashSet<int>();
            degreeFieldMismatches = 0;
            var nodeCount = graph.NodeCount;
            var degrees = new int[nodeCount];
            var uf = new UnionFind(nodeCount);
            var pairs = new Dictionary<int, (int Start, int End)>();
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                laneRoadIndices.Add(lane.RoadIndex);
                if (!pairs.ContainsKey(lane.RoadIndex)) pairs[lane.RoadIndex] = (lane.StartNodeId, lane.EndNodeId);
                if (lane.StartNodeId < 0 || lane.StartNodeId >= nodeCount ||
                    lane.EndNodeId < 0 || lane.EndNodeId >= nodeCount)
                {
                    issues.Add("lane " + lane.Id + " has an invalid node id");
                }
            }

            foreach (var pair in pairs)
            {
                var a = pair.Value.Start;
                var b = pair.Value.End;
                if (a < 0 || a >= nodeCount || b < 0 || b >= nodeCount) continue;
                degrees[a]++;
                degrees[b]++;
                uf.Union(a, b);
            }

            for (var i = 0; i < nodeCount; i++)
                if (graph.Nodes[i].Degree != degrees[i])
                    degreeFieldMismatches++;

            return Summarise(degrees, uf, pairs.Count);
        }

        private static Topology Summarise(int[] degrees, UnionFind uf, int edges)
        {
            var roots = new HashSet<int>();
            var deadEnds = 0;
            var junctions = 0;
            for (var i = 0; i < degrees.Length; i++)
            {
                roots.Add(uf.Find(i));
                if (degrees[i] == 1) deadEnds++;
                if (degrees[i] >= 3) junctions++;
            }

            return new Topology
            {
                NodeCount = degrees.Length,
                Degrees = degrees,
                ComponentCount = roots.Count,
                DeadEnds = deadEnds,
                Junctions = junctions,
                EdgeCount = edges
            };
        }
    }
}
