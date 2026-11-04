// Maps a streaming NavMesh tile rect (world XZ metres) onto our integer tile lattice.
// System-only arithmetic: callers pass xMin/zMin/width/height instead of a Unity Rect,
// so the floor() rule is unit-testable offline. The rect CENTRE is used, not a corner,
// so a symmetrically padded service rect still resolves to the same tile.
using System;

namespace Zombera.Landscaping
{
    public static class LandscapeTileMapping
    {
        /// <summary>Tile index containing <paramref name="metres"/> along one axis.</summary>
        public static int TileFromMetres(float metres)
        {
            if (!float.IsFinite(metres))
            {
                return 0;
            }

            return (int)Math.Floor(metres / LandscapeConstants.TileSizeMeters);
        }

        /// <summary>Resolves the tile whose centre lies under a world-space XZ rect.</summary>
        public static void FromRect(float xMin, float zMin, float width, float height,
                                    out int tileX, out int tileZ)
        {
            float centreX = xMin + width * 0.5f;
            float centreZ = zMin + height * 0.5f;
            tileX = TileFromMetres(centreX);
            tileZ = TileFromMetres(centreZ);
        }

        /// <summary>
        ///     Resolves the tile of a TERRAIN ORIGIN in the session grid. Terrains stand on exact tile
        ///     multiples offset by the session origin, so rounding is correct and floor is not: a terrain
        ///     at 999.9999 m from the origin is tile 1, not tile 0. This is the same rule
        ///     <c>TerrainAdoption.TryAdoptOne</c> uses, so an adopted terrain maps to the coordinate the
        ///     catalog adopted it under.
        /// </summary>
        public static void FromTerrainOrigin(float x, float z, float originX, float originZ,
                                             float tileSizeMeters, out int tileX, out int tileZ)
        {
            tileX = 0;
            tileZ = 0;
            if (!float.IsFinite(x) || !float.IsFinite(z) ||
                !float.IsFinite(originX) || !float.IsFinite(originZ) ||
                !float.IsFinite(tileSizeMeters) || tileSizeMeters <= 0f)
            {
                return;
            }

            tileX = (int)Math.Round((x - originX) / tileSizeMeters, MidpointRounding.AwayFromZero);
            tileZ = (int)Math.Round((z - originZ) / tileSizeMeters, MidpointRounding.AwayFromZero);
        }
    }
}
