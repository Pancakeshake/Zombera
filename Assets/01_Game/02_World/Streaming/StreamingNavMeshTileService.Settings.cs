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

        [Tooltip("World-build pipeline bakes IGNORE cached tiles, rebuild every tile from Recast, and then prune the " +
                 "files of older settings generations. Why: the cache file name carries only a SETTINGS hash, so a " +
                 "regenerated world with unchanged settings would otherwise re-register the OLD tiles and new " +
                 "roads, houses, fences and terrain would never reach the NavMesh. Play-mode loading still reads " +
                 "the cache. Deliberately NOT an input to the cache settings hash - it changes who may read the " +
                 "cache, not what gets baked.")]
        [SerializeField]
        private bool pipelineBakeIgnoresCache = true;

        /// <summary>
        ///     <c>pipelineBakeIgnoresCache</c> as a readable value.
        /// </summary>
        /// <remarks>
        ///     A property rather than a direct read because the only consumer is the editor-only synchronous bake: in
        ///     a PLAYER build the field would then be assigned but never read, and CS0414 would add a warning to this
        ///     file for no behavioural reason. The getter is compiled into both flavours, so the field stays live in
        ///     both - which is also why the field itself is not inside an <c>#if UNITY_EDITOR</c> file.
        /// </remarks>
        private bool PipelineBakeIgnoresCache => pipelineBakeIgnoresCache;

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
