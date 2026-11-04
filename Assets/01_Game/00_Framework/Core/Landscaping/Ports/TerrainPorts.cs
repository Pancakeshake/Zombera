// The only terrain surface the landscaping runtime is allowed to touch. One
// instance is one 1 km tile (513 x 513 height samples); the Unity shell wraps a
// Terrain, the offline tests wrap an in-memory grid.
namespace Zombera.Landscaping
{
    public interface ITerrainTileSurface
    {
        /// <summary>Heightmap samples along one tile edge (513 on the live grid).</summary>
        int Resolution { get; }

        /// <summary>Reads heights in world metres, row-major [z * width + x].</summary>
        void ReadHeights(int x0, int z0, int width, int height, float[] metres);

        /// <summary>Writes heights in world metres, row-major [z * width + x].</summary>
        void WriteHeightsDelayLod(int x0, int z0, int width, int height, float[] metres);

        /// <summary>One whole-terrain LOD/vegetation pass; deliberately rate-limited.</summary>
        void SyncHeightmap();

        /// <summary>False when the terrain has no alphamap layers or the Dirt layer is out of range.</summary>
        bool CanPaintDirt { get; }

        /// <summary>Paints the semantic Dirt layer over the rect; caller guards with CanPaintDirt.</summary>
        void PaintDirt(int x0, int z0, int width, int height);

        /// <summary>Removes every tree instance inside the world rect; returns the removed count.</summary>
        int RemoveTreesInside(WorldRectXZ rect);
    }

    public interface ITerrainSurfaceSource
    {
        bool TryGet(int tileX, int tileZ, out ITerrainTileSurface surface);
    }
}
