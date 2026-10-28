using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>One precomputed civilian spawn position: a point sampled along a sidewalk segment.</summary>
    public readonly struct SidewalkSpawnPoint
    {
        public SidewalkSpawnPoint(int pathIndex, int segmentIndex, Vector2 position)
        {
            PathIndex = pathIndex;
            SegmentIndex = segmentIndex;
            Position = position;
            Valid = 1;
        }

        public int PathIndex { get; }

        /// <summary>Index of the segment's first point; the spawn sits between it and the next point.</summary>
        public int SegmentIndex { get; }

        public Vector2 Position { get; }

        private byte Valid { get; }

        /// <summary>False for <c>default</c>: a query that found nothing must not look like path 0.</summary>
        public bool IsValid => Valid != 0;
    }

    /// <summary>
    ///     Exact, allocation-free civilian spawn-point search over the sidewalk graph. Candidate points are
    ///     sampled along every sidewalk SEGMENT at a fixed spacing once, when the graph is built, and stored
    ///     in flat arrays plus a coarse uniform grid. A query walks only the cells that can touch the spawn
    ///     annulus, so it finds a point whenever any sidewalk crosses the player's ring.
    /// </summary>
    /// <remarks>
    ///     This replaces scanning the paths' VERTICES. On the live city's 670 sidewalk paths the nearest
    ///     vertex to the player is 176 m away, so a 25-90 m ring around a standing player was always empty
    ///     (<c>civilianRejectedRing=1385</c>) even though a sidewalk ran through it. Segment sampling puts a
    ///     candidate every 4 m along a 100 m straight segment instead of only at its two endpoints.
    /// </remarks>
    public sealed class SidewalkSpawnIndex
    {
        public const float DefaultSpacingMeters = 4f;
        public const float DefaultCellSizeMeters = 32f;

        private readonly int[] _pathIndex;
        private readonly int[] _segmentIndex;
        private readonly Vector2[] _position;
        private readonly Dictionary<long, int[]> _cells;
        private readonly float _cellSize;

        public SidewalkSpawnIndex(SidewalkPath[] paths, float spacingMeters = DefaultSpacingMeters,
            float cellSizeMeters = DefaultCellSizeMeters)
        {
            _cellSize = Mathf.Max(4f, cellSizeMeters);
            var spacing = Mathf.Max(0.5f, spacingMeters);

            var points = new List<SidewalkSpawnPoint>(EstimatePointCount(paths, spacing));
            for (var pathIndex = 0; pathIndex < (paths?.Length ?? 0); pathIndex++)
                SamplePath(paths[pathIndex], pathIndex, spacing, points);

            _pathIndex = new int[points.Count];
            _segmentIndex = new int[points.Count];
            _position = new Vector2[points.Count];
            var builder = new Dictionary<long, List<int>>(Mathf.Max(4, points.Count / 4));
            for (var i = 0; i < points.Count; i++)
            {
                _pathIndex[i] = points[i].PathIndex;
                _segmentIndex[i] = points[i].SegmentIndex;
                _position[i] = points[i].Position;

                var key = CellKey(Mathf.FloorToInt(_position[i].x / _cellSize),
                    Mathf.FloorToInt(_position[i].y / _cellSize));
                if (!builder.TryGetValue(key, out var bucket))
                {
                    bucket = new List<int>(8);
                    builder[key] = bucket;
                }

                bucket.Add(i);
            }

            _cells = new Dictionary<long, int[]>(builder.Count);
            foreach (var pair in builder) _cells[pair.Key] = pair.Value.ToArray();
        }

        /// <summary>Number of sampled spawn points across every sidewalk path; reported at graph start.</summary>
        public int PointCount => _position.Length;

        /// <summary>Number of grid cells holding at least one spawn point.</summary>
        public int CellCount => _cells.Count;

        public SidewalkSpawnPoint GetPoint(int index)
        {
            return new SidewalkSpawnPoint(_pathIndex[index], _segmentIndex[index], _position[index]);
        }

        /// <summary>
        ///     Uniformly picks a spawn point inside the annulus around <paramref name="focusXZ" />. False only
        ///     when no sampled sidewalk point lies inside the ring. Allocates nothing.
        /// </summary>
        public bool TryFindCandidate(Vector2 focusXZ, float innerMeters, float outerMeters, System.Random rng,
            out SidewalkSpawnPoint spawnPoint)
        {
            spawnPoint = default;
            var inner = Mathf.Max(0f, innerMeters);
            var outer = Mathf.Max(inner, outerMeters);
            if (_position.Length == 0 || outer <= 0f) return false;

            var innerSq = (double)inner * inner;
            var outerSq = (double)outer * outer;
            var firstX = Mathf.FloorToInt((focusXZ.x - outer) / _cellSize);
            var lastX = Mathf.FloorToInt((focusXZ.x + outer) / _cellSize);
            var firstZ = Mathf.FloorToInt((focusXZ.y - outer) / _cellSize);
            var lastZ = Mathf.FloorToInt((focusXZ.y + outer) / _cellSize);

            var matches = 0;
            var chosen = -1;
            for (var x = firstX; x <= lastX; x++)
            {
                for (var z = firstZ; z <= lastZ; z++)
                {
                    if (!CellTouchesAnnulus(x, z, focusXZ, innerSq, outerSq)) continue;
                    if (!_cells.TryGetValue(CellKey(x, z), out var bucket)) continue;

                    for (var b = 0; b < bucket.Length; b++)
                    {
                        var pointIndex = bucket[b];
                        var dx = (double)_position[pointIndex].x - focusXZ.x;
                        var dz = (double)_position[pointIndex].y - focusXZ.y;
                        var distanceSq = dx * dx + dz * dz;
                        if (distanceSq < innerSq || distanceSq > outerSq) continue;

                        matches++;
                        if (rng != null && rng.Next(matches) != 0) continue;
                        chosen = pointIndex;
                    }
                }
            }

            if (chosen < 0) return false;
            spawnPoint = GetPoint(chosen);
            return true;
        }

        private static void SamplePath(SidewalkPath path, int pathIndex, float spacing,
            List<SidewalkSpawnPoint> points)
        {
            if (path == null) return;
            var pathPoints = path.Points;
            if (pathPoints.Count < 2) return;

            var carry = 0f;
            for (var i = 0; i + 1 < pathPoints.Count; i++)
            {
                var a = pathPoints[i];
                var b = pathPoints[i + 1];
                var length = Vector2.Distance(a, b);
                if (length < 0.0001f) continue;

                for (var d = carry; d <= length; d += spacing)
                {
                    var t = d / length;
                    points.Add(new SidewalkSpawnPoint(pathIndex, i, Vector2.Lerp(a, b, t)));
                }

                carry = Mathf.Repeat(spacing - (length - carry) % spacing, spacing);
            }

            // The final endpoint is a legal spawn too, and short paths (< spacing) have no sample yet.
            var last = pathPoints[pathPoints.Count - 1];
            if (points.Count > 0)
            {
                var previous = points[points.Count - 1];
                if (previous.PathIndex == pathIndex
                    && Vector2.Distance(previous.Position, last) < spacing * 0.5f) return;
            }

            points.Add(new SidewalkSpawnPoint(pathIndex, pathPoints.Count - 2, last));
        }

        private static int EstimatePointCount(SidewalkPath[] paths, float spacing)
        {
            var estimate = 0;
            if (paths == null) return 16;
            for (var i = 0; i < paths.Length; i++)
            {
                var points = paths[i].Points;
                for (var j = 0; j + 1 < points.Count; j++)
                    estimate += Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(points[j], points[j + 1]) / spacing));
            }

            return Mathf.Max(16, estimate);
        }

        private bool CellTouchesAnnulus(int cellX, int cellZ, Vector2 focus, double innerSq, double outerSq)
        {
            var minX = cellX * _cellSize;
            var minZ = cellZ * _cellSize;
            var maxX = minX + _cellSize;
            var maxZ = minZ + _cellSize;
            var dxNear = focus.x < minX ? minX - focus.x : focus.x > maxX ? focus.x - maxX : 0f;
            var dzNear = focus.y < minZ ? minZ - focus.y : focus.y > maxZ ? focus.y - maxZ : 0f;
            if ((double)dxNear * dxNear + (double)dzNear * dzNear > outerSq) return false;

            var dxFar = Math.Max(Math.Abs(focus.x - minX), Math.Abs(focus.x - maxX));
            var dzFar = Math.Max(Math.Abs(focus.y - minZ), Math.Abs(focus.y - maxZ));
            return (double)dxFar * dxFar + (double)dzFar * dzFar >= innerSq;
        }

        private static long CellKey(int x, int z) => ((long)x << 32) | (uint)z;
    }
}
