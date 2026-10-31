using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Cached arithmetic lookup over <see cref="Terrain.activeTerrains" /> for one asphalt rebuild.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Reproduces <see cref="CityTerrainFootprintFlattener.TrySampleTerrainHeightmap" />'s first-wins
    ///         linear scan exactly. The linear scan reads <c>Terrain.activeTerrains</c> (a fresh array) and
    ///         walks it in order, returning the first terrain whose CLOSED XZ rect contains the point. This
    ///         type reads that array once, caches each entry's position and size, and buckets every terrain
    ///         into each grid cell its closed rect touches. A sample visits only the cells' candidates, in
    ///         original array order, so it chooses the same terrain - and therefore produces the same height
    ///         bits - even on a seam where four tiles overlap.
    ///     </para>
    ///     <para>
    ///         The bucket cell is the smallest terrain extent, so a terrain can only span a handful of
    ///         cells, and CLOSED rects are used on purpose: the scan treats a point exactly on a right/top
    ///         edge as inside. A point outside the bucketed union (or outside every rect) falls back to
    ///         exactly the scan's <c>Terrain.activeTerrain</c> path.
    ///     </para>
    /// </remarks>
    internal sealed class ActiveTerrainHeightSampler
    {
        private readonly Terrain[] _terrains;
        private readonly float[] _minX;
        private readonly float[] _minZ;
        private readonly float[] _maxX;
        private readonly float[] _maxZ;
        private readonly float[] _positionY;
        private readonly int[][] _buckets;
        private readonly float _originX;
        private readonly float _originZ;
        private readonly float _cellSize;
        private readonly int _gridWidth;
        private readonly int _gridHeight;
        private readonly Terrain _fallback;
        private readonly float _fallbackPositionY;

        public ActiveTerrainHeightSampler()
        {
            var active = Terrain.activeTerrains; // the one and only read of the array
            var count = active?.Length ?? 0;
            var terrains = new List<Terrain>(count);
            var minX = new List<float>(count);
            var minZ = new List<float>(count);
            var maxX = new List<float>(count);
            var maxZ = new List<float>(count);
            var positionY = new List<float>(count);
            var cell = float.PositiveInfinity;
            var boundsMinX = float.PositiveInfinity;
            var boundsMinZ = float.PositiveInfinity;
            var boundsMaxX = float.NegativeInfinity;
            var boundsMaxZ = float.NegativeInfinity;

            for (var i = 0; i < count; i++)
            {
                var terrain = active[i];
                if (terrain?.terrainData == null)
                    continue;

                var position = terrain.transform.position;
                var size = terrain.terrainData.size;
                terrains.Add(terrain);
                minX.Add(position.x);
                minZ.Add(position.z);
                maxX.Add(position.x + size.x);
                maxZ.Add(position.z + size.z);
                positionY.Add(position.y);

                if (!IsFiniteRect(minX[minX.Count - 1], minZ[minZ.Count - 1],
                        maxX[maxX.Count - 1], maxZ[maxZ.Count - 1]))
                    continue;

                var extent = Mathf.Min(size.x, size.z);
                if (extent > 0f && extent < cell)
                    cell = extent;
                boundsMinX = Mathf.Min(boundsMinX, minX[minX.Count - 1]);
                boundsMinZ = Mathf.Min(boundsMinZ, minZ[minZ.Count - 1]);
                boundsMaxX = Mathf.Max(boundsMaxX, maxX[maxX.Count - 1]);
                boundsMaxZ = Mathf.Max(boundsMaxZ, maxZ[maxZ.Count - 1]);
            }

            _terrains = terrains.ToArray();
            _minX = minX.ToArray();
            _minZ = minZ.ToArray();
            _maxX = maxX.ToArray();
            _maxZ = maxZ.ToArray();
            _positionY = positionY.ToArray();
            _fallback = Terrain.activeTerrain;
            _fallbackPositionY = _fallback != null ? _fallback.transform.position.y : 0f;

            if (_terrains.Length == 0 || float.IsInfinity(cell) || float.IsInfinity(boundsMinX) ||
                !IsFiniteRect(boundsMinX, boundsMinZ, boundsMaxX, boundsMaxZ) || cell <= 0f)
            {
                // No usable grid: keep the exact linear semantics rather than mis-bucketing.
                _buckets = Array.Empty<int[]>();
                return;
            }

            _originX = boundsMinX;
            _originZ = boundsMinZ;
            _cellSize = cell;
            _gridWidth = Mathf.Max(1, Mathf.FloorToInt((boundsMaxX - boundsMinX) / cell) + 1);
            _gridHeight = Mathf.Max(1, Mathf.FloorToInt((boundsMaxZ - boundsMinZ) / cell) + 1);
            _buckets = new int[_gridWidth * _gridHeight][];
            StampAll();
        }

        /// <summary>Height at <paramref name="worldXZ" />, or 0 outside every terrain (the stage's fallback).</summary>
        public float Sample(Vector2 worldXZ) => TrySample(worldXZ, out var worldY) ? worldY : 0f;

        /// <summary>
        ///     Same result and float bits as the linear scan, including its <see cref="Terrain.activeTerrain" />
        ///     fallback when no candidate rect contains the point.
        /// </summary>
        public bool TrySample(Vector2 worldXZ, out float worldY)
        {
            worldY = 0f;
            if (_buckets.Length == 0)
                return TrySampleLinear(worldXZ, out worldY);

            var gx = Mathf.FloorToInt((worldXZ.x - _originX) / _cellSize);
            var gz = Mathf.FloorToInt((worldXZ.y - _originZ) / _cellSize);
            if (gx < 0 || gz < 0 || gx >= _gridWidth || gz >= _gridHeight)
                return TrySampleFallback(worldXZ, out worldY);

            var bucket = _buckets[gz * _gridWidth + gx];
            if (bucket != null)
            {
                for (var i = 0; i < bucket.Length; i++)
                {
                    var index = bucket[i];
                    if (worldXZ.x < _minX[index] || worldXZ.x > _maxX[index] ||
                        worldXZ.y < _minZ[index] || worldXZ.y > _maxZ[index])
                        continue;

                    worldY = _terrains[index].SampleHeight(new Vector3(worldXZ.x, 0f, worldXZ.y)) +
                             _positionY[index];
                    return true;
                }
            }

            return TrySampleFallback(worldXZ, out worldY);
        }

        private bool TrySampleLinear(Vector2 worldXZ, out float worldY)
        {
            for (var i = 0; i < _terrains.Length; i++)
            {
                if (worldXZ.x < _minX[i] || worldXZ.x > _maxX[i] ||
                    worldXZ.y < _minZ[i] || worldXZ.y > _maxZ[i])
                    continue;

                worldY = _terrains[i].SampleHeight(new Vector3(worldXZ.x, 0f, worldXZ.y)) + _positionY[i];
                return true;
            }

            return TrySampleFallback(worldXZ, out worldY);
        }

        private bool TrySampleFallback(Vector2 worldXZ, out float worldY)
        {
            worldY = 0f;
            if (_fallback == null)
                return false;

            worldY = _fallback.SampleHeight(new Vector3(worldXZ.x, 0f, worldXZ.y)) + _fallbackPositionY;
            return true;
        }

        private void StampAll()
        {
            for (var i = 0; i < _terrains.Length; i++)
            {
                if (!IsFiniteRect(_minX[i], _minZ[i], _maxX[i], _maxZ[i]) ||
                    _maxX[i] < _minX[i] || _maxZ[i] < _minZ[i])
                {
                    // Degenerate/NaN rect: the scan's comparisons cannot reject it reliably, so keep it a
                    // candidate everywhere. The first-wins order still decides, exactly as the scan does.
                    StampEverywhere(i);
                    continue;
                }

                var x0 = Mathf.Clamp(Mathf.FloorToInt((_minX[i] - _originX) / _cellSize), 0, _gridWidth - 1);
                var x1 = Mathf.Clamp(Mathf.FloorToInt((_maxX[i] - _originX) / _cellSize), 0, _gridWidth - 1);
                var z0 = Mathf.Clamp(Mathf.FloorToInt((_minZ[i] - _originZ) / _cellSize), 0, _gridHeight - 1);
                var z1 = Mathf.Clamp(Mathf.FloorToInt((_maxZ[i] - _originZ) / _cellSize), 0, _gridHeight - 1);
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                    Append(z * _gridWidth + x, i);
            }
        }

        private void StampEverywhere(int index)
        {
            for (var cellIndex = 0; cellIndex < _buckets.Length; cellIndex++)
                Append(cellIndex, index);
        }

        private void Append(int cellIndex, int index)
        {
            var bucket = _buckets[cellIndex];
            if (bucket == null)
            {
                _buckets[cellIndex] = new[] { index };
                return;
            }

            // Terrains are stamped in original index order, so every bucket stays sorted without a sort.
            var grown = new int[bucket.Length + 1];
            Array.Copy(bucket, grown, bucket.Length);
            grown[bucket.Length] = index;
            _buckets[cellIndex] = grown;
        }

        private static bool IsFiniteRect(float minX, float minZ, float maxX, float maxZ) =>
            !(float.IsNaN(minX) || float.IsNaN(minZ) || float.IsNaN(maxX) || float.IsNaN(maxZ) ||
              float.IsInfinity(minX) || float.IsInfinity(minZ) ||
              float.IsInfinity(maxX) || float.IsInfinity(maxZ));
    }
}
