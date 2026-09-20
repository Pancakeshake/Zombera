#if UNITY_EDITOR
// TerrainGridSampler.cs
// O(1) terrain lookup with a HARD sample budget.
//
// WHY: the wedge that motivated this harness came from a probe that scanned every terrain for every
// sample - tens of millions of lookups, unbounded, so it blew past the MCP client timeout and got
// re-executed ~10x. This sampler makes that failure impossible rather than discouraged:
//   * the tile is resolved by arithmetic, not by scanning Terrain.activeTerrains;
//   * every sample decrements a budget, and the budget lives INSIDE the sampling call, so a probe
//     author cannot forget to check it;
//   * when the budget runs out the sampler refuses to sample and raises Exhausted, so the probe
//     aborts with a report long before anything could exceed a client timeout.

using System;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Uniform-grid terrain sampler with a hard, self-enforcing sample budget.</summary>
    public sealed class TerrainGridSampler
    {
        /// <summary>Absolute ceiling on scan iterations inside one crossing search.</summary>
        private const int MaxScanSteps = 20000;

        private readonly Terrain[] _tiles;
        private readonly float _tileSizeX;
        private readonly float _tileSizeZ;
        private readonly Vector2 _origin;
        private readonly int _budget;
        private int _used;

        public int SamplesUsed => _used;
        public int Budget => _budget;

        /// <summary>True once the budget ran out; every later sample refuses.</summary>
        public bool Exhausted { get; private set; }

        /// <summary>False when the active terrains are not a uniform grid; see <see cref="UnsupportedReason"/>.</summary>
        public bool Supported { get; private set; }

        public string UnsupportedReason { get; private set; }

        /// <summary>
        ///     World-space bounding box of the terrain grid: the tiles' footprint in XZ and their full vertical
        ///     extent in Y.
        /// </summary>
        /// <remarks>
        ///     A TERRAIN'S <c>transform.position</c> IS ITS CORNER, NOT ITS CENTRE, and treating it as the centre put
        ///     this box half a tile height too low: it printed <c>-1000..600</c> on the Large tier for a grid that
        ///     really spans <c>-200..1400</c> (<c>seaLevelOffsetY</c> -200 plus <c>terrainVerticalSize</c> 1600). The
        ///     box therefore contradicted <see cref="TrySampleHeight" />, which had it right all along, and it sent a
        ///     diagnosis looking for a terrain 800 m below where the terrain actually was. Y is accumulated from every
        ///     tile's own corner and height so the box stays a true bound even if tiles disagree in elevation.
        ///     <para>
        ///     Only the XZ fields are read by callers; the Y fields exist so the reported box is honest.
        ///     </para>
        /// </remarks>
        public Bounds Bounds { get; }

        public int Columns { get; }

        public int Rows { get; }

        public TerrainGridSampler(int sampleBudget)
        {
            _budget = Mathf.Max(1, sampleBudget);
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
            {
                UnsupportedReason = "no active terrain";
                Bounds = new Bounds(Vector3.zero, Vector3.zero);
                return;
            }

            var first = terrains[0];
            if (first == null || first.terrainData == null)
            {
                UnsupportedReason = "first active terrain has no TerrainData";
                Bounds = new Bounds(Vector3.zero, Vector3.zero);
                return;
            }

            var size = first.terrainData.size;
            if (size.x <= 0.01f || size.z <= 0.01f)
            {
                UnsupportedReason = "terrain size is degenerate (" + size + ")";
                Bounds = new Bounds(Vector3.zero, Vector3.zero);
                return;
            }

            _tileSizeX = size.x;
            _tileSizeZ = size.z;

            var minX = float.MaxValue;
            var minZ = float.MaxValue;
            var maxX = float.MinValue;
            var maxZ = float.MinValue;
            var minY = float.MaxValue;
            var maxY = float.MinValue;
            for (var i = 0; i < terrains.Length; i++)
            {
                var position = terrains[i].transform.position;
                if (position.x < minX) minX = position.x;
                if (position.z < minZ) minZ = position.z;
                if (position.x > maxX) maxX = position.x;
                if (position.z > maxZ) maxZ = position.z;

                var candidate = terrains[i].terrainData;
                if (candidate == null ||
                    Mathf.Abs(candidate.size.x - _tileSizeX) > 0.01f ||
                    Mathf.Abs(candidate.size.z - _tileSizeZ) > 0.01f)
                {
                    UnsupportedReason = "terrains are not a uniform grid (tile " + i + " differs)";
                    Bounds = new Bounds(Vector3.zero, Vector3.zero);
                    return;
                }

                // The tile runs from its corner UP by its height, which is why this is not just position.y.
                if (position.y < minY) minY = position.y;
                var top = position.y + candidate.size.y;
                if (top > maxY) maxY = top;
            }

            _origin = new Vector2(minX, minZ);
            Columns = Mathf.RoundToInt((maxX - minX) / _tileSizeX) + 1;
            Rows = Mathf.RoundToInt((maxZ - minZ) / _tileSizeZ) + 1;
            Bounds = new Bounds(
                new Vector3(minX + (maxX + _tileSizeX - minX) * 0.5f, (minY + maxY) * 0.5f,
                    minZ + (maxZ + _tileSizeZ - minZ) * 0.5f),
                new Vector3(maxX + _tileSizeX - minX, maxY - minY, maxZ + _tileSizeZ - minZ));

            _tiles = new Terrain[Columns * Rows];
            for (var i = 0; i < terrains.Length; i++)
            {
                var position = terrains[i].transform.position;
                var column = Mathf.RoundToInt((position.x - minX) / _tileSizeX);
                var row = Mathf.RoundToInt((position.z - minZ) / _tileSizeZ);
                if (column < 0 || row < 0 || column >= Columns || row >= Rows)
                {
                    UnsupportedReason = "terrain " + i + " falls outside the derived grid";
                    Bounds = new Bounds(Vector3.zero, Vector3.zero);
                    return;
                }

                _tiles[row * Columns + column] = terrains[i];
            }

            Supported = true;
        }

        /// <summary>World-space height in metres, or false when out of range or out of budget.</summary>
        public bool TrySampleHeight(float worldX, float worldZ, out float metres)
        {
            metres = 0f;
            if (!Supported || Exhausted)
                return false;

            if (_used >= _budget)
            {
                Exhausted = true;
                return false;
            }

            _used++;

            var column = Mathf.FloorToInt((worldX - _origin.x) / _tileSizeX);
            var row = Mathf.FloorToInt((worldZ - _origin.y) / _tileSizeZ);
            if (column < 0 || row < 0 || column >= Columns || row >= Rows)
                return false;

            var terrain = _tiles[row * Columns + column];
            if (terrain == null || terrain.terrainData == null)
                return false;

            metres = terrain.SampleHeight(new Vector3(worldX, 0f, worldZ)) + terrain.transform.position.y;
            return true;
        }

        /// <summary>
        /// First x at or above <paramref name="xFrom"/> whose height exceeds
        /// <paramref name="aboveMetres"/>, scanning toward <paramref name="xTo"/>. Bounded twice: by the
        /// shared sample budget and by <see cref="MaxScanSteps"/>.
        /// </summary>
        public bool TryFindCrossing(
            float worldZ,
            float xFrom,
            float xTo,
            float stepMetres,
            float aboveMetres,
            out float crossingX,
            out bool truncated)
        {
            crossingX = 0f;
            truncated = false;
            var step = Mathf.Max(0.05f, Mathf.Abs(stepMetres));
            var direction = xTo >= xFrom ? 1f : -1f;
            var steps = 0;
            for (var x = xFrom; direction > 0f ? x <= xTo : x >= xTo; x += step * direction)
            {
                if (++steps > MaxScanSteps)
                {
                    truncated = true;
                    return false;
                }

                if (Exhausted)
                {
                    truncated = true;
                    return false;
                }

                if (!TrySampleHeight(x, worldZ, out var metres))
                    continue;

                if (metres > aboveMetres)
                {
                    crossingX = x;
                    return true;
                }
            }

            return false;
        }

        /// <summary>One-line budget report for the probe output.</summary>
        public string Describe()
        {
            if (!Supported)
                return "sampler UNSUPPORTED: " + UnsupportedReason;

            return "grid=" + Columns + "x" + Rows + " tile=" + _tileSizeX.ToString("F0") + "m" +
                   " bounds=" + Bounds.min.ToString("F0") + ".." + Bounds.max.ToString("F0") +
                   " samples=" + _used + "/" + _budget + (Exhausted ? " EXHAUSTED" : string.Empty);
        }
    }
}
#endif
