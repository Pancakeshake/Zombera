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
using UnityEngine;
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

            /// <summary>
            ///     Coordinates of the tiles that MISSed at least one agent type, as <c>x,z;x,z</c>, or
            ///     <c>none</c>. The count above says how many; these say WHICH, so a slot run can compare those
            ///     tiles' cache assets instead of guessing.
            /// </summary>
            public readonly string FingerprintMissTiles;

            /// <summary>Sources whose content had to be fingerprinted weakly (unreadable Mesh, unknown object).</summary>
            public readonly int WeakFingerprints;

            /// <summary>Total milliseconds this pass spent computing fingerprints.</summary>
            public readonly float FingerprintMs;

            /// <summary>Entries the generation's manifest held when this pass loaded it.</summary>
            public readonly int ManifestEntryCount;

            /// <summary>False when the generation had no manifest, so every tile was a MISS.</summary>
            public readonly bool ManifestLoaded;

            /// <summary>
            ///     Aggregate triangles immediately BEFORE the end-of-pass prune, so a drop caused by the prune can
            ///     be told apart from a bake that produced fewer triangles (c5-findings §7, H1).
            /// </summary>
            public readonly int TrianglesBeforePrune;

            /// <summary>
            ///     Sum of each registered tile's OWN triangle count, measured one tile at a time, or -1 when the
            ///     pass baked nothing (see <see cref="MeasureSumPerTileLiveTriangles" />).
            /// </summary>
            public readonly int SumPerTileLiveTris;

            /// <summary>Colliders the activation-independent blocker registry held after the pass.</summary>
            public readonly int RegistryColliders;

            /// <summary>
            ///     Sources this pass took from the registry but NOT from the live physics query. 0 when every
            ///     registered blocker was also visible to physics, which is the all-active pipeline build.
            /// </summary>
            public readonly int RegistryOnlySources;

            public EditorBakeReport(
                int requested, int alreadyReady, int baked, int submergedSkipped, int missingTerrain,
                int noSources, int noInstances, int notContentReady, bool timedOut,
                int trianglesBeforeClear = 0, int trianglesAfterBake = 0,
                int cacheReadsBypassed = 0, int cacheWritten = 0, int submergedCacheDeleted = 0,
                int pruned = 0, string pruneSkipReason = null,
                int fingerprintHits = 0, int fingerprintMisses = 0, int weakFingerprints = 0,
                float fingerprintMs = 0f, int manifestEntryCount = 0, bool manifestLoaded = false,
                int trianglesBeforePrune = 0, int sumPerTileLiveTris = -1,
                int registryColliders = 0, int registryOnlySources = 0,
                string fingerprintMissTiles = null)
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
                FingerprintMissTiles = fingerprintMissTiles;
                WeakFingerprints = weakFingerprints;
                FingerprintMs = fingerprintMs;
                ManifestEntryCount = manifestEntryCount;
                ManifestLoaded = manifestLoaded;
                TrianglesBeforePrune = trianglesBeforePrune;
                SumPerTileLiveTris = sumPerTileLiveTris;
                RegistryColliders = registryColliders;
                RegistryOnlySources = registryOnlySources;
            }

            /// <summary>True when every requested tile is usable or legitimately has no walkable surface.</summary>
            public bool AllReady => Requested > 0 && AlreadyReady + Baked + SubmergedSkipped >= Requested;

            public string Describe() =>
                "requested=" + Requested + " alreadyReady=" + AlreadyReady + " baked=" + Baked +
                " submergedSkipped=" + SubmergedSkipped +
                " notContentReady=" + NotContentReady +
                " missingTerrain=" + MissingTerrain + " noSources=" + NoSources +
                " noInstances=" + NoInstances + (TimedOut ? " TIMED-OUT" : string.Empty) +
                " navMeshTrisBeforeClear=" + TrianglesBeforeClear +
                " trisBeforePrune=" + TrianglesBeforePrune + " afterBake=" + TrianglesAfterBake +
                " sumPerTileLiveTris=" + DescribeSumPerTileLiveTris() +
                " cacheReadsBypassed=" + CacheReadsBypassed + " cacheWritten=" + CacheWritten +
                " submergedCacheDeleted=" + SubmergedCacheDeleted + " pruned=" + DescribePrune() +
                " fingerprintHits=" + FingerprintHits + " fingerprintMisses=" + FingerprintMisses +
                " fingerprintMissTiles=" + (FingerprintMissTiles ?? "none") +
                " weakFingerprints=" + WeakFingerprints +
                " fingerprintMs=" + FingerprintMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                " manifest=" + DescribeManifest() +
                " registryColliders=" + RegistryColliders + " registryOnlySources=" + RegistryOnlySources;

            /// <summary>A count when the prune ran, <c>skipped:&lt;reason&gt;</c> when it did not.</summary>
            private string DescribePrune() =>
                PruneSkipReason == null ? Pruned.ToString() : "skipped:" + PruneSkipReason;

            /// <summary><c>loaded n entries</c> when the manifest was read, <c>absent</c> when it was not.</summary>
            private string DescribeManifest() =>
                ManifestLoaded ? "loaded " + ManifestEntryCount + " entries" : "absent";

            /// <summary>
            ///     The per-tile sum, or <c>n/a</c> when the pass baked nothing: a cache-only pass registered
            ///     already-final assets, so it has no fresh-tile registration to lose (see the measurement's doc).
            /// </summary>
            private string DescribeSumPerTileLiveTris() =>
                SumPerTileLiveTris < 0 ? "n/a" : SumPerTileLiveTris.ToString();
        }

        /// <summary>The end-of-pass numbers, captured in the order that keeps each reading honest.</summary>
        private readonly struct PipelinePassDiagnostics
        {
            public readonly int TrianglesBeforePrune;
            public readonly int TrianglesAfterBake;
            public readonly int SumPerTileLiveTris;
            public readonly int Pruned;
            public readonly string PruneSkipReason;

            public PipelinePassDiagnostics(
                int trianglesBeforePrune, int trianglesAfterBake, int sumPerTileLiveTris,
                int pruned, string pruneSkipReason)
            {
                TrianglesBeforePrune = trianglesBeforePrune;
                TrianglesAfterBake = trianglesAfterBake;
                SumPerTileLiveTris = sumPerTileLiveTris;
                Pruned = pruned;
                PruneSkipReason = pruneSkipReason;
            }
        }

        /// <summary>
        ///     Captures the end-of-pass triangle diagnostics and runs the cache prune, IN THAT ORDER for the
        ///     "before" reading and this order overall:
        ///     trisBeforePrune -> prune -> afterBake -> per-tile sum.
        /// </summary>
        /// <remarks>
        ///     The per-tile sum is measured LAST so its temporary registrations cannot perturb the
        ///     <c>afterBake</c> figure this project has compared across c2's builds (335,179 / 384,839).
        /// </remarks>
        private PipelinePassDiagnostics CapturePipelinePassDiagnostics(
            bool bypassed, bool timedOut, int failures, int requested, int catalogCount, int freshBaked)
        {
            var trianglesBeforePrune = AggregateNavMeshTriangles();
            var pruned = PruneAfterPipelineBake(
                bypassed, timedOut, failures, requested, catalogCount, out var pruneSkipReason);
            var trianglesAfterBake = AggregateNavMeshTriangles();

            // A cache-only pass cannot suffer the build-1 loss (nothing was freshly registered), and measuring
            // every tile would add a full-map triangulation per registered tile to a 5 s cached pass. -1 means
            // "not measured", printed as n/a; a fresh or pruning pass is exactly the diagnostic case.
            var sumPerTileLiveTris = freshBaked > 0 || pruned > 0 ? MeasureSumPerTileLiveTriangles() : -1;

            return new PipelinePassDiagnostics(
                trianglesBeforePrune, trianglesAfterBake, sumPerTileLiveTris, pruned, pruneSkipReason);
        }

        /// <summary>
        ///     Sum of each registered tile's OWN triangle count, measured one instance at a time at a far offset.
        /// </summary>
        /// <remarks>
        ///     WHY NOT THE AGGREGATE. <c>NavMesh.CalculateTriangulation</c> is session-wide, so the aggregate says
        ///     nothing about WHICH tile contributed what - and the build-1 mystery is exactly "some tiles are
        ///     missing from the aggregate" (c5-findings §7, H4). Adding one tile's data again at a far vertical
        ///     offset and diffing the aggregate isolates that tile; c2's audit (c2-tri-audit.cs) proved this works
        ///     even for data the cache has already registered, and this is the same trick in production code.
        ///     The cost is one full triangulation per registered tile, which is why it is gated to a pass that
        ///     actually baked or pruned something.
        /// </remarks>
        private int MeasureSumPerTileLiveTriangles()
        {
            if (_tiles.Count == 0) return 0;

            var baseTriangles = AggregateNavMeshTriangles();
            var offset = new Vector3(0f, 20000f, 0f);
            var sum = 0;

            foreach (var entry in _tiles.Values)
            {
                for (var i = 0; i < entry.Datas.Count; i++)
                {
                    var data = entry.Datas[i];
                    if (data == null) continue;

                    var instance = UnityEngine.AI.NavMesh.AddNavMeshData(data, offset, Quaternion.identity);
                    if (!instance.valid) continue;

                    var triangles = AggregateNavMeshTriangles() - baseTriangles;
                    UnityEngine.AI.NavMesh.RemoveNavMeshData(instance);
                    if (triangles > 0) sum += triangles;
                }
            }

            return sum;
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
