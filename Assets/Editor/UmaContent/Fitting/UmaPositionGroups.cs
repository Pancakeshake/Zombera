#if UNITY_EDITOR
// UmaPositionGroups.cs
// Groups vertices that sit at the same POSITION, which is the difference between this mesh's index list and its actual
// surface.
//
// WHY THIS IS SHARED. Two separate defects in this pipeline had the same root: an imported garment arrives split per
// UV/normal corner, so 4226 vertices stand at 1480 points and neighbouring triangles share no indices. Anything that
// walks the INDEX graph therefore walks a triangle soup:
//   - weight smoothing averaged three corners of one triangle back into itself, changing nothing;
//   - surface smoothing did the same, so a per-vertex projection was applied raw and tore the collar into spikes.
// Both are fixed by walking the POSITION graph, so the grouping lives in one place and cannot drift apart again.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Groups coincident vertices so adjacency can be computed over positions instead of over indices.</summary>
    internal static class UmaPositionGroups
    {
        /// <summary>0.2 mm - far below any authored separation, far above float noise.</summary>
        public const float DefaultToleranceMetres = 0.0002f;

        /// <summary>
        ///     Assigns each vertex a group id. Cells are checked in a 3x3x3 neighbourhood so a position straddling a
        ///     cell boundary cannot be split in two - which would weld half a seam and leave the crack on the other half.
        /// </summary>
        public static int[] Build(
            Vector3[] positions, float toleranceMetres, out int groupCount, out int widestGroup)
        {
            groupCount = 0;
            widestGroup = 1;

            if (positions == null || positions.Length == 0) return System.Array.Empty<int>();

            var tolerance = Mathf.Max(toleranceMetres, 1e-6f);
            var squared = tolerance * tolerance;
            var cells = new Dictionary<long, List<int>>(positions.Length);
            var groups = new int[positions.Length];

            for (var v = 0; v < positions.Length; v++)
            {
                var point = positions[v];
                var cx = Mathf.FloorToInt(point.x / tolerance);
                var cy = Mathf.FloorToInt(point.y / tolerance);
                var cz = Mathf.FloorToInt(point.z / tolerance);
                var group = -1;

                for (var dx = -1; dx <= 1 && group < 0; dx++)
                for (var dy = -1; dy <= 1 && group < 0; dy++)
                for (var dz = -1; dz <= 1 && group < 0; dz++)
                {
                    if (!cells.TryGetValue(CellKey(cx + dx, cy + dy, cz + dz), out var occupants)) continue;

                    for (var i = 0; i < occupants.Count; i++)
                        if ((positions[occupants[i]] - point).sqrMagnitude <= squared)
                        {
                            group = groups[occupants[i]];
                            break;
                        }
                }

                if (group < 0) group = groupCount++;

                groups[v] = group;
                var own = CellKey(cx, cy, cz);
                if (!cells.TryGetValue(own, out var ownList))
                {
                    ownList = new List<int>(2);
                    cells[own] = ownList;
                }

                ownList.Add(v);
            }

            var sizes = new int[groupCount];
            for (var v = 0; v < positions.Length; v++) sizes[groups[v]]++;
            for (var g = 0; g < groupCount; g++)
                if (sizes[g] > widestGroup)
                    widestGroup = sizes[g];

            return groups;
        }

        private static long CellKey(int x, int y, int z) =>
            ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
    }
}
#endif
