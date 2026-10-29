using UnityEngine;
using UnityEngine.AI;
using Zombera.Systems;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        [Header("Baked NavMesh Cache")]
        [Tooltip("Load each tile's NavMesh from the world-build bake instead of rebuilding it. The editor world-build " +
                 "pipeline writes the cache; a tile with no cached entry still bakes exactly as before.")]
        [SerializeField]
        private bool useBakedNavMeshCache = true;

        [Tooltip("Most tiles one bootstrap rebuild may queue at once, nearest-to-focus first. Bounds the burst to the " +
                 "area the loading stage is actually waiting for; remaining tiles stream in as the player moves.")]
        [SerializeField]
        [Range(1, 64)]
        private int maxTilesPerRebuildBurst = 9;

        /// <summary>
        ///     Most tiles one bootstrap rebuild may queue at once.
        /// </summary>
        /// <remarks>
        ///     Exposed so a caller that drives rebuild bursts can tell "the burst is doing its job" from "the burst
        ///     is being re-issued in a loop" - the loop is invisible from the outside otherwise, because every tile
        ///     it loads is a legitimate cache hit.
        /// </remarks>
        public int MaxTilesPerRebuildBurst => Mathf.Max(1, maxTilesPerRebuildBurst);

        /// <summary>
        ///     Agent type the tile bake bakes for in primary-only mode (0 = Unity's default humanoid). Door
        ///     links must use the same id or their agent will not traverse them.
        /// </summary>
        public int PrimaryAgentTypeId => primaryAgentTypeId;

        private MovementGroundingProfile ResolveNavMeshBakeProfile()
        {
            return MovementGroundingSettings.Active;
        }

        private void ApplyActiveNavMeshBuildSettings(ref NavMeshBuildSettings settings)
        {
            ResolveNavMeshBakeProfile().ApplyNavMeshBuildSettings(ref settings);
        }
    }
}
