// The recorded 1 km tile as an ITerrainSurfaceSource, so the shared decal builder (which only reads) runs
// offline on recorded heights. Writes are refused: the decal never edits terrain.
using System;
using Zombera.Landscaping;

namespace Zombera.LandscapingLab.World
{
    internal sealed class RecordedSurfaceSource : ITerrainSurfaceSource
    {
        private readonly int _tileX;
        private readonly int _tileZ;
        private readonly RecordedTileSurface _surface;

        public RecordedSurfaceSource(WorldData world, int tileX, int tileZ)
        {
            _tileX = tileX;
            _tileZ = tileZ;
            _surface = new RecordedTileSurface(world.BuildTilePatch(tileX, tileZ));
        }

        public bool TryGet(int tileX, int tileZ, out ITerrainTileSurface surface)
        {
            surface = tileX == _tileX && tileZ == _tileZ ? _surface : null;
            return surface != null;
        }
    }

    internal sealed class RecordedTileSurface : ITerrainTileSurface
    {
        private readonly HeightPatch _patch;

        public RecordedTileSurface(HeightPatch patch)
        {
            _patch = patch;
        }

        public int Resolution => _patch.Width;

        public bool CanPaintDirt => false;

        public void ReadHeights(int x0, int z0, int width, int height, float[] metres)
        {
            for (int z = 0; z < height; z++)
            {
                Array.Copy(_patch.Metres, (z0 + z) * _patch.Width + x0, metres, z * width, width);
            }
        }

        public void WriteHeightsDelayLod(int x0, int z0, int width, int height, float[] metres)
        {
            throw new InvalidOperationException("the recorded decal surface is read-only");
        }

        public void SyncHeightmap()
        {
        }

        public void PaintDirt(int x0, int z0, int width, int height)
        {
        }

        public int RemoveTreesInside(WorldRectXZ rect)
        {
            return 0;
        }
    }
}
