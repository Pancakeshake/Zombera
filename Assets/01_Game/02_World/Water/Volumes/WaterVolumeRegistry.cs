using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Spatially indexed registry of generated water bodies, answering containment queries without any physics.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Replaces the physics trigger meshes the previous backend relied on. A <see cref="MeshCollider"/> per body
    ///     costs a baked acceleration structure, a copy of the mesh in PhysX, and a broadphase entry that participates
    ///     in every unrelated query in the scene - for water, which nothing needs to physically collide with. This
    ///     registry instead answers "is this point in water, and what is the water there" directly from the same
    ///     polygon and ribbon data the meshes were built from.
    ///     </para>
    ///     <para>
    ///     A uniform grid over body bounds is the broad phase. Bodies are registered into every cell their bounds
    ///     overlap, so a lookup touches only the handful of bodies that could possibly contain the point. A coarse
    ///     body - the ocean, or an unusually long river - would otherwise occupy every cell and the grid would
    ///     degenerate into a linear scan, which is acceptable here because there is exactly one ocean and rivers are
    ///     rebuilt rarely; the alternative, an R-tree, is a great deal of machinery for a query that has to answer in
    ///     microseconds.
    ///     </para>
    ///     <para>
    ///     Overlap priority follows <see cref="WaterBodyKind"/>: a river wins over a lake wins over the ocean. That
    ///     ordering is not a tie-break detail - a river running into a lake has flow and a direction the lake does not,
    ///     and a lake meeting the sea has a level the ocean does not share, so the more specific body is always the
    ///     right answer.
    ///     </para>
    /// </remarks>
    public sealed class WaterVolumeRegistry
    {
        private const int DefaultCellSizeMeters = 128;

        private readonly List<WaterBodyRuntime> _bodies = new();
        private readonly Dictionary<long, List<int>> _grid = new();
        private readonly int _cellSizeMeters;
        private int _oceanIndex = -1;

        public WaterVolumeRegistry(int cellSizeMeters = DefaultCellSizeMeters)
        {
            _cellSizeMeters = Mathf.Max(16, cellSizeMeters);
        }

        /// <summary>Number of registered bodies.</summary>
        public int BodyCount => _bodies.Count;

        /// <summary>Registered bodies, in registration order. Read-only for callers; mutated only by clear/remove.</summary>
        public IReadOnlyList<WaterBodyRuntime> Bodies => _bodies;

        /// <summary>True when at least one body is registered, so a query can return a real answer.</summary>
        public bool IsReady => _bodies.Count > 0;

        /// <summary>Number of occupied grid cells. Reported as a metric because a degenerate grid is a perf signal.</summary>
        public int CellCount => _grid.Count;

        public void Clear()
        {
            _bodies.Clear();
            _grid.Clear();
            _oceanIndex = -1;
        }

        public void Register(WaterBodyRuntime body)
        {
            if (body == null || !body.IsValid)
                return;

            var index = _bodies.Count;
            _bodies.Add(body);
            if (body.Kind == WaterBodyKind.Ocean && _oceanIndex < 0)
                _oceanIndex = index;

            IndexBody(index, body.BoundsXZ);
        }

        /// <summary>Removes a body by index, rebuilding the grid. Used by reconciliation, which is not per-frame.</summary>
        public bool RemoveAt(int index)
        {
            if (index < 0 || index >= _bodies.Count)
                return false;

            _bodies.RemoveAt(index);
            RebuildGrid();
            return true;
        }

        /// <summary>
        ///     Rebuilds the spatial grid from the current body list. Called after any remove or in-place change, because
        ///     the grid stores indices and a removal shifts every later index.
        /// </summary>
        public void RebuildGrid()
        {
            _grid.Clear();
            _oceanIndex = -1;
            for (var i = 0; i < _bodies.Count; i++)
            {
                if (_bodies[i].Kind == WaterBodyKind.Ocean && _oceanIndex < 0)
                    _oceanIndex = i;
                IndexBody(i, _bodies[i].BoundsXZ);
            }
        }

        private void IndexBody(int index, Rect bounds)
        {
            var x0 = Mathf.FloorToInt(bounds.xMin / _cellSizeMeters);
            var x1 = Mathf.FloorToInt(bounds.xMax / _cellSizeMeters);
            var z0 = Mathf.FloorToInt(bounds.yMin / _cellSizeMeters);
            var z1 = Mathf.FloorToInt(bounds.yMax / _cellSizeMeters);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var key = CellKey(x, z);
                    if (!_grid.TryGetValue(key, out var bucket))
                    {
                        bucket = new List<int>(4);
                        _grid[key] = bucket;
                    }

                    bucket.Add(index);
                }
            }
        }

        private static long CellKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>
        ///     Finds the body containing <paramref name="pointXZ"/>, preferring the highest <see cref="WaterBodyKind"/>.
        ///     Returns null when no body covers the point.
        /// </summary>
        public WaterBodyRuntime FindBody(Vector2 pointXZ)
        {
            if (_bodies.Count == 0)
                return null;

            var key = CellKey(
                Mathf.FloorToInt(pointXZ.x / _cellSizeMeters),
                Mathf.FloorToInt(pointXZ.y / _cellSizeMeters));

            WaterBodyRuntime best = null;
            if (_grid.TryGetValue(key, out var bucket))
            {
                for (var i = 0; i < bucket.Count; i++)
                {
                    var body = _bodies[bucket[i]];
                    if (!Contains(body, pointXZ))
                        continue;
                    if (best == null || body.Kind > best.Kind)
                        best = body;
                }
            }

            // The ocean is registered as a bounded rectangle, so a point outside every cell that was indexed - past the
            // map edge, where a swimmer or a camera can still legitimately be - would otherwise read as dry land.
            if (best == null && _oceanIndex >= 0)
            {
                var ocean = _bodies[_oceanIndex];
                if (Contains(ocean, pointXZ))
                    best = ocean;
            }

            return best;
        }

        /// <summary>
        ///     Exact containment for one body: polygon for a lake, oriented ribbon segments for a river, bounds for the
        ///     ocean.
        /// </summary>
        public static bool Contains(WaterBodyRuntime body, Vector2 pointXZ)
        {
            if (body == null)
                return false;
            if (!BoundsContains(body.BoundsXZ, pointXZ))
                return false;

            return body.Kind switch
            {
                WaterBodyKind.Ocean => true,
                WaterBodyKind.Lake => WaterPolygonTriangulator.ContainsPoint(body.OutlineXZ, pointXZ),
                WaterBodyKind.River => body.Ribbon != null && body.Ribbon.Contains(pointXZ),
                _ => false
            };
        }

        /// <summary>
        ///     Inclusive bounds test. <see cref="Rect.Contains"/> excludes the max edge, which would make a query sitting
        ///     exactly on a lake's eastern shore read as dry.
        /// </summary>
        private static bool BoundsContains(Rect bounds, Vector2 point) =>
            point.x >= bounds.xMin && point.x <= bounds.xMax &&
            point.y >= bounds.yMin && point.y <= bounds.yMax;
    }
}
