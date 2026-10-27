// Graph statistics, endpoint-gap histogram and weld-cluster reconstruction for the replay report.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineReplay
{
    internal sealed class WeldStats
    {
        public float Radius;
        public bool Split;
        public int RoadsIn;
        public int VehicleRoads;
        public int KeptRoads;
        public int DroppedDuplicates;
        public int Lanes;
        public int Nodes;
        public int Junctions;
        public int DeadEnds;
        public int OrphanLanes;
        public int StrandedLanes;
        public int OversizedClusters;
        public double MaxClusterDiameter;
        public int ReachableLanes;
        public int ReachSeedLane;
        public double ReachablePercent;
        public double BuildMs;
        public TrafficLaneGraph Graph;
        public readonly List<WeldCluster> Oversized = new();
        public readonly SortedDictionary<int, int> DegreeHistogram = new();
        public readonly List<ComponentSummary> Components = new();

        // Directionality diagnostics (not part of the brief's list, but they explain the gate number).
        public int DirectedEdges;
        public int LanesWithoutSuccessors;
        public int MiswiredSuccessorEdges;
        public int LargestStrongComponent;
        public int StrongComponentCount;
        public int LargestUndirectedComponentLanes;
        public int UndirectedComponentCount;
        public readonly List<int> UndirectedLaneSizes = new();
    }

    internal sealed class ComponentSummary
    {
        public int LaneCount;
        public Vector2 Centroid;
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;
        public readonly List<int> RoadIndices = new();
    }

    internal sealed class WeldCluster
    {
        public Vector2 Centroid;
        public double Diameter;
        public int EndpointCount;
    }

    internal sealed class GapBin
    {
        public double Low;
        public double High;
        public int Count;
    }

    internal static class GraphStats
    {
        public const double GapLimitMeters = 3.0;
        public const double GapBinMeters = 0.25;

        public static WeldStats Measure(IReadOnlyList<RoadPolyline> roads, float weldRadius, bool splitAtJunctions = true)
        {
            var settings = new TrafficLaneGraphSettings
            {
                WeldRadiusMeters = weldRadius,
                SplitAtJunctions = splitAtJunctions
            };
            var watch = Stopwatch.StartNew();
            var graph = TrafficLaneGraphBuilder.Build(roads, settings);
            watch.Stop();

            var stats = new WeldStats
            {
                Radius = weldRadius,
                Split = splitAtJunctions,
                RoadsIn = roads.Count,
                VehicleRoads = CountVehicleRoads(roads, settings),
                Graph = graph,
                Lanes = graph.LaneCount,
                Nodes = graph.NodeCount,
                DroppedDuplicates = graph.DroppedDuplicateRoadCount,
                OrphanLanes = graph.CountOrphanLanes(),
                StrandedLanes = graph.StrandedLaneCount,
                OversizedClusters = graph.OversizedClusterCount,
                MaxClusterDiameter = graph.MaxClusterDiameterMeters,
                BuildMs = watch.Elapsed.TotalMilliseconds
            };
            stats.KeptRoads = stats.VehicleRoads - stats.DroppedDuplicates;
            stats.Junctions = CountNodes(graph, minimumDegree: 3);
            stats.DeadEnds = CountNodes(graph, maximumDegree: 1);
            CountDegrees(graph, stats);
            MeasureReachability(stats);
            MeasureDirectionality(graph, stats);
            FindOversizedClusters(roads, settings, stats);
            return stats;
        }

        /// <summary>Wall time of the real builder only, used for the n-log-n scaling check.</summary>
        public static double BuildMilliseconds(IReadOnlyList<RoadPolyline> roads)
        {
            var settings = new TrafficLaneGraphSettings();
            var watch = Stopwatch.StartNew();
            TrafficLaneGraphBuilder.Build(roads, settings);
            watch.Stop();
            return watch.Elapsed.TotalMilliseconds;
        }

        private static void CountDegrees(TrafficLaneGraph graph, WeldStats stats)
        {
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var degree = graph.Nodes[i].Degree;
                stats.DegreeHistogram.TryGetValue(degree, out var count);
                stats.DegreeHistogram[degree] = count + 1;
            }
        }

        private static void MeasureDirectionality(TrafficLaneGraph graph, WeldStats stats)
        {
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.Successors.Count == 0) stats.LanesWithoutSuccessors++;
                stats.DirectedEdges += lane.Successors.Count;
                foreach (var successor in lane.Successors)
                {
                    var target = graph.Lanes[successor.LaneId];
                    if (target.StartNodeId != lane.EndNodeId) stats.MiswiredSuccessorEdges++;
                }
            }

            stats.LargestUndirectedComponentLanes = LargestUndirectedComponent(graph, stats);
            MeasureStrongComponents(graph, stats);
        }

        private static int LargestUndirectedComponent(TrafficLaneGraph graph, WeldStats stats)
        {
            var parent = new int[graph.NodeCount];
            for (var i = 0; i < parent.Length; i++) parent[i] = i;
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.StartNodeId < 0 || lane.EndNodeId < 0) continue;
                Union(parent, lane.StartNodeId, lane.EndNodeId);
            }

            var laneCounts = new Dictionary<int, int>();
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.StartNodeId < 0) continue;
                var root = Find(parent, lane.StartNodeId);
                laneCounts.TryGetValue(root, out var count);
                laneCounts[root] = count + 1;
            }

            var largest = 0;
            foreach (var count in laneCounts.Values)
            {
                largest = Math.Max(largest, count);
                stats.UndirectedLaneSizes.Add(count);
            }

            stats.UndirectedLaneSizes.Sort();
            stats.UndirectedLaneSizes.Reverse();
            stats.UndirectedComponentCount = laneCounts.Count;
            BuildComponentSummaries(graph, parent, stats);
            return largest;
        }

        /// <summary>Coordinates of every component, so a remaining island can be named rather than counted.</summary>
        private static void BuildComponentSummaries(TrafficLaneGraph graph, int[] parent, WeldStats stats)
        {
            var byRoot = new Dictionary<int, ComponentSummary>();
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.StartNodeId < 0) continue;
                var root = Find(parent, lane.StartNodeId);
                if (!byRoot.TryGetValue(root, out var summary))
                {
                    summary = new ComponentSummary
                    {
                        MinX = float.MaxValue, MaxX = float.MinValue,
                        MinZ = float.MaxValue, MaxZ = float.MinValue
                    };
                    byRoot[root] = summary;
                }

                summary.LaneCount++;
                AccumulateBounds(summary, lane);
                if (summary.RoadIndices.Count < 6 && !summary.RoadIndices.Contains(lane.RoadIndex))
                    summary.RoadIndices.Add(lane.RoadIndex);
            }

            foreach (var summary in byRoot.Values) stats.Components.Add(summary);
            stats.Components.Sort((a, b) => b.LaneCount.CompareTo(a.LaneCount));
        }

        private static void AccumulateBounds(ComponentSummary summary, TrafficLane lane)
        {
            var sumX = 0f;
            var sumZ = 0f;
            for (var i = 0; i < lane.Points.Length; i++)
            {
                var point = lane.Points[i];
                sumX += point.x;
                sumZ += point.z;
                summary.MinX = Math.Min(summary.MinX, point.x);
                summary.MaxX = Math.Max(summary.MaxX, point.x);
                summary.MinZ = Math.Min(summary.MinZ, point.z);
                summary.MaxZ = Math.Max(summary.MaxZ, point.z);
            }

            if (lane.Points.Length == 0) return;
            summary.Centroid = new Vector2(
                (summary.Centroid.x * (summary.LaneCount - 1) + sumX / lane.Points.Length) / summary.LaneCount,
                (summary.Centroid.y * (summary.LaneCount - 1) + sumZ / lane.Points.Length) / summary.LaneCount);
        }

        /// <summary>Iterative Kosaraju over the lane successor graph, to separate "split network" from "broken turns".</summary>
        private static void MeasureStrongComponents(TrafficLaneGraph graph, WeldStats stats)
        {
            var count = graph.LaneCount;
            var visited = new bool[count];
            var order = new List<int>(count);
            var stack = new Stack<(int lane, int edge)>();
            for (var start = 0; start < count; start++)
            {
                if (visited[start]) continue;
                visited[start] = true;
                stack.Push((start, 0));
                while (stack.Count > 0)
                {
                    var (lane, edge) = stack.Pop();
                    var successors = graph.Lanes[lane].Successors;
                    if (edge < successors.Count)
                    {
                        stack.Push((lane, edge + 1));
                        var next = successors[edge].LaneId;
                        if (visited[next]) continue;
                        visited[next] = true;
                        stack.Push((next, 0));
                        continue;
                    }

                    order.Add(lane);
                }
            }

            var reverse = new List<int>[count];
            for (var i = 0; i < count; i++)
            {
                foreach (var successor in graph.Lanes[i].Successors)
                {
                    (reverse[successor.LaneId] ??= new List<int>(2)).Add(i);
                }
            }

            var component = new int[count];
            for (var i = 0; i < count; i++) component[i] = -1;
            var largest = 0;
            var components = 0;
            for (var i = order.Count - 1; i >= 0; i--)
            {
                var start = order[i];
                if (component[start] >= 0) continue;
                var size = 0;
                var walk = new Stack<int>();
                walk.Push(start);
                component[start] = components;
                while (walk.Count > 0)
                {
                    var lane = walk.Pop();
                    size++;
                    if (reverse[lane] == null) continue;
                    foreach (var previous in reverse[lane])
                    {
                        if (component[previous] >= 0) continue;
                        component[previous] = components;
                        walk.Push(previous);
                    }
                }

                components++;
                largest = Math.Max(largest, size);
            }

            stats.LargestStrongComponent = largest;
            stats.StrongComponentCount = components;
        }

        /// <summary>Mirrors TrafficLaneGraphBuilder.TryCreateRoadPlan's filter (internal, so not callable).</summary>
        public static int CountVehicleRoads(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraphSettings settings)
        {
            var count = 0;
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                if (!settings.IncludesRoadClass(road.roadClass)) continue;
                var width = settings.ResolveRoadWidth(road);
                if (settings.ResolveLaneCount(width) < Mathf.Max(1, settings.MinimumLaneCount)) continue;
                var length = 0f;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    length += Vector2.Distance(road.pointsXZ[i - 1], road.pointsXZ[i]);
                if (length < Mathf.Max(0.01f, settings.MinimumLaneLengthMeters)) continue;
                count++;
            }

            return count;
        }

        private static int CountNodes(TrafficLaneGraph graph, int minimumDegree = -1, int maximumDegree = -1)
        {
            var count = 0;
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var degree = graph.Nodes[i].Degree;
                if (minimumDegree >= 0 && degree < minimumDegree) continue;
                if (maximumDegree >= 0 && degree > maximumDegree) continue;
                count++;
            }

            return count;
        }

        private static void MeasureReachability(WeldStats stats)
        {
            var best = 0;
            var bestLane = -1;
            for (var lane = 0; lane < stats.Lanes; lane++)
            {
                var reach = stats.Graph.ComputeReachability(lane);
                if (reach <= best) continue;
                best = reach;
                bestLane = lane;
            }

            stats.ReachableLanes = best;
            stats.ReachSeedLane = bestLane;
            stats.ReachablePercent = stats.Lanes > 0 ? 100.0 * best / stats.Lanes : 0.0;
        }

        /// <summary>
        ///     Rebuilds the welder's endpoint clusters with the same union-find rule, so an oversized cluster can be
        ///     drawn at its centroid (the graph exposes only the count and the largest diameter).
        /// </summary>
        private static void FindOversizedClusters(
            IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraphSettings settings,
            WeldStats stats)
        {
            var points = new List<Vector2>(roads.Count * 2);
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                if (!settings.IncludesRoadClass(road.roadClass)) continue;
                var width = settings.ResolveRoadWidth(road);
                if (settings.ResolveLaneCount(width) < Mathf.Max(1, settings.MinimumLaneCount)) continue;
                points.Add(road.pointsXZ[0]);
                points.Add(road.pointsXZ[^1]);
            }

            var radius = Mathf.Max(0.05f, settings.WeldRadiusMeters);
            var radiusSq = radius * radius;
            var parent = new int[points.Count];
            for (var i = 0; i < parent.Length; i++) parent[i] = i;

            var cellSize = Mathf.Max(0.05f, settings.WeldRadiusMeters);
            var cells = new Dictionary<long, List<int>>();
            for (var i = 0; i < points.Count; i++)
            {
                var key = CellKey(Mathf.FloorToInt(points[i].x / cellSize), Mathf.FloorToInt(points[i].y / cellSize));
                if (!cells.TryGetValue(key, out var bucket))
                {
                    bucket = new List<int>(4);
                    cells[key] = bucket;
                }

                bucket.Add(i);
            }

            for (var i = 0; i < points.Count; i++) UnionNeighbours(parent, points, cells, i, radiusSq, cellSize);
            var clusters = GroupByRoot(parent, points.Count);
            foreach (var cluster in clusters.Values)
            {
                var measured = MeasureCluster(cluster, points);
                if (measured.Diameter <= radius) continue;
                stats.Oversized.Add(measured);
            }
        }

        private static void UnionNeighbours(
            int[] parent,
            List<Vector2> points,
            Dictionary<long, List<int>> cells,
            int index,
            float radiusSq,
            float cellSize)
        {
            var position = points[index];
            var cellX = Mathf.FloorToInt(position.x / cellSize);
            var cellZ = Mathf.FloorToInt(position.y / cellSize);
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (!cells.TryGetValue(CellKey(cellX + dx, cellZ + dz), out var bucket)) continue;
                    foreach (var other in bucket)
                    {
                        if (other <= index) continue;
                        if ((points[other] - position).sqrMagnitude > radiusSq) continue;
                        Union(parent, index, other);
                    }
                }
            }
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

        private static Dictionary<int, List<int>> GroupByRoot(int[] parent, int count)
        {
            var groups = new Dictionary<int, List<int>>();
            for (var i = 0; i < count; i++)
            {
                var root = Find(parent, i);
                if (!groups.TryGetValue(root, out var group))
                {
                    group = new List<int>(4);
                    groups[root] = group;
                }

                group.Add(i);
            }

            return groups;
        }

        private static WeldCluster MeasureCluster(List<int> cluster, List<Vector2> points)
        {
            var sum = Vector2.zero;
            var maxSq = 0f;
            for (var i = 0; i < cluster.Count; i++)
            {
                var a = points[cluster[i]];
                sum += a;
                for (var j = i + 1; j < cluster.Count; j++)
                {
                    var distanceSq = (a - points[cluster[j]]).sqrMagnitude;
                    if (distanceSq > maxSq) maxSq = distanceSq;
                }
            }

            return new WeldCluster
            {
                Centroid = sum / cluster.Count,
                Diameter = Math.Sqrt(maxSq),
                EndpointCount = cluster.Count
            };
        }

        private static long CellKey(int x, int z) => ((long)x << 32) | (uint)z;

        public static List<GapBin> GapHistogram(IReadOnlyList<RoadPolyline> roads)
        {
            var bins = new List<GapBin>();
            for (var i = 0; i < (int)(GapLimitMeters / GapBinMeters); i++)
                bins.Add(new GapBin { Low = i * GapBinMeters, High = (i + 1) * GapBinMeters });

            var endpoints = new List<Vector2>(roads.Count * 2);
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                endpoints.Add(road.pointsXZ[0]);
                endpoints.Add(road.pointsXZ[^1]);
            }

            for (var i = 0; i < roads.Count; i++)
            {
                if (roads[i]?.pointsXZ == null || roads[i].pointsXZ.Count < 2) continue;
                var a = new[] { roads[i].pointsXZ[0], roads[i].pointsXZ[^1] };
                for (var j = i + 1; j < roads.Count; j++)
                {
                    if (roads[j]?.pointsXZ == null || roads[j].pointsXZ.Count < 2) continue;
                    var b = new[] { roads[j].pointsXZ[0], roads[j].pointsXZ[^1] };
                    for (var ea = 0; ea < 2; ea++)
                    {
                        for (var eb = 0; eb < 2; eb++)
                        {
                            var distance = Vector2.Distance(a[ea], b[eb]);
                            if (distance > GapLimitMeters) continue;
                            var bin = Math.Min(bins.Count - 1, (int)(distance / GapBinMeters));
                            bins[bin].Count++;
                        }
                    }
                }
            }

            return bins;
        }
    }
}
