// Reads and writes world-index height rects through the tile surfaces. A world
// sample on a shared edge belongs to BOTH tiles; reads pick any owner and writes
// go through the handler's per-tile scatter so both copies stay identical.
using System;

namespace Zombera.Landscaping
{
    internal static class LandscapeSurfaceIO
    {
        public static bool TryRead(ITerrainSurfaceSource source, int x0, int z0, int width, int height,
                                   float[] destination)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            int count = width * height;
            if (destination.Length < count)
            {
                throw new ArgumentException("Destination buffer is too small.", nameof(destination));
            }

            Array.Clear(destination, 0, count);
            TileSpan span = WorldSampleGrid.GetTileSpan(x0, z0, width, height);
            for (int i = 0; i < span.Count; i++)
            {
                TileLocalRect rect = span[i];
                if (!source.TryGet(rect.TileX, rect.TileZ, out ITerrainTileSurface surface) || surface == null)
                {
                    return false;
                }

                var tileBuffer = new float[rect.Width * rect.Height];
                surface.ReadHeights(rect.LocalX, rect.LocalZ, rect.Width, rect.Height, tileBuffer);
                int destX = rect.TileX * LandscapeConstants.CellsPerTileEdge + rect.LocalX - x0;
                int destZ = rect.TileZ * LandscapeConstants.CellsPerTileEdge + rect.LocalZ - z0;
                for (int z = 0; z < rect.Height; z++)
                {
                    Array.Copy(tileBuffer, z * rect.Width, destination, (destZ + z) * width + destX, rect.Width);
                }
            }

            return true;
        }

        public static bool TrySampleHeight(ITerrainSurfaceSource source, float worldX, float worldZ,
                                           out float height)
        {
            height = 0f;
            int sampleX = WorldSampleGrid.SampleFromMetres(worldX);
            int sampleZ = WorldSampleGrid.SampleFromMetres(worldZ);
            WorldSampleGrid.WorldToTile(sampleX, out int tileX, out int localX);
            WorldSampleGrid.WorldToTile(sampleZ, out int tileZ, out int localZ);
            if (!source.TryGet(tileX, tileZ, out ITerrainTileSurface surface) || surface == null)
            {
                return false;
            }

            var sample = new float[1];
            surface.ReadHeights(localX, localZ, 1, 1, sample);
            height = sample[0];
            return true;
        }

        public static void CopyRegion(float[] source, int sourceWidth, int x, int z, int width, int height,
                                      float[] destination)
        {
            for (int row = 0; row < height; row++)
            {
                Array.Copy(source, (z + row) * sourceWidth + x, destination, row * width, width);
            }
        }
    }
}
