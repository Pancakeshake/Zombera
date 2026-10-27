using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    // Two-pass endpoint welding: union-find clustering over a 3x3 spatial hash, then one node per cluster.
    public static partial class TrafficLaneGraphBuilder
    {
        private readonly struct EndpointRef
        {
            public int RoadIndex { get; }
            public bool AtEnd { get; }
            public Vector2 Position { get; }

            public EndpointRef(int roadIndex, bool atEnd, Vector2 position)
            {
                RoadIndex = roadIndex;
                AtEnd = atEnd;
                Position = position;
            }
        }

        /// <summary>
        ///     Welds endpoints into shared nodes in two passes so the result cannot depend on input order:
        ///     every endpoint is collected first, union-find merges every pair within the weld radius, and
        ///     each resulting cluster becomes one node at its centroid. Node ids are assigned in
        ///     lexicographic order of each cluster's minimum endpoint, so ids are deterministic too.
        /// </summary>
        private sealed class EndpointWelder
        {
            private readonly float _cellSize;
            private readonly float _radiusSq;
            private readonly float _surfaceHeight;
            private readonly List<EndpointRef> _endpoints = new();
            private readonly Dictionary<long, List<int>> _cells = new();
            private TrafficNode[] _nodes = Array.Empty<TrafficNode>();
            private int _oversizedClusterCount;
            private float _maxClusterDiameterMeters;

            public EndpointWelder(float weldRadiusMeters, float surfaceHeightMeters)
            {
                // One cell per weld radius keeps every candidate pair inside the 3x3 neighbour block.
                _cellSize = Mathf.Max(0.05f, weldRadiusMeters);
                _radiusSq = _cellSize * _cellSize;
                _surfaceHeight = surfaceHeightMeters;
            }

            public TrafficNode[] NodesArray => _nodes;

            /// <summary>
            ///     Clusters whose diameter exceeds the weld radius, i.e. any chaining beyond a single
            ///     radius. Transitive merges can reach much further than one radius even though every
            ///     individual pair was legal.
            /// </summary>
            public int OversizedClusterCount => _oversizedClusterCount;

            /// <summary>Largest pairwise endpoint distance inside any welded cluster (0 when no cluster).</summary>
            public float MaxClusterDiameterMeters => _maxClusterDiameterMeters;

            public void Weld(List<RoadPlan> roads)
            {
                _endpoints.Clear();
                _cells.Clear();
                _oversizedClusterCount = 0;
                _maxClusterDiameterMeters = 0f;
                _nodes = Array.Empty<TrafficNode>();

                CollectEndpoints(roads);
                var parent = BuildClusters();
                var clusters = GroupClusters(parent);
                clusters.Sort(CompareClusters);
                CreateNodes(roads, clusters);
            }

            public void AttachLane(TrafficLane lane)
            {
                if (lane.StartNodeId >= 0 && lane.StartNodeId < _nodes.Length)
                    _nodes[lane.StartNodeId].LaneStarts.Add(lane.Id);
                if (lane.EndNodeId >= 0 && lane.EndNodeId < _nodes.Length)
                    _nodes[lane.EndNodeId].LaneEnds.Add(lane.Id);
            }

            private void CollectEndpoints(List<RoadPlan> roads)
            {
                for (var i = 0; i < roads.Count; i++)
                {
                    var points = roads[i].Road.pointsXZ;
                    AddEndpoint(i, false, points[0]);
                    AddEndpoint(i, true, points[^1]);
                }
            }

            private void AddEndpoint(int roadIndex, bool atEnd, Vector2 position)
            {
                var index = _endpoints.Count;
                _endpoints.Add(new EndpointRef(roadIndex, atEnd, position));

                var cellX = Mathf.FloorToInt(position.x / _cellSize);
                var cellZ = Mathf.FloorToInt(position.y / _cellSize);
                var key = CellKey(cellX, cellZ);
                if (!_cells.TryGetValue(key, out var bucket))
                {
                    bucket = new List<int>(4);
                    _cells[key] = bucket;
                }

                bucket.Add(index);
            }

            private int[] BuildClusters()
            {
                var parent = new int[_endpoints.Count];
                for (var i = 0; i < parent.Length; i++) parent[i] = i;

                for (var i = 0; i < _endpoints.Count; i++)
                {
                    UnionNeighbourCells(parent, i);
                }

                return parent;
            }

            private void UnionNeighbourCells(int[] parent, int endpointIndex)
            {
                var position = _endpoints[endpointIndex].Position;
                var cellX = Mathf.FloorToInt(position.x / _cellSize);
                var cellZ = Mathf.FloorToInt(position.y / _cellSize);
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (!_cells.TryGetValue(CellKey(cellX + dx, cellZ + dz), out var bucket)) continue;
                        UnionBucket(parent, endpointIndex, bucket);
                    }
                }
            }

            private void UnionBucket(int[] parent, int endpointIndex, List<int> bucket)
            {
                for (var b = 0; b < bucket.Count; b++)
                {
                    var other = bucket[b];
                    if (other <= endpointIndex) continue;
                    if (EndpointDistanceSq(endpointIndex, other) > _radiusSq) continue;
                    Union(parent, endpointIndex, other);
                }
            }

            private float EndpointDistanceSq(int first, int second)
            {
                var a = _endpoints[first].Position;
                var b = _endpoints[second].Position;
                var dx = a.x - b.x;
                var dz = a.y - b.y;
                return dx * dx + dz * dz;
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

            private static void Union(int[] parent, int first, int second)
            {
                var rootA = Find(parent, first);
                var rootB = Find(parent, second);
                if (rootA == rootB) return;
                if (rootA < rootB) parent[rootB] = rootA;
                else parent[rootA] = rootB;
            }

            private List<List<int>> GroupClusters(int[] parent)
            {
                var byRoot = new Dictionary<int, List<int>>();
                var clusters = new List<List<int>>();
                for (var i = 0; i < parent.Length; i++)
                {
                    var root = Find(parent, i);
                    if (!byRoot.TryGetValue(root, out var cluster))
                    {
                        cluster = new List<int>(4);
                        byRoot[root] = cluster;
                        clusters.Add(cluster);
                    }

                    cluster.Add(i);
                }

                return clusters;
            }

            private int CompareClusters(List<int> first, List<int> second)
            {
                var a = MinEndpoint(first);
                var b = MinEndpoint(second);
                var compare = a.x.CompareTo(b.x);
                if (compare != 0) return compare;
                compare = a.y.CompareTo(b.y);
                return compare != 0 ? compare : first[0].CompareTo(second[0]);
            }

            private Vector2 MinEndpoint(List<int> cluster)
            {
                var best = _endpoints[cluster[0]].Position;
                for (var i = 1; i < cluster.Count; i++)
                {
                    var position = _endpoints[cluster[i]].Position;
                    if (position.x > best.x) continue;
                    if (position.x == best.x && position.y >= best.y) continue;
                    best = position;
                }

                return best;
            }

            private void CreateNodes(List<RoadPlan> roads, List<List<int>> clusters)
            {
                _nodes = new TrafficNode[clusters.Count];
                for (var id = 0; id < clusters.Count; id++)
                {
                    var cluster = clusters[id];
                    _nodes[id] = new TrafficNode(id, ComputeCentroid(cluster)) { Degree = cluster.Count };
                    AttachClusterRoads(roads, cluster, id);
                    MeasureCluster(cluster);
                }
            }

            private void AttachClusterRoads(List<RoadPlan> roads, List<int> cluster, int nodeId)
            {
                for (var i = 0; i < cluster.Count; i++)
                {
                    var endpoint = _endpoints[cluster[i]];
                    var plan = roads[endpoint.RoadIndex];
                    if (endpoint.AtEnd) plan.EndNodeId = nodeId;
                    else plan.StartNodeId = nodeId;
                }
            }

            private Vector3 ComputeCentroid(List<int> cluster)
            {
                var x = 0f;
                var z = 0f;
                for (var i = 0; i < cluster.Count; i++)
                {
                    var position = _endpoints[cluster[i]].Position;
                    x += position.x;
                    z += position.y;
                }

                var inverse = 1f / cluster.Count;
                return new Vector3(x * inverse, _surfaceHeight, z * inverse);
            }

            private void MeasureCluster(List<int> cluster)
            {
                var maxSq = 0f;
                for (var i = 0; i < cluster.Count; i++)
                {
                    for (var j = i + 1; j < cluster.Count; j++)
                    {
                        var distanceSq = EndpointDistanceSq(cluster[i], cluster[j]);
                        if (distanceSq > maxSq) maxSq = distanceSq;
                    }
                }

                var diameter = Mathf.Sqrt(maxSq);
                if (diameter > _maxClusterDiameterMeters) _maxClusterDiameterMeters = diameter;
                if (diameter > _cellSize) _oversizedClusterCount++;
            }

            private static long CellKey(int x, int z)
            {
                return ((long)x << 32) | (uint)z;
            }
        }
    }
}
