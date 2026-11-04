// D6 "Keep hidden, show note": a read-only count of tiles whose saved digs survived a world regenerate
// but were not applied. The runtime publishes it; the save UI (another owner's file) only reads it.
// Core, so Zombera.UI can read it without referencing Zombera.World.
namespace Zombera.Landscaping
{
    public static class LandscapeTerrainResetNotice
    {
        /// <summary>Tiles kept in the save and hidden from the regenerated terrain. 0 = no note.</summary>
        public static int TileCount { get; private set; }

        public static bool HasNotice => TileCount > 0;

        /// <summary>Runtime-side publish; the UI never calls this.</summary>
        public static void Publish(int tileCount)
        {
            TileCount = tileCount > 0 ? tileCount : 0;
        }
    }
}
