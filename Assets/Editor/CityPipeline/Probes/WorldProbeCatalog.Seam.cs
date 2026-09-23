#if UNITY_EDITOR
// WorldProbeCatalog.Seam.cs
// The seam probe: does a hard cut run along the TERRAIN TILE BOUNDARY in the alphamaps?
//
// WHY THIS EXISTS, AND WHY IT IS NOT paint-blend. paint-blend measures the SHAPE OF TRANSITIONS -
// crossfade width, largest single-texel step - and it does so strictly INSIDE tiles, because that is where
// a transition lives. So it can report a healthy population of smooth ramps while every tile edge carries
// a cut, and in fact it did. The hypothesis this probe tests cannot be seen from inside a tile at all: the
// painter softens each alphamap with a box blur whose window is CLAMPED at the buffer edge
// (AlphamapSoftBlendUtility.BlurRowHorizontalPlanar / BlurColumnVerticalPlanarLerp), so the blur is
// progressively WEAKER within `radius` texels of every edge - interior texels get full feathering, edge
// texels get almost none, and the taper restarts in the neighbouring tile.
//
// THE MEASUREMENT IS A RATIO, NOT A MAGNITUDE. An absolute step at the seam proves nothing: terrain paint
// legitimately changes across tile boundaries wherever a real regional boundary lands there. What cannot
// be legitimate is a seam step that is LARGE COMPARED WITH the ordinary per-texel change immediately
// around it. So each row contributes
//
//     ratio = max-layer |left[last] - right[first]|   /   typical max-layer |adjacent texel delta|
//
// and the statistic that decides the question is the MEDIAN ratio over many rows. One row crossing a
// canyon gives a big single ratio; a blur artifact gives the same ratio on essentially every row, because
// it is a property of the buffer, not of the world. The tail share (rows over 3x) separates those two
// cases, and it is why a median and a share are both reported.
//
// This file owns the probe entry point and the grid indexing. The measurement lives in
// WorldProbeCatalog.Seam.Measure.cs and the report in WorldProbeCatalog.Seam.Report.cs.
//
// Budget unit is the alphamap ROW, matching paint-blend: 2 rows per (tile pair, row sample), so one
// straddle costs 2. The budget is declared in WorldProbeCatalog.Registry.cs.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string SeamProbe = "seam";

        /// <summary>
        ///     Tile pairs measured, walked row-major so a partial run still spans the grid. Each pair also
        ///     enables the one-axis tile-edge comparison, so this is roughly a third of the rows read.
        /// </summary>
        private const int SeamMaxPairs = 96;

        private static EditorJobResult RunSeam(int sampleBudget)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return EditorJobResult.Failure("no active terrain; build the world first");

            if (!TryIndexTerrainGrid(terrains, out var grid, out var tileSize, out var reason))
                return EditorJobResult.Failure(reason);

            var first = terrains[0] != null ? terrains[0].terrainData : null;
            if (first == null)
                return EditorJobResult.Failure("first active terrain has no TerrainData");

            var width = first.alphamapWidth;
            var height = first.alphamapHeight;
            if (width < 4 || height < 4)
                return EditorJobResult.Failure(
                    "alphamap is " + width + "x" + height + "; too small to measure a seam against");

            var layers = first.alphamapLayers;
            var metresPerTexel = tileSize / Mathf.Max(1, width);
            var budget = Mathf.Max(2, sampleBudget);
            var cache = new AlphaMapCache(grid.Count + 4);

            var column = new SeamTally(SeamHistogramBuckets);
            var row = new SeamTally(SeamHistogramBuckets);
            var edgeColumn = new SeamTally(SeamHistogramBuckets);
            var edgeRow = new SeamTally(SeamHistogramBuckets);
            var pairs = CountAdjacentPairs(grid);
            var measured = 0;
            var enabled = 0;

            var ordered = OrderRegions(grid);
            for (var i = 0; i < ordered.Count; i++)
            {
                if (measured >= SeamMaxPairs)
                    break;

                var from = ordered[i];

                // Right neighbour: this pair IS a vertical seam.
                measured += MeasurePair(grid, from, new Vector2Int(1, 0), width, height, metresPerTexel,
                    SeamRowSamples, column, cache, ref budget, enableEdges: enabled++ < SeamMaxPairs);

                // Top neighbour: a horizontal seam. Halved row count keeps the axis split affordable.
                if (measured < SeamMaxPairs)
                {
                    measured += MeasurePair(grid, from, new Vector2Int(0, 1), width, height, metresPerTexel,
                        SeamRowSamples / 2, row, cache, ref budget, enableEdges: false);
                }
            }

            return EditorJobResult.Success(DescribeSeam(
                tileSize, width, height, layers, grid.Count, pairs, measured, column, row,
                edgeColumn, edgeRow, cache.Count, budget, sampleBudget));
        }

        // ---------------------------------------------------------------- grid indexing

        /// <summary>
        ///     Every loaded tile keyed by its integer grid coordinate. A dictionary rather than arithmetic
        ///     because the loaded set can be a partial grid - a world build in progress, or a scoped
        ///     re-paint - and a missing neighbour must read as "no seam here", not as a wrong tile.
        /// </summary>
        private static bool TryIndexTerrainGrid(
            Terrain[] terrains,
            out Dictionary<Vector2Int, Terrain> grid,
            out float tileSize,
            out string reason)
        {
            grid = new Dictionary<Vector2Int, Terrain>();
            tileSize = 0f;
            reason = null;

            var originX = float.MaxValue;
            var originZ = float.MaxValue;
            for (var i = 0; i < terrains.Length; i++)
            {
                if (terrains[i] != null && terrains[i].terrainData != null)
                {
                    var position = terrains[i].transform.position;
                    if (position.x < originX) originX = position.x;
                    if (position.z < originZ) originZ = position.z;
                }
            }

            if (originX == float.MaxValue)
            {
                reason = "no active terrain has TerrainData";
                return false;
            }

            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null)
                    continue;

                var size = terrain.terrainData.size.x;
                if (size <= 0.01f)
                    continue;

                if (tileSize <= 0f)
                    tileSize = size;
                else if (Mathf.Abs(size - tileSize) > 0.01f)
                {
                    reason = "terrains are not a uniform grid (tile size " + size + " vs " + tileSize + ")";
                    return false;
                }

                var position = terrain.transform.position;
                var key = new Vector2Int(
                    Mathf.RoundToInt((position.x - originX) / size),
                    Mathf.RoundToInt((position.z - originZ) / size));
                grid[key] = terrain;
            }

            if (grid.Count == 0)
            {
                reason = "no terrain tile could be indexed";
                return false;
            }

            return true;
        }

        private static int CountAdjacentPairs(Dictionary<Vector2Int, Terrain> grid)
        {
            var pairs = 0;
            foreach (var entry in grid)
            {
                if (grid.ContainsKey(entry.Key + new Vector2Int(1, 0)))
                    pairs++;
                if (grid.ContainsKey(entry.Key + new Vector2Int(0, 1)))
                    pairs++;
            }

            return pairs;
        }

        /// <summary>
        ///     Pairs walked row-major. Deterministic by construction: a probe whose sample set moves between
        ///     runs cannot be compared against itself, which is the only thing this probe is for.
        /// </summary>
        private static List<Vector2Int> OrderRegions(Dictionary<Vector2Int, Terrain> grid)
        {
            var keys = new List<Vector2Int>(grid.Keys);
            keys.Sort(static (a, b) =>
            {
                var byZ = a.y.CompareTo(b.y);
                return byZ != 0 ? byZ : a.x.CompareTo(b.x);
            });
            return keys;
        }
    }
}
#endif
