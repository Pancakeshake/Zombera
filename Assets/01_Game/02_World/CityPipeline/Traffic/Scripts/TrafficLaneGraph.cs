using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Immutable pure-data traffic lane graph: two lanes per vehicle road (one per direction), welded
    ///     junction/dead-end nodes, per-lane turn successors and a uniform-grid index for nearest-lane
    ///     queries. No MonoBehaviour, no scene access; Phase 2 agents consume this.
    /// </summary>
    public sealed partial class TrafficLaneGraph
    {
        private readonly struct SegmentRef
        {
            public readonly int LaneId;
            public readonly int SegmentIndex;

            public SegmentRef(int laneId, int segmentIndex)
            {
                LaneId = laneId;
                SegmentIndex = segmentIndex;
            }
        }

        private readonly TrafficLane[] _lanes;
        private readonly TrafficNode[] _nodes;
        private readonly float _cellSize;
        private readonly int _queryRings;
        private Dictionary<long, List<int>> _cells;
        private SegmentRef[] _segments;

        // Lane start points (one per lane) in the same uniform grid: a lane end can re-choose a
        // continuation from a start a few metres further away, without scanning every lane.
        private Dictionary<long, int[]> _startCells;

        private int _orphanCount = -1;
        private readonly int _droppedDuplicateRoadCount;
        private readonly int _strandedLaneCount;
        private readonly int _oversizedClusterCount;
        private readonly float _maxClusterDiameterMeters;

        /// <summary>An empty graph; safe to return from the builder for null/empty input.</summary>
        public static TrafficLaneGraph Empty { get; } = new(
            Array.Empty<TrafficLane>(),
            Array.Empty<TrafficNode>(),
            12f,
            1);

        internal TrafficLaneGraph(
            TrafficLane[] lanes,
            TrafficNode[] nodes,
            float cellSizeMeters,
            int queryRings,
            int droppedDuplicateRoadCount = 0,
            int oversizedClusterCount = 0,
            float maxClusterDiameterMeters = 0f)
        {
            _lanes = lanes ?? Array.Empty<TrafficLane>();
            _nodes = nodes ?? Array.Empty<TrafficNode>();
            _cellSize = Mathf.Max(1f, cellSizeMeters);
            _queryRings = Mathf.Max(1, queryRings);
            _segments = Array.Empty<SegmentRef>();
            _cells = new Dictionary<long, List<int>>(0);
            _startCells = new Dictionary<long, int[]>(0);
            _droppedDuplicateRoadCount = Mathf.Max(0, droppedDuplicateRoadCount);
            _oversizedClusterCount = Mathf.Max(0, oversizedClusterCount);
            _maxClusterDiameterMeters = Mathf.Max(0f, maxClusterDiameterMeters);
            _strandedLaneCount = CountStrandedLanes();
            if (_lanes.Length > 0) BuildSpatialIndex();
        }

        public IReadOnlyList<TrafficLane> Lanes => _lanes;
        public IReadOnlyList<TrafficNode> Nodes => _nodes;
        public int LaneCount => _lanes.Length;
        public int NodeCount => _nodes.Length;
        public bool IsEmpty => _lanes.Length == 0;

        /// <summary>Input polylines the builder dropped because they duplicated an already-kept road.</summary>
        public int DroppedDuplicateRoadCount => _droppedDuplicateRoadCount;

        /// <summary>
        ///     Lanes with no successor whose end node is not a dead end (degree 2 or more). At a junction of
        ///     degree 3+ this is the deliberate outcome when every candidate would have been a U-turn.
        /// </summary>
        public int StrandedLaneCount => _strandedLaneCount;

        /// <summary>
        ///     Welded clusters whose diameter exceeds the weld radius, i.e. chains of endpoints that
        ///     merged only transitively. A live probe can use this to spot badly chained real-road data.
        /// </summary>
        public int OversizedClusterCount => _oversizedClusterCount;

        /// <summary>
        ///     Largest pairwise endpoint distance inside any welded cluster. This is the effective reach
        ///     of a transitive weld: above <see cref="TrafficLaneGraphSettings.WeldRadiusMeters" /> it
        ///     means endpoints that were never directly within the radius share a node.
        /// </summary>
        public float MaxClusterDiameterMeters => _maxClusterDiameterMeters;

        public bool IsValidLane(int laneId) => laneId >= 0 && laneId < _lanes.Length;

        public IReadOnlyList<TrafficLaneSuccessor> GetSuccessors(int laneId)
        {
            return IsValidLane(laneId)
                ? _lanes[laneId].Successors
                : Array.Empty<TrafficLaneSuccessor>();
        }

        /// <summary>Opposite-direction lane of the same road piece, or -1 when there is none.</summary>
        public int GetTwinLane(int laneId)
        {
            return IsValidLane(laneId) ? _lanes[laneId].TwinLaneId : -1;
        }

        /// <summary>
        ///     Arc position on the twin lane that is the same physical cross-section as
        ///     <paramref name="distanceAlong" /> on <paramref name="laneId" />: the twin's reversed distance.
        ///     Returns -1 when the lane has no twin, or the distance when it does.
        /// </summary>
        public float GetTwinDistanceAlong(int laneId, float distanceAlong)
        {
            var twinId = GetTwinLane(laneId);
            if (twinId < 0) return -1f;

            var lane = _lanes[laneId];
            var clamped = Mathf.Clamp(distanceAlong, 0f, lane.Length);
            return _lanes[twinId].Length - clamped;
        }

        public Vector3 SamplePosition(int laneId, float distanceAlong)
        {
            return IsValidLane(laneId) ? _lanes[laneId].SamplePosition(distanceAlong) : Vector3.zero;
        }

        public Vector3 SampleTangent(int laneId, float distanceAlong)
        {
            return IsValidLane(laneId) ? _lanes[laneId].SampleTangent(distanceAlong) : Vector3.forward;
        }

        /// <summary>
        ///     Fills <paramref name="buffer" /> with the ids of every lane whose first point lies within
        ///     <paramref name="radiusMeters" /> of <paramref name="position" /> (horizontal distance). Returns
        ///     the count written; the caller supplies the buffer so a lane-end re-choice allocates nothing.
        ///     Candidates are not sorted; the successor policy scores them.
        /// </summary>
        public int FindLaneStartsNear(Vector3 position, float radiusMeters, int[] buffer)
        {
            if (buffer == null || buffer.Length == 0 || _startCells.Count == 0) return 0;

            var radius = Mathf.Max(0f, radiusMeters);
            if (radius <= 0f) return 0;

            var radiusSq = radius * radius;
            var firstX = Mathf.FloorToInt((position.x - radius) / _cellSize);
            var lastX = Mathf.FloorToInt((position.x + radius) / _cellSize);
            var firstZ = Mathf.FloorToInt((position.z - radius) / _cellSize);
            var lastZ = Mathf.FloorToInt((position.z + radius) / _cellSize);
            var count = 0;

            for (var x = firstX; x <= lastX; x++)
            {
                for (var z = firstZ; z <= lastZ; z++)
                {
                    if (!_startCells.TryGetValue(CellKey(x, z), out var bucket)) continue;
                    for (var i = 0; i < bucket.Length; i++)
                    {
                        var laneId = bucket[i];
                        var start = _lanes[laneId].Points[0];
                        var dx = start.x - position.x;
                        var dz = start.z - position.z;
                        if (dx * dx + dz * dz > radiusSq) continue;
                        if (count >= buffer.Length) return count;
                        buffer[count++] = laneId;
                    }
                }
            }

            return count;
        }

        /// <summary>
        ///     Nearest lane to a world position and the arc length of the closest point along it. The query
        ///     expands a 3x3-cell block, then rings, so it is correct for empty cells and cell boundaries.
        /// </summary>
        public bool TryGetNearestLane(Vector3 worldPosition, out int laneId, out float distanceAlong)
        {
            laneId = -1;
            distanceAlong = 0f;
            if (_lanes.Length == 0) return false;

            var cellX = Mathf.FloorToInt(worldPosition.x / _cellSize);
            var cellZ = Mathf.FloorToInt(worldPosition.z / _cellSize);
            var bestSq = float.MaxValue;
            var bestLane = -1;
            var bestAlong = 0f;

            for (var ring = 1; ring <= _queryRings; ring++)
            {
                ScanRing(cellX, cellZ, ring, worldPosition, ref bestSq, ref bestLane, ref bestAlong);
                if (bestLane < 0) continue;

                // Everything outside the scanned square is at least ring * cellSize away.
                var guaranteed = ring * _cellSize;
                if (bestSq <= guaranteed * guaranteed) break;
            }

            if (bestLane < 0) return false;
            laneId = bestLane;
            distanceAlong = bestAlong;
            return true;
        }

        /// <summary>Number of distinct lanes reachable from <paramref name="seedLane" />, including itself.</summary>
        public int ComputeReachability(int seedLane)
        {
            if (!IsValidLane(seedLane)) return 0;
            return CollectReachable(seedLane, new bool[_lanes.Length]);
        }

        private int CountStrandedLanes()
        {
            var stranded = 0;
            for (var i = 0; i < _lanes.Length; i++)
            {
                var lane = _lanes[i];
                if (lane.Successors.Count > 0) continue;
                if (lane.EndNodeId < 0 || lane.EndNodeId >= _nodes.Length) continue;
                if (_nodes[lane.EndNodeId].IsDeadEnd) continue;
                stranded++;
            }

            return stranded;
        }

        private int CollectReachable(int seedLane, bool[] visited)
        {
            var stack = new Stack<int>(16);
            stack.Push(seedLane);
            visited[seedLane] = true;

            var count = 0;
            while (stack.Count > 0)
            {
                var laneId = stack.Pop();
                count++;
                var successors = _lanes[laneId].Successors;
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = successors[i].LaneId;
                    if (!IsValidLane(next) || visited[next]) continue;
                    visited[next] = true;
                    stack.Push(next);
                }
            }

            return count;
        }

        private void BuildSpatialIndex()
        {
            var segments = new List<SegmentRef>(_lanes.Length * 2);
            var cells = new Dictionary<long, List<int>>(Mathf.Max(4, _lanes.Length * 2));

            for (var laneId = 0; laneId < _lanes.Length; laneId++)
            {
                var lane = _lanes[laneId];
                for (var segment = 0; segment + 1 < lane.Points.Length; segment++)
                {
                    var index = segments.Count;
                    segments.Add(new SegmentRef(laneId, segment));
                    AddSegmentToCells(cells, index, lane.Points[segment], lane.Points[segment + 1]);
                }
            }

            _segments = segments.ToArray();
            _cells = cells;
            _startCells = BuildStartCells();
        }

        private Dictionary<long, int[]> BuildStartCells()
        {
            var builder = new Dictionary<long, List<int>>(Mathf.Max(4, _lanes.Length));
            for (var laneId = 0; laneId < _lanes.Length; laneId++)
            {
                var points = _lanes[laneId].Points;
                if (points.Length == 0) continue;

                var start = points[0];
                var key = CellKey(Mathf.FloorToInt(start.x / _cellSize), Mathf.FloorToInt(start.z / _cellSize));
                if (!builder.TryGetValue(key, out var bucket))
                {
                    bucket = new List<int>(4);
                    builder[key] = bucket;
                }

                bucket.Add(laneId);
            }

            var grid = new Dictionary<long, int[]>(builder.Count);
            foreach (var pair in builder) grid[pair.Key] = pair.Value.ToArray();
            return grid;
        }

        private void AddSegmentToCells(
            Dictionary<long, List<int>> cells,
            int segmentIndex,
            Vector3 a,
            Vector3 b)
        {
            var firstX = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / _cellSize);
            var lastX = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / _cellSize);
            var firstZ = Mathf.FloorToInt(Mathf.Min(a.z, b.z) / _cellSize);
            var lastZ = Mathf.FloorToInt(Mathf.Max(a.z, b.z) / _cellSize);

            for (var x = firstX; x <= lastX; x++)
            {
                for (var z = firstZ; z <= lastZ; z++)
                {
                    var key = CellKey(x, z);
                    if (!cells.TryGetValue(key, out var bucket))
                    {
                        bucket = new List<int>(4);
                        cells[key] = bucket;
                    }

                    bucket.Add(segmentIndex);
                }
            }
        }

        private void ScanRing(
            int centerX,
            int centerZ,
            int ring,
            Vector3 position,
            ref float bestSq,
            ref int bestLane,
            ref float bestAlong)
        {
            var radius = ring;
            for (var x = centerX - radius; x <= centerX + radius; x++)
            {
                for (var z = centerZ - radius; z <= centerZ + radius; z++)
                {
                    // Ring 1 is the whole 3x3 block; later rings are the square's border only.
                    var inner = radius > 1 && Mathf.Abs(x - centerX) < radius && Mathf.Abs(z - centerZ) < radius;
                    if (inner) continue;
                    ScanCell(x, z, position, ref bestSq, ref bestLane, ref bestAlong);
                }
            }
        }

        private void ScanCell(
            int cellX,
            int cellZ,
            Vector3 position,
            ref float bestSq,
            ref int bestLane,
            ref float bestAlong)
        {
            if (!_cells.TryGetValue(CellKey(cellX, cellZ), out var bucket)) return;

            for (var i = 0; i < bucket.Count; i++)
            {
                var reference = _segments[bucket[i]];
                var lane = _lanes[reference.LaneId];
                var a = lane.Points[reference.SegmentIndex];
                var b = lane.Points[reference.SegmentIndex + 1];
                var distanceSq = DistancePointSegmentSq(position, a, b, out var t);
                if (distanceSq > bestSq) continue;
                if (distanceSq == bestSq && bestLane >= 0 && reference.LaneId > bestLane) continue;

                bestSq = distanceSq;
                bestLane = reference.LaneId;
                var segmentStart = lane.CumulativeDistances[reference.SegmentIndex];
                var segmentLength =
                    lane.CumulativeDistances[reference.SegmentIndex + 1] - segmentStart;
                bestAlong = segmentStart + segmentLength * t;
            }
        }

        private static float DistancePointSegmentSq(Vector3 point, Vector3 a, Vector3 b, out float t)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 0.000001f)
            {
                t = 0f;
                return (point - a).sqrMagnitude;
            }

            t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / lengthSq);
            var closest = a + ab * t;
            return (point - closest).sqrMagnitude;
        }

        private static long CellKey(int x, int z)
        {
            return ((long)x << 32) | (uint)z;
        }
    }
}
