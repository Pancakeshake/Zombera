using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: a road-point graph with removable segments, for bounded shortest-path checks.
    public static partial class CityLotFlow
    {
        private const float LotlessJoinCellMeters = 64f;

        private sealed class LotlessGraph
        {
            private struct Edge
            {
                public int A;
                public int B;
                public float Cost;
                public int OwnerRoad;
                public int OwnerSegment;
            }

            private struct SegmentRef
            {
                public int Road;
                public int Segment;
                public Vector2 A;
                public Vector2 B;
            }

            private readonly List<RoadPolyline> _roads;
            private readonly int[] _start;
            private readonly bool[][] _removed;
            private readonly List<Edge> _edges = new();
            private readonly List<int>[] _adjacency;

            private readonly Dictionary<long, List<(float Along, int Node, float Gap)>> _alongSegment = new();

            public LotlessGraph(List<RoadPolyline> roads)
            {
                _roads = roads;
                _start = new int[roads.Count];
                _removed = new bool[roads.Count][];
                var nodes = 0;
                for (var r = 0; r < roads.Count; r++)
                {
                    _start[r] = nodes;
                    var count = roads[r].pointsXZ?.Count ?? 0;
                    nodes += count;
                    _removed[r] = new bool[count];
                }

                _adjacency = new List<int>[nodes];
                for (var n = 0; n < nodes; n++)
                    _adjacency[n] = new List<int>(4);
                AddJunctionEdges(AddSegments());
                ChainSegmentJunctions();
            }

            // Ends meeting one segment are linked along it, so a T-junction mid-segment is not routed via the segment's endpoints.
            private void ChainSegmentJunctions()
            {
                foreach (var pair in _alongSegment)
                    ChainAlong((int)(pair.Key >> 32), (int)(pair.Key & 0xffffffffL), pair.Value);
            }

            private void ChainAlong(int road, int segment, List<(float Along, int Node, float Gap)> list)
            {
                list.Sort((left, right) => left.Along.CompareTo(right.Along));
                for (var i = 1; i < list.Count; i++)
                    AddEdge(list[i - 1].Node, list[i].Node, list[i].Along - list[i - 1].Along + list[i - 1].Gap + list[i].Gap,
                        road, segment);
            }

            public int NodeOf(int road, int point) => _start[road] + point;

            public void SetRemoved(int road, int segment, bool removed)
            {
                if (road < 0 || road >= _removed.Length || segment < 0 || segment >= _removed[road].Length)
                    return;
                _removed[road][segment] = removed;
            }

            public bool Within(int fromNode, int toNode, float cutoff)
            {
                if (fromNode == toNode)
                    return true;
                var best = new float[_adjacency.Length];
                for (var i = 0; i < best.Length; i++)
                    best[i] = float.MaxValue;
                var queue = new SortedSet<(float, int)>();
                best[fromNode] = 0f;
                queue.Add((0f, fromNode));
                while (queue.Count > 0)
                {
                    var next = queue.Min;
                    queue.Remove(next);
                    if (next.Item2 == toNode)
                        return true;
                    if (next.Item1 > cutoff)
                        return false;
                    Relax(next.Item1, next.Item2, best, queue, cutoff);
                }

                return false;
            }

            private List<SegmentRef> AddSegments()
            {
                var segments = new List<SegmentRef>();
                for (var r = 0; r < _roads.Count; r++)
                {
                    var points = _roads[r].pointsXZ;
                    if (points == null)
                        continue;
                    for (var s = 1; s < points.Count; s++)
                    {
                        segments.Add(new SegmentRef { Road = r, Segment = s, A = points[s - 1], B = points[s] });
                        AddEdge(NodeOf(r, s - 1), NodeOf(r, s),
                            Vector2.Distance(points[s - 1], points[s]), r, s);
                    }
                }

                return segments;
            }

            private void AddJunctionEdges(List<SegmentRef> segments)
            {
                var cells = new Dictionary<long, List<int>>();
                for (var i = 0; i < segments.Count; i++)
                    AddToGrid(cells, segments[i], i);
                for (var r = 0; r < _roads.Count; r++)
                    AddRoadEndJunctions(r, cells, segments);
            }

            private static void AddToGrid(Dictionary<long, List<int>> cells, SegmentRef segment, int index)
            {
                var bounds = Expanded(SegmentBounds(segment.A, segment.B), RoadJoinMeters);
                var x0 = Mathf.FloorToInt(bounds.xMin / LotlessJoinCellMeters);
                var x1 = Mathf.FloorToInt(bounds.xMax / LotlessJoinCellMeters);
                var z0 = Mathf.FloorToInt(bounds.yMin / LotlessJoinCellMeters);
                var z1 = Mathf.FloorToInt(bounds.yMax / LotlessJoinCellMeters);
                for (var x = x0; x <= x1; x++)
                for (var z = z0; z <= z1; z++)
                {
                    var key = ((long)x << 32) ^ (uint)z;
                    if (!cells.TryGetValue(key, out var list))
                        cells[key] = list = new List<int>(4);
                    list.Add(index);
                }
            }

            private void AddRoadEndJunctions(int road, Dictionary<long, List<int>> cells, List<SegmentRef> segments)
            {
                var points = _roads[road].pointsXZ;
                if (points == null || points.Count < 2)
                    return;
                AddEndJunctions(road, 0, points[0], cells, segments);
                AddEndJunctions(road, points.Count - 1, points[points.Count - 1], cells, segments);
            }

            private void AddEndJunctions(int road, int point, Vector2 end,
                Dictionary<long, List<int>> cells, List<SegmentRef> segments)
            {
                var x = Mathf.FloorToInt(end.x / LotlessJoinCellMeters);
                var z = Mathf.FloorToInt(end.y / LotlessJoinCellMeters);
                for (var dx = -1; dx <= 1; dx++)
                for (var dz = -1; dz <= 1; dz++)
                {
                    var key = ((long)(x + dx) << 32) ^ (uint)(z + dz);
                    if (!cells.TryGetValue(key, out var list))
                        continue;
                    for (var i = 0; i < list.Count; i++)
                        AddSegmentJunctions(road, point, end, segments[list[i]]);
                }
            }

            private void AddSegmentJunctions(int endRoad, int endPoint, Vector2 end,
                SegmentRef segment)
            {
                if (segment.Road == endRoad || PointSegmentDistance(end, segment.A, segment.B) > RoadJoinMeters)
                    return;
                var delta = segment.B - segment.A;
                var lengthSquared = delta.sqrMagnitude;
                var length = Mathf.Sqrt(lengthSquared);
                var t = lengthSquared <= 1e-6f
                    ? 0f
                    : Mathf.Clamp01(Vector2.Dot(end - segment.A, delta) / lengthSquared);
                var gap = Vector2.Distance(end, segment.A + delta * t);
                var endNode = NodeOf(endRoad, endPoint);
                AddEdge(endNode, NodeOf(segment.Road, segment.Segment - 1), gap + t * length,
                    segment.Road, segment.Segment);
                AddEdge(endNode, NodeOf(segment.Road, segment.Segment), gap + (1f - t) * length,
                    segment.Road, segment.Segment);
                var key = ((long)segment.Road << 32) | (uint)segment.Segment;
                if (!_alongSegment.TryGetValue(key, out var along))
                    _alongSegment[key] = along = new List<(float Along, int Node, float Gap)>();
                along.Add((t * length, endNode, gap));
            }

            private void AddEdge(int a, int b, float cost, int ownerRoad, int ownerSegment)
            {
                var index = _edges.Count;
                _edges.Add(new Edge
                {
                    A = a,
                    B = b,
                    Cost = cost,
                    OwnerRoad = ownerRoad,
                    OwnerSegment = ownerSegment
                });
                _adjacency[a].Add(index);
                _adjacency[b].Add(index);
            }

            private void Relax(float distance, int node, float[] best, SortedSet<(float, int)> queue, float cutoff)
            {
                var edges = _adjacency[node];
                for (var i = 0; i < edges.Count; i++)
                    RelaxEdge(_edges[edges[i]], node, distance, best, queue, cutoff);
            }

            private void RelaxEdge(Edge edge, int node, float distance, float[] best,
                SortedSet<(float, int)> queue, float cutoff)
            {
                if (!Usable(edge))
                    return;
                var other = edge.A == node ? edge.B : edge.A;
                var candidate = distance + edge.Cost;
                if (candidate > cutoff || candidate >= best[other])
                    return;
                if (best[other] < float.MaxValue)
                    queue.Remove((best[other], other));
                best[other] = candidate;
                queue.Add((candidate, other));
            }

            private bool Usable(Edge edge) =>
                !_removed[edge.OwnerRoad][edge.OwnerSegment]; // a junction edge only links points within RoadJoinMeters, so it stays usable
        }
    }
}
