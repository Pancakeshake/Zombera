// Pure decision: may a world-build NavMesh bake delete cached tiles from older settings generations?
//
// WHY THIS EXISTS. The cache file name carries only a SETTINGS hash (StreamingNavMeshTileService.NavMeshCache
// -> ResolveNavMeshCacheSettingsHash), so regenerating the world with unchanged settings re-registers the OLD
// tiles: new roads, houses, fences and terrain never reach the NavMesh. The pipeline therefore bypasses cache
// READS and rebuilds every tile, and afterwards removes the files of the generations it superseded. That second
// half is the dangerous one - a scoped, partial, timed-out or failed bake leaves tiles unbuilt, and pruning would
// then delete the only good NavMesh a region has. So the whole "may I prune?" decision is here, in one place.
//
// WHY IT IS PURE. No UnityEngine, no UnityEditor, no UnityEngine.AI: the six cases (full+clean, bypass off,
// timed out, one failure, scoped, requested 0) run in an offline NUnitLite host -
// artifacts/navmesh-fix/stage-c1/tests/NavMeshCachePruneRulesTests - instead of only inside a running editor.

namespace Zombera.World
{
    /// <summary>
    ///     The whole prune-after-bake decision for the world-build pipeline, plus the reason it declined so the
    ///     bake report can print <c>pruned=skipped:&lt;reason&gt;</c> instead of a bare zero.
    /// </summary>
    public static class NavMeshCachePruneRules
    {
        /// <summary>
        ///     True only for a COMPLETE, clean, full-map pipeline bake. Every other shape of bake leaves the cache
        ///     exactly as it is.
        /// </summary>
        public static bool ShouldPruneAfterPipelineBake(
            bool bypassed, bool timedOut, int failures, int requested, int catalogCount) =>
            SkipReason(bypassed, timedOut, failures, requested, catalogCount) == null;

        /// <summary>
        ///     Null when the bake may prune, otherwise one short token naming the first precondition it failed.
        /// </summary>
        /// <remarks>
        ///     The ORDER below only decides which reason gets reported; it never changes the answer, because any
        ///     single failed precondition is enough. <paramref name="bypassed" /> comes first because a bake that
        ///     reused old tiles did not build the new world at all, so no later fact could make pruning safe.
        /// </remarks>
        /// <param name="bypassed">The pass ignored cached reads and rebuilt from Recast.</param>
        /// <param name="timedOut">The pass ran out of budget before the end of its tile list.</param>
        /// <param name="failures">
        ///     Tiles requested but not built: not ContentReady, missing terrain, no bake sources, or no NavMesh
        ///     instance.
        /// </param>
        /// <param name="requested">Tiles the pass was asked to bake.</param>
        /// <param name="catalogCount">Tiles the world's catalog holds - the size a full-map bake must cover.</param>
        public static string SkipReason(
            bool bypassed, bool timedOut, int failures, int requested, int catalogCount)
        {
            if (!bypassed) return "not-a-pipeline-bypass";
            if (timedOut) return "timed-out";

            // A requested tile that did not get built is a region whose cache entry is its only NavMesh.
            if (failures > 0) return "incomplete";
            if (requested <= 0) return "no-tiles-requested";
            if (catalogCount <= 0) return "empty-catalog";

            // A scoped bake (the fence A/B, a region rebake) covers a subset by design. Deleting files for tiles it
            // never looked at would remove caches that are still the only copy of a good bake.
            if (requested != catalogCount) return "scoped";

            return null;
        }
    }
}
