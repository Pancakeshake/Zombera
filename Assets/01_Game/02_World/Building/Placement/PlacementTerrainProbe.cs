// Terrain reads for the placement world: cached terrain resolution, slope from TerrainData's normal,
// footprint height error, and the Y used by the ghost/validator. Not a port - the host owns it.
using UnityEngine;
using Zombera.Building;

namespace Zombera.World.Placement
{
    /// <summary>
    /// Resolves the <see cref="Terrain"/> under a world point and answers the three terrain questions the
    /// pure validator asks: slope (#3), footprint height error (#5), and the snapped pose's Y.
    /// </summary>
    /// <remarks>
    /// TERRAIN LOOKUP IS CACHED AND THROTTLED. The host calls this every frame while build mode is on, so
    /// a scene scan must not run per frame: a tile-hinted or previously cached terrain is reused whenever
    /// it contains the point, and the <see cref="Terrain.activeTerrains"/> fallback runs at most once per
    /// <see cref="RescanIntervalSeconds"/>. A terrain miss is reported, never guessed.
    /// </remarks>
    internal sealed class PlacementTerrainProbe
    {
        /// <summary>Slope reported when no terrain covers the point. Fails the check rather than passing it.</summary>
        public const float NoTerrainSlopeDegrees = 90f;

        /// <summary>How often the uncached fallback may scan <see cref="Terrain.activeTerrains"/>.</summary>
        public const float RescanIntervalSeconds = 0.5f;

        /// <summary>Corner samples are inset so a piece exactly on a terrain edge still finds a height.</summary>
        private const float CornerInset01 = 0.9f;

        private Terrain _cached;
        private float _nextRescanTime;

        public void Invalidate()
        {
            _cached = null;
            _nextRescanTime = 0f;
        }

        /// <summary>
        /// Terrain under (x,z). <paramref name="hint"/> is the resolved world tile's terrain and wins when
        /// it covers the point; the cached terrain is next; a throttled active-terrain scan is last.
        /// </summary>
        public bool TryResolve(float x, float z, Terrain hint, out Terrain terrain)
        {
            if (Covers(hint, x, z))
            {
                _cached = hint;
                terrain = hint;
                return true;
            }

            if (Covers(_cached, x, z))
            {
                terrain = _cached;
                return true;
            }

            if (Time.unscaledTime < _nextRescanTime)
            {
                terrain = null;
                return false;
            }

            _nextRescanTime = Time.unscaledTime + RescanIntervalSeconds;
            terrain = FindActiveTerrainAt(x, z);
            _cached = terrain;
            return terrain != null;
        }

        /// <summary>Terrain normal slope in degrees (#3); <see cref="NoTerrainSlopeDegrees"/> when unknown.</summary>
        public float SlopeDegreesAt(float x, float z, Terrain hint)
        {
            if (!TryResolve(x, z, hint, out var terrain) || terrain.terrainData == null)
            {
                return NoTerrainSlopeDegrees;
            }

            var position = terrain.transform.position;
            var size = terrain.terrainData.size;
            if (size.x <= 0f || size.z <= 0f)
            {
                return NoTerrainSlopeDegrees;
            }

            var u = Mathf.Clamp01((x - position.x) / size.x);
            var v = Mathf.Clamp01((z - position.z) / size.z);
            var normal = terrain.terrainData.GetInterpolatedNormal(u, v);
            return Vector3.Angle(normal, Vector3.up);
        }

        /// <summary>Largest minus smallest terrain height under the footprint (#5), in metres.</summary>
        public float HeightError(Footprint2D footprint, Terrain hint)
        {
            if (!TryResolve(footprint.Center.X, footprint.Center.Y, hint, out var terrain))
            {
                // Tile readiness is check #2 and runs before this one, so a missing terrain here is not
                // reported as a pad problem: it reads as flat and cannot mask the tile fault.
                return 0f;
            }

            var min = float.PositiveInfinity;
            var max = float.NegativeInfinity;
            SampleCorner(terrain, footprint, 0f, 0f, ref min, ref max);
            SampleCorner(terrain, footprint, -1f, -1f, ref min, ref max);
            SampleCorner(terrain, footprint, 1f, -1f, ref min, ref max);
            SampleCorner(terrain, footprint, -1f, 1f, ref min, ref max);
            SampleCorner(terrain, footprint, 1f, 1f, ref min, ref max);
            return max >= min ? max - min : 0f;
        }

        /// <summary>World Y of the terrain at (x,z), or <paramref name="fallbackY"/> when no terrain covers it.</summary>
        public float WorldHeightAt(float x, float z, Terrain hint, float fallbackY)
        {
            if (!TryResolve(x, z, hint, out var terrain))
            {
                return fallbackY;
            }

            return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
        }

        private static void SampleCorner(
            Terrain terrain,
            in Footprint2D footprint,
            float signX,
            float signZ,
            ref float min,
            ref float max)
        {
            var local = new Vec2(
                signX * footprint.HalfExtents.X * CornerInset01,
                signZ * footprint.HalfExtents.Y * CornerInset01);
            var world = footprint.ToWorld(local);
            var height = terrain.SampleHeight(new Vector3(world.X, 0f, world.Y)) + terrain.transform.position.y;
            min = Mathf.Min(min, height);
            max = Mathf.Max(max, height);
        }

        private static bool Covers(Terrain terrain, float x, float z)
        {
            if (terrain == null || terrain.terrainData == null)
            {
                return false;
            }

            var position = terrain.transform.position;
            var size = terrain.terrainData.size;
            return x >= position.x && x <= position.x + size.x
                && z >= position.z && z <= position.z + size.z;
        }

        private static Terrain FindActiveTerrainAt(float x, float z)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null)
            {
                return null;
            }

            for (var i = 0; i < terrains.Length; i++)
            {
                if (Covers(terrains[i], x, z))
                {
                    return terrains[i];
                }
            }

            return null;
        }
    }
}
