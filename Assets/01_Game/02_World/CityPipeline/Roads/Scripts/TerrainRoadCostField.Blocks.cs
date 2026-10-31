using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Brief 41 — temporary, hard traversal blocks on a highway cost field (foreign city rings). The blocks
    ///     are applied per link and cleared afterwards, so one corridor field can route every MST edge with a
    ///     different "own cities" exclusion.
    /// </summary>
    public sealed partial class TerrainRoadCostField
    {
        private readonly List<int> _blockedCells = new(1024);

        /// <summary>
        ///     Bumped whenever a block set is applied or cleared. <see cref="TerrainRoadPathfinder"/>'s
        ///     component pre-check caches reachability labels per field, so it must rebuild when this moves.
        /// </summary>
        public int TraversalRevision { get; private set; }

        /// <summary>True while at least one cell is hard-blocked.</summary>
        public bool HasTraversalBlocks => _blockedCells.Count > 0;

        /// <summary>Hard-blocks every sampled, unpinned cell whose centre lies inside <paramref name="worldRect"/>.</summary>
        public int BlockCellsInRect(Rect worldRect)
        {
            if (!IsValid || worldRect.width <= 0f || worldRect.height <= 0f)
                return 0;

            var x0 = Mathf.Max(0, Mathf.FloorToInt((worldRect.xMin - _originXZ.x) / _cellSize));
            var x1 = Mathf.Min(_width - 1, Mathf.CeilToInt((worldRect.xMax - _originXZ.x) / _cellSize));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((worldRect.yMin - _originXZ.y) / _cellSize));
            var z1 = Mathf.Min(_height - 1, Mathf.CeilToInt((worldRect.yMax - _originXZ.y) / _cellSize));

            var blocked = 0;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var center = CellCenterWorld(x, z);
                    if (center.x < worldRect.xMin || center.x > worldRect.xMax ||
                        center.y < worldRect.yMin || center.y > worldRect.yMax)
                        continue;

                    var index = ToIndex(x, z);
                    if (!_hasSample[index])
                        continue;
                    if (_pinOverrides != null && _pinOverrides[index])
                        continue;

                    _hasSample[index] = false;
                    _blockedCells.Add(index);
                    blocked++;
                }
            }

            if (blocked > 0)
            {
                TraversalRevision++;
                InvalidateHeightRangeCache();
            }

            return blocked;
        }

        /// <summary>Hard-blocks every rect in <paramref name="worldRects"/>; returns the cell count blocked.</summary>
        public int BlockCellsInRects(IReadOnlyList<Rect> worldRects)
        {
            if (worldRects == null || worldRects.Count == 0)
                return 0;

            var blocked = 0;
            for (var i = 0; i < worldRects.Count; i++)
                blocked += BlockCellsInRect(worldRects[i]);
            return blocked;
        }

        /// <summary>Restores every cell the current block set removed.</summary>
        public void ClearBlockedCells()
        {
            if (_blockedCells.Count == 0)
                return;

            for (var i = 0; i < _blockedCells.Count; i++)
                _hasSample[_blockedCells[i]] = true;

            _blockedCells.Clear();
            TraversalRevision++;
            InvalidateHeightRangeCache();
        }
    }
}
