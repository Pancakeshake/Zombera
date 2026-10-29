using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Exact, allocation-free spawn-point search over the lane graph. A coarse uniform grid over the
    ///     lane segments is built once with the graph; a query walks only the cells that can touch the
    ///     spawn annulus and solves the segment/annulus intersection analytically, so it returns a point
    ///     whenever the ring contains any lane at all.
    /// </summary>
    /// <remarks>
    ///     This replaces sampling random lanes from the whole region. On the live city (335 roads,
    ///     2,282 lanes) a random lane point lands inside a 60-160 m ring with probability on the order of
    ///     1e-3, which is why only a fraction of the car budget ever appeared. Each query here costs only
    ///     the cells over the ring and allocates nothing.
    /// </remarks>
    public sealed class TrafficSpawnIndex
    {
        private const float DefaultCellSizeMeters = 32f;

        private readonly TrafficLaneGraph _graph;
        private readonly float _cellSize;
        private readonly Dictionary<long, int[]> _cells;

        // One entry per lane segment: endpoints, arc length and cumulative start.
        private readonly int[] _segmentLane;
        private readonly int[] _segmentIndex;
        private readonly Vector2[] _segmentStart;
        private readonly Vector2[] _segmentEnd;
        private readonly float[] _segmentArcStart;
        private readonly float[] _segmentLength;
        private int[] _visited;
        private int _stamp = 1;

        public TrafficSpawnIndex(TrafficLaneGraph graph, float cellSizeMeters = DefaultCellSizeMeters)
        {
            _graph = graph ?? TrafficLaneGraph.Empty;
            _cellSize = Mathf.Max(4f, cellSizeMeters);

            var segmentCount = CountSegments();
            _segmentLane = new int[segmentCount];
            _segmentIndex = new int[segmentCount];
            _segmentStart = new Vector2[segmentCount];
            _segmentEnd = new Vector2[segmentCount];
            _segmentArcStart = new float[segmentCount];
            _segmentLength = new float[segmentCount];
            _visited = new int[segmentCount];

            var builder = new CellBuilder(_cellSize);
            var segment = 0;
            for (var laneId = 0; laneId < _graph.LaneCount; laneId++)
            {
                var lane = _graph.Lanes[laneId];
                for (var i = 0; i + 1 < lane.Points.Length; i++)
                {
                    var a = lane.Points[i];
                    var b = lane.Points[i + 1];
                    _segmentLane[segment] = laneId;
                    _segmentIndex[segment] = i;
                    _segmentStart[segment] = new Vector2(a.x, a.z);
                    _segmentEnd[segment] = new Vector2(b.x, b.z);
                    _segmentArcStart[segment] = lane.CumulativeDistances[i];
                    _segmentLength[segment] = Vector2.Distance(_segmentStart[segment], _segmentEnd[segment]);
                    builder.Add(segment, _segmentStart[segment], _segmentEnd[segment]);
                    segment++;
                }
            }

            _cells = builder.ToGrid();
        }

        /// <summary>Number of grid cells holding at least one lane segment; reported by the simulator.</summary>
        public int CellCount => _cells.Count;

        /// <summary>
        ///     Picks a uniformly random arc-length position inside the annulus around <paramref name="focusXZ" />
        ///     and returns its lane, distance along that lane, world position and tangent. False only when the
        ///     annulus contains no lane segment at all.
        /// </summary>
        public bool TryFindCandidate(Vector2 focusXZ, float innerMeters, float outerMeters, System.Random rng,
            out int laneId, out float distanceAlong, out Vector3 position, out Vector3 tangent)
        {
            laneId = -1;
            distanceAlong = 0f;
            position = Vector3.zero;
            tangent = Vector3.forward;

            var inner = Mathf.Max(0f, innerMeters);
            var outer = Mathf.Max(inner, outerMeters);
            if (_graph.IsEmpty || outer <= 0f) return false;

            NextStamp();
            var innerSq = (double)inner * inner;
            var outerSq = (double)outer * outer;
            var firstX = Mathf.FloorToInt((focusXZ.x - outer) / _cellSize);
            var lastX = Mathf.FloorToInt((focusXZ.x + outer) / _cellSize);
            var firstZ = Mathf.FloorToInt((focusXZ.y - outer) / _cellSize);
            var lastZ = Mathf.FloorToInt((focusXZ.y + outer) / _cellSize);

            var chosenT0 = 0.0;
            var chosenT1 = 0.0;
            var chosenSegment = -1;
            var totalWeight = 0.0;

            for (var x = firstX; x <= lastX; x++)
            {
                for (var z = firstZ; z <= lastZ; z++)
                {
                    if (!CellTouchesAnnulus(x, z, focusXZ, innerSq, outerSq)) continue;
                    if (!_cells.TryGetValue(CellKey(x, z), out var bucket)) continue;

                    for (var b = 0; b < bucket.Length; b++)
                    {
                        var segment = bucket[b];
                        if (_visited[segment] == _stamp) continue;
                        _visited[segment] = _stamp;

                        if (!TryGetAnnulusInterval(_segmentStart[segment], _segmentEnd[segment], focusXZ,
                                innerSq, outerSq, out var t0, out var t1)) continue;

                        var weight = (t1 - t0) * _segmentLength[segment];
                        if (weight <= 0.0) continue;

                        totalWeight += weight;
                        if (rng == null || rng.NextDouble() * totalWeight < weight)
                        {
                            chosenSegment = segment;
                            chosenT0 = t0;
                            chosenT1 = t1;
                        }
                    }
                }
            }

            if (chosenSegment < 0) return false;

            var t = chosenT0 + (rng?.NextDouble() ?? 0.5) * (chosenT1 - chosenT0);
            laneId = _segmentLane[chosenSegment];
            var lane = _graph.Lanes[laneId];
            distanceAlong = Mathf.Clamp(_segmentArcStart[chosenSegment] +
                                        (float)t * _segmentLength[chosenSegment], 0f, lane.Length);
            position = lane.SamplePosition(distanceAlong);
            tangent = lane.SampleTangent(distanceAlong);
            return true;
        }

        private int CountSegments()
        {
            var count = 0;
            for (var laneId = 0; laneId < _graph.LaneCount; laneId++)
                count += Mathf.Max(0, _graph.Lanes[laneId].Points.Length - 1);
            return count;
        }

        private void NextStamp()
        {
            if (_stamp == int.MaxValue)
            {
                Array.Clear(_visited, 0, _visited.Length);
                _stamp = 1;
                return;
            }

            _stamp++;
        }

        private bool CellTouchesAnnulus(int cellX, int cellZ, Vector2 focus, double innerSq, double outerSq)
        {
            var minX = cellX * _cellSize;
            var minZ = cellZ * _cellSize;
            var maxX = minX + _cellSize;
            var maxZ = minZ + _cellSize;
            var nearest = NearestSquared(focus, minX, minZ, maxX, maxZ);
            if (nearest > outerSq) return false;

            var farthest = FarthestSquared(focus, minX, minZ, maxX, maxZ);
            return farthest >= innerSq;
        }

        private static double NearestSquared(Vector2 p, float minX, float minZ, float maxX, float maxZ)
        {
            var dx = p.x < minX ? minX - p.x : p.x > maxX ? p.x - maxX : 0f;
            var dz = p.y < minZ ? minZ - p.y : p.y > maxZ ? p.y - maxZ : 0f;
            return (double)dx * dx + (double)dz * dz;
        }

        private static double FarthestSquared(Vector2 p, float minX, float minZ, float maxX, float maxZ)
        {
            var dx = Math.Max(Math.Abs(p.x - minX), Math.Abs(p.x - maxX));
            var dz = Math.Max(Math.Abs(p.y - minZ), Math.Abs(p.y - maxZ));
            return dx * dx + dz * dz;
        }

        /// <summary>
        ///     Solves |a + t*(b-a) - focus|^2 against both circles and returns one annulus interval in
        ///     [0,1]. A segment crossing the hole yields two intervals; the longer one is kept, which keeps
        ///     the query allocation-free and still finds a valid point whenever one exists.
        /// </summary>
        private static bool TryGetAnnulusInterval(Vector2 a, Vector2 b, Vector2 focus,
            double innerSq, double outerSq, out double t0, out double t1)
        {
            t0 = 0.0;
            t1 = 0.0;
            if (!CircleInterval(a, b, focus, outerSq, out var o0, out var o1)) return false;

            if (!CircleInterval(a, b, focus, innerSq, out var i0, out var i1))
            {
                // The whole outer portion is outside the hole.
                t0 = o0;
                t1 = o1;
                return true;
            }

            // Outside the hole is the complement of (i0, i1): [0,i0] and [i1,1].
            var firstStart = Math.Max(o0, 0.0);
            var firstEnd = Math.Min(o1, i0);
            var secondStart = Math.Max(o0, i1);
            var secondEnd = Math.Min(o1, 1.0);
            var first = Math.Max(0.0, firstEnd - firstStart);
            var second = Math.Max(0.0, secondEnd - secondStart);
            if (first <= 0.0 && second <= 0.0) return false;

            if (first >= second)
            {
                t0 = firstStart;
                t1 = firstEnd;
            }
            else
            {
                t0 = secondStart;
                t1 = secondEnd;
            }

            return t1 > t0;
        }

        /// <summary>t interval where the segment is inside the circle, or false when it never enters it.</summary>
        private static bool CircleInterval(Vector2 a, Vector2 b, Vector2 focus, double radiusSq,
            out double t0, out double t1)
        {
            t0 = 0.0;
            t1 = 1.0;
            var dx = (double)b.x - a.x;
            var dz = (double)b.y - a.y;
            var fx = (double)a.x - focus.x;
            var fz = (double)a.y - focus.y;
            var qa = dx * dx + dz * dz;
            var qb = 2.0 * (fx * dx + fz * dz);
            var qc = fx * fx + fz * fz - radiusSq;
            if (qa < 1e-12) return qc <= 0.0;

            var discriminant = qb * qb - 4.0 * qa * qc;
            if (discriminant < 0.0) return false;

            var root = Math.Sqrt(discriminant);
            var first = (-qb - root) / (2.0 * qa);
            var second = (-qb + root) / (2.0 * qa);
            if (second < 0.0 || first > 1.0) return false;
            t0 = Math.Max(0.0, first);
            t1 = Math.Min(1.0, second);
            return t1 >= t0;
        }

        private static long CellKey(int x, int z) => ((long)x << 32) | (uint)z;

        /// <summary>Build-time cell accumulation; the only place this index allocates lists.</summary>
        private sealed class CellBuilder
        {
            private readonly float _cellSize;
            private readonly Dictionary<long, List<int>> _cells = new(256);

            public CellBuilder(float cellSize)
            {
                _cellSize = cellSize;
            }

            public void Add(int segment, Vector2 a, Vector2 b)
            {
                var firstX = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / _cellSize);
                var lastX = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / _cellSize);
                var firstZ = Mathf.FloorToInt(Mathf.Min(a.y, b.y) / _cellSize);
                var lastZ = Mathf.FloorToInt(Mathf.Max(a.y, b.y) / _cellSize);
                for (var x = firstX; x <= lastX; x++)
                {
                    for (var z = firstZ; z <= lastZ; z++)
                    {
                        var key = CellKey(x, z);
                        if (!_cells.TryGetValue(key, out var bucket))
                        {
                            bucket = new List<int>(4);
                            _cells[key] = bucket;
                        }

                        bucket.Add(segment);
                    }
                }
            }

            public Dictionary<long, int[]> ToGrid()
            {
                var grid = new Dictionary<long, int[]>(_cells.Count);
                foreach (var pair in _cells) grid[pair.Key] = pair.Value.ToArray();
                return grid;
            }
        }
    }
}
