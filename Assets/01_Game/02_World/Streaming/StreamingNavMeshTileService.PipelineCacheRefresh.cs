#if UNITY_EDITOR
// StreamingNavMeshTileService.PipelineCacheRefresh.cs
// Scope: the world-build pipeline's FRESH-BAKE pass - what it reports, the stale cache it deletes for tiles that
// have become water, and the generation prune it is (or is not) allowed to run afterwards.
//
// WHY. The pipeline used to bake through the same cache-FIRST path as play, and a cache file name carries only a
// SETTINGS hash (NavMeshCache -> ResolveNavMeshCacheSettingsHash), so regenerating the world with unchanged
// settings re-registered the OLD tiles: new roads, houses, fences and terrain never reached the NavMesh. The bake
// now sets _bypassNavMeshCacheReads (armed by Settings.pipelineBakeIgnoresCache), which makes
// TryLoadCachedTileNavMesh return null without counting a miss, so the existing Recast path rebuilds and
// OVERWRITES every tile. That alone would leave the previous generations on disk forever, so this file also owns
// the two deletions that keep the folder honest - and the pure rules that stop a scoped, partial or failed bake
// from running either of them (NavMeshCachePruneRules, unit-tested offline).
//
// WHY THE REPORT LIVES HERE TOO. Its new fields are exactly the cache work this file adds, and EditorBake.cs was
// already 460 lines against the repo's 500-line limit; moving the struct is what keeps that file under it.

using System.Collections.Generic;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>One synchronous editor bake pass over an explicit tile list.</summary>
        public readonly struct EditorBakeReport
        {
            public readonly int Requested;
            public readonly int AlreadyReady;
            public readonly int Baked;
            public readonly int SubmergedSkipped;
            public readonly int MissingTerrain;
            public readonly int NoSources;
            public readonly int NoInstances;
            public readonly int NotContentReady;
            public readonly bool TimedOut;
            public readonly int TrianglesBeforeClear;
            public readonly int TrianglesAfterBake;

            /// <summary>Cache reads this pass refused, because a pipeline bake must not reuse an older bake.</summary>
            public readonly int CacheReadsBypassed;

            /// <summary>Cache assets this pass wrote - counted per pass, not per session.</summary>
            public readonly int CacheWritten;

            /// <summary>Stale cache assets deleted for tiles this pass found fully submerged.</summary>
            public readonly int SubmergedCacheDeleted;

            /// <summary>Old-generation cache assets pruned after a complete full-map bake, else 0.</summary>
            public readonly int Pruned;

            /// <summary>Why pruning was skipped, or null when it ran.</summary>
            public readonly string PruneSkipReason;

            /// <summary>Per-agent fingerprint HITs: the tile's bake inputs were unchanged and its cache was reused.</summary>
            public readonly int FingerprintHits;

            /// <summary>Per-agent fingerprint MISSes: the tile is rebuilt and its cache entry rewritten.</summary>
            public readonly int FingerprintMisses;

            /// <summary>Sources whose content had to be fingerprinted weakly (unreadable Mesh, unknown object).</summary>
            public readonly int WeakFingerprints;

            /// <summary>Total milliseconds this pass spent computing fingerprints.</summary>
            public readonly float FingerprintMs;

            /// <summary>Entries the generation's manifest held when this pass loaded it.</summary>
            public readonly int ManifestEntryCount;

            /// <summary>False when the generation had no manifest, so every tile was a MISS.</summary>
            public readonly bool ManifestLoaded;

            public EditorBakeReport(
                int requested, int alreadyReady, int baked, int submergedSkipped, int missingTerrain,
                int noSources, int noInstances, int notContentReady, bool timedOut,
                int trianglesBeforeClear = 0, int trianglesAfterBake = 0,
                int cacheReadsBypassed = 0, int cacheWritten = 0, int submergedCacheDeleted = 0,
                int pruned = 0, string pruneSkipReason = null,
                int fingerprintHits = 0, int fingerprintMisses = 0, int weakFingerprints = 0,
                float fingerprintMs = 0f, int manifestEntryCount = 0, bool manifestLoaded = false)
            {
                Requested = requested;
                AlreadyReady = alreadyReady;
                Baked = baked;
                SubmergedSkipped = submergedSkipped;
                MissingTerrain = missingTerrain;
                NoSources = noSources;
                NoInstances = noInstances;
                NotContentReady = notContentReady;
                TimedOut = timedOut;
                TrianglesBeforeClear = trianglesBeforeClear;
                TrianglesAfterBake = trianglesAfterBake;
                CacheReadsBypassed = cacheReadsBypassed;
                CacheWritten = cacheWritten;
                SubmergedCacheDeleted = submergedCacheDeleted;
                Pruned = pruned;
                PruneSkipReason = pruneSkipReason;
                FingerprintHits = fingerprintHits;
                FingerprintMisses = fingerprintMisses;
                WeakFingerprints = weakFingerprints;
                FingerprintMs = fingerprintMs;
                ManifestEntryCount = manifestEntryCount;
                ManifestLoaded = manifestLoaded;
            }

            /// <summary>True when every requested tile is usable or legitimately has no walkable surface.</summary>
            public bool AllReady => Requested > 0 && AlreadyReady + Baked + SubmergedSkipped >= Requested;

            public string Describe() =>
                "requested=" + Requested + " alreadyReady=" + AlreadyReady + " baked=" + Baked +
                " submergedSkipped=" + SubmergedSkipped +
                " notContentReady=" + NotContentReady +
                " missingTerrain=" + MissingTerrain + " noSources=" + NoSources +
                " noInstances=" + NoInstances + (TimedOut ? " TIMED-OUT" : string.Empty) +
                " navMeshTrisBeforeClear=" + TrianglesBeforeClear + " afterBake=" + TrianglesAfterBake +
                " cacheReadsBypassed=" + CacheReadsBypassed + " cacheWritten=" + CacheWritten +
                " submergedCacheDeleted=" + SubmergedCacheDeleted + " pruned=" + DescribePrune() +
                " fingerprintHits=" + FingerprintHits + " fingerprintMisses=" + FingerprintMisses +
                " weakFingerprints=" + WeakFingerprints +
                " fingerprintMs=" + FingerprintMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                " manifest=" + DescribeManifest();

            /// <summary>A count when the prune ran, <c>skipped:&lt;reason&gt;</c> when it did not.</summary>
            private string DescribePrune() =>
                PruneSkipReason == null ? Pruned.ToString() : "skipped:" + PruneSkipReason;

            /// <summary><c>loaded n entries</c> when the manifest was read, <c>absent</c> when it was not.</summary>
            private string DescribeManifest() =>
                ManifestLoaded ? "loaded " + ManifestEntryCount + " entries" : "absent";
        }

        /// <summary>
        ///     Cache-asset deletions for one submerged tile, when this pass is a cache-bypassing pipeline bake.
        /// </summary>
        /// <remarks>
        ///     A tile that is now entirely under water must not keep the NavMesh a previous world generation baked
        ///     for it: the runtime cache would load walkable ground where there is now sea, and nothing in play can
        ///     tell that from a legitimate hit. Gated on the bypass so an ordinary runtime bake - which never wrote
        ///     this generation's files - cannot delete them.
        /// </remarks>
        private int DeleteSubmergedTileCacheIfBypassing(
            WorldTileCoord coord, IReadOnlyList<int> agentTypeIds, bool bypassed)
        {
            if (!bypassed || agentTypeIds == null) return 0;

            var removed = 0;
            for (var i = 0; i < agentTypeIds.Count; i++)
            {
                if (DeleteCurrentGenerationCachedTileNavMesh(coord, agentTypeIds[i])) removed++;
            }

            return removed;
        }

        /// <summary>
        ///     The agent types a submerged tile's cache could exist for, or null when this pass is not bypassing.
        /// </summary>
        /// <remarks>
        ///     Resolved ONCE per pass and copied, because <c>CollectAgentTypeIds</c> returns the service's SHARED
        ///     buffer and every later tile bake refills it - a reference held across the loop would describe the
        ///     last tile baked, not the tile being skipped.
        /// </remarks>
        private List<int> ResolveSubmergedCacheAgentTypeIds(bool bypassed) =>
            bypassed ? new List<int>(CollectAgentTypeIds()) : null;

        /// <summary>Tiles a catalog holds, or 0 when there is no catalog - so the caller needs no branch.</summary>
        private static int CatalogTileCount(WorldTileCatalog catalog) => catalog != null ? catalog.Count : 0;

        /// <summary>
        ///     Prunes the other generations when <see cref="NavMeshCachePruneRules" /> allows it, and reports why
        ///     when it does not.
        /// </summary>
        /// <remarks>
        ///     Uses THIS service's hash through <see cref="PruneOtherGenerationCachedTiles" />, never the static
        ///     <c>PruneStaleCachedTiles</c> wrapper: that one resolves its service by FindFirstObjectByType, which
        ///     picks by search order when the scene holds two services and would then prune to the wrong
        ///     generation - the same ambiguity <c>BakeTilesForBoundsEditor</c> documents for its service/backend
        ///     pair.
        /// </remarks>
        private int PruneAfterPipelineBake(
            bool bypassed, bool timedOut, int failures, int requested, int catalogCount, out string skipReason)
        {
            skipReason = NavMeshCachePruneRules.SkipReason(bypassed, timedOut, failures, requested, catalogCount);
            if (skipReason != null) return 0;

            var removed = PruneOtherGenerationCachedTiles();

            // The manifest describes files. After a prune - and after any submerged-tile delete - an entry whose asset
            // is gone must go too, or the report would count a phantom entry as a possible HIT next pass.
            _tileFingerprintPass?.DropMissingAssets();
            return removed;
        }
    }
}
#endif
