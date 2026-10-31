// The one pure answer to "is this world tile ready for player structures?" (B3).
//
// WHY THE STATE IS A NUMBER HERE. Zombera.Core must not reference Zombera.World, so WorldTileState cannot
// appear in this file. The members below MIRROR that enum exactly and the host passes (int)tile.State.
// The meaning copies StreamingNavMeshTileService's existing fallback: a loaded world is adopted at
// TerrainReady, so waiting for ContentReady would wait forever on a standing world. Every caller defers
// to this class, and no caller advances a tile's state to get past it.
namespace Zombera.Building
{
    /// <summary>Mirror of the world-tile stage values plus the single readiness rule.</summary>
    public static class StructureTileStateRule
    {
        public const int AllocatedState = 1;
        public const int TerrainReadyState = 2;
        public const int InfrastructureReadyState = 3;
        public const int ContentReadyState = 4;
        public const int NavigationReadyState = 5;
        public const int GameplayReadyState = 6;

        /// <summary>
        ///     The minimum stage a player structure can spawn on. TerrainReady is both the truthful state of
        ///     a loaded world (its content came from the editor pipeline, nothing was applied this session)
        ///     and the state the NavMesh bake queue already falls back to.
        /// </summary>
        public const int MinimumReadyState = TerrainReadyState;

        /// <summary>True when <paramref name="tileState"/> is at or beyond the spawn threshold.</summary>
        public static bool IsReadyForStructures(int tileState) => tileState >= MinimumReadyState;
    }
}
