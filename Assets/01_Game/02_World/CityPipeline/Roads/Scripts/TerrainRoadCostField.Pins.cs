using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Pin and pin-revision bookkeeping for <see cref="TerrainRoadCostField" />. Kept in a partial
    ///     so the core sampling/routing file stays below the 500-line review limit.
    /// </summary>
    public sealed partial class TerrainRoadCostField
    {
        /// <summary>
        ///     Bumped whenever a pin changes or a soft-blocked cell becomes traversable through a pin.
        ///     The pathfinder's per-field component labels use it to apply only the new activations;
        ///     hard traversal changes use <see cref="TraversalRevision"/>.
        /// </summary>
        internal int PinRevision { get; private set; }

        private readonly System.Collections.Generic.List<int> _pinnedCells = new();

        /// <summary>
        ///     Highway-plan-only: mark endpoint cells (and inward rim) traversable without
        ///     changing global FromWorldCostField soft-block semantics.
        /// </summary>
        public void ClearPinnedCells()
        {
            if (_pinOverrides == null || _pinnedCells.Count == 0)
                return;

            for (var i = 0; i < _pinnedCells.Count; i++)
                _pinOverrides[_pinnedCells[i]] = false;
            _pinnedCells.Clear();
            PinRevision++;
        }

        public bool TryPinEndpoint(Vector2 worldXZ, Vector2 inwardTowardCenter, int inwardCells = 2)
        {
            if (!TryWorldToCell(worldXZ, out var x, out var z))
                return false;

            EnsurePinOverrides();
            PinCell(x, z);

            var dir = inwardTowardCenter - worldXZ;
            var stepX = Mathf.Abs(dir.x) >= Mathf.Abs(dir.y)
                ? (dir.x > 0f ? 1 : dir.x < 0f ? -1 : 0)
                : 0;
            var stepZ = stepX == 0
                ? (dir.y > 0f ? 1 : dir.y < 0f ? -1 : 0)
                : 0;
            if (stepX == 0 && stepZ == 0)
                return true;

            var cx = x;
            var cz = z;
            var steps = Mathf.Max(0, inwardCells);
            for (var i = 0; i < steps; i++)
            {
                cx += stepX;
                cz += stepZ;
                if (cx < 0 || cz < 0 || cx >= _width || cz >= _height)
                    break;
                PinCell(cx, cz);
            }

            return true;
        }

        private void EnsurePinOverrides()
        {
            if (_pinOverrides != null)
                return;
            _pinOverrides = new bool[_width * _height];
        }

        private void PinCell(int cellX, int cellZ)
        {
            var index = ToIndex(cellX, cellZ);
            var alreadyPinned = _pinOverrides[index];
            if (!alreadyPinned)
            {
                _pinOverrides[index] = true;
                _pinnedCells.Add(index);
            }

            if (_hasSample[index])
            {
                if (!alreadyPinned)
                    PinRevision++;
                return;
            }

            // Heights are retained when FromWorldCostField soft-blocks a cell.
            _hasSample[index] = true;
            _newlyTraversable.Add(index);
            PinRevision++;
            InvalidateHeightRangeCache();
            if (!HasNeighborHeight(cellX, cellZ) && _heights[index] == 0f)
                FillPinnedHeightFromNeighbors(cellX, cellZ, index);
        }

        private bool HasNeighborHeight(int cellX, int cellZ)
        {
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var nx = cellX + dx;
                    var nz = cellZ + dz;
                    if (nx < 0 || nz < 0 || nx >= _width || nz >= _height) continue;
                    if (_hasSample[ToIndex(nx, nz)] ||
                        (_pinOverrides != null && _pinOverrides[ToIndex(nx, nz)]))
                        return true;
                }
            }

            return false;
        }

        private void FillPinnedHeightFromNeighbors(int cellX, int cellZ, int index)
        {
            var sum = 0f;
            var count = 0;
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var nx = cellX + dx;
                    var nz = cellZ + dz;
                    if (nx < 0 || nz < 0 || nx >= _width || nz >= _height) continue;
                    var ni = ToIndex(nx, nz);
                    if (!_hasSample[ni]) continue;
                    sum += _heights[ni];
                    count++;
                }
            }

            if (count > 0)
                _heights[index] = sum / count;
        }

        public bool IsPinned(int cellX, int cellZ)
        {
            if (_pinOverrides == null) return false;
            if (cellX < 0 || cellZ < 0 || cellX >= _width || cellZ >= _height) return false;
            return _pinOverrides[ToIndex(cellX, cellZ)];
        }
    }
}
