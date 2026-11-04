// The post-restore NavMesh rebake asks for ONE region per reapplied tile, not one per dug chunk.
// This is the pure merge+clamp behind that request: it is handed the registry's dirty chunk boxes
// (already expressed on the world sample lattice) and returns their union clipped to the tile's own
// XZ band. Y is the dirty chunks' own metre range and is deliberately NOT clipped - a NavMesh bake
// must see the digs' full vertical extent, and Y cannot reach into another tile.
using System.Collections.Generic;

namespace Zombera.Landscaping
{
    public static class LandscapeDirtyRegionUnion
    {
        /// <summary>
        ///     Merges every dirty box into one union and clamps its XZ to the tile's own extent
        ///     (<c>[tile * TileSizeMeters, (tile + 1) * TileSizeMeters]</c>, the same lattice
        ///     <see cref="LandscapeTileRegistry.CopyDirtyRegions" /> emits). False when there is nothing
        ///     to request: no boxes at all, or boxes that do not overlap this tile.
        /// </summary>
        public static bool TryMerge(IReadOnlyList<WorldAabb> boxes, int tileX, int tileZ,
                                    out WorldAabb union)
        {
            union = default;
            if (boxes == null || boxes.Count == 0)
            {
                return false;
            }

            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float minZ = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;
            float maxZ = float.MinValue;
            for (int i = 0; i < boxes.Count; i++)
            {
                WorldAabb box = boxes[i];
                if (box.MinX < minX)
                {
                    minX = box.MinX;
                }

                if (box.MinY < minY)
                {
                    minY = box.MinY;
                }

                if (box.MinZ < minZ)
                {
                    minZ = box.MinZ;
                }

                if (box.MaxX > maxX)
                {
                    maxX = box.MaxX;
                }

                if (box.MaxY > maxY)
                {
                    maxY = box.MaxY;
                }

                if (box.MaxZ > maxZ)
                {
                    maxZ = box.MaxZ;
                }
            }

            float tileMinX = tileX * LandscapeConstants.TileSizeMeters;
            float tileMinZ = tileZ * LandscapeConstants.TileSizeMeters;
            float tileMaxX = tileMinX + LandscapeConstants.TileSizeMeters;
            float tileMaxZ = tileMinZ + LandscapeConstants.TileSizeMeters;
            if (maxX <= tileMinX || minX >= tileMaxX || maxZ <= tileMinZ || minZ >= tileMaxZ)
            {
                return false;
            }

            union = new WorldAabb(
                Clamp(minX, tileMinX, tileMaxX),
                minY,
                Clamp(minZ, tileMinZ, tileMaxZ),
                Clamp(maxX, tileMinX, tileMaxX),
                maxY,
                Clamp(maxZ, tileMinZ, tileMaxZ));
            return true;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
