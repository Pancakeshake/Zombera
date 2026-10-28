// Pure visibility rules for the storey cutaway: per-renderer groups inside one loaded chunk, and the
// Visible / ShadowsOnly / Unloaded state of a whole storey chunk relative to the cut storey.

namespace Zombera.Interiors
{
    public enum HouseRenderGroup : byte
    {
        Roof,
        Floor,
        Ceiling,
        ExteriorWall,
        InteriorWall,
        Stairs,
        Props,
    }

    /// <summary>How a loaded/unloaded chunk should render. Roof is <see cref="HouseChunk.Roof"/>.</summary>
    public enum HouseChunkRender : byte
    {
        Unloaded = 0,
        ShadowsOnly = 1,
        Visible = 2,

        /// <summary>Loaded for physics/doors/NavMesh but every renderer off: the proxy shell is what is seen.</summary>
        RenderersOff = 3,
    }

    public static class HouseCutawayRules
    {
        /// <summary>True = render ShadowsOnly. cutStorey &lt; 0 means no cut and nothing is hidden.</summary>
        public static bool IsHidden(HouseRenderGroup group, int groupStorey, int cutStorey)
        {
            if (cutStorey < 0) return false;
            if (group == HouseRenderGroup.Roof) return true;
            if (groupStorey > cutStorey) return true;
            return groupStorey == cutStorey && group == HouseRenderGroup.Ceiling;
        }

        /// <summary>
        /// The cut storey is Visible, its two neighbours render ShadowsOnly, everything else (and the roof) is
        /// Unloaded. With no cut (negative cutStorey: the house is interactive but not the focus) any loaded chunk
        /// keeps its colliders/doors but draws nothing, so it never z-fights the visible proxy shell.
        /// </summary>
        public static HouseChunkRender ChunkRender(int chunkStorey, int cutStorey)
        {
            if (cutStorey < 0) return HouseChunkRender.RenderersOff;
            if (chunkStorey == HouseChunk.Roof) return HouseChunkRender.Unloaded;
            if (chunkStorey == cutStorey) return HouseChunkRender.Visible;

            var delta = chunkStorey - cutStorey;
            if (delta == 1 || delta == -1) return HouseChunkRender.ShadowsOnly;
            return HouseChunkRender.Unloaded;
        }
    }
}
