#if UNITY_EDITOR
// StreamingNavMeshTileService.NavMeshCache.Editor.cs
// The only part of the baked-NavMesh cache that touches the AssetDatabase.
//
// WHY EDITOR-ONLY AND SEPARATE. Writing the cache is the world-build pipeline's job - it runs in the editor, and
// AssetDatabase does not exist in a player. Keeping every AssetDatabase call in one #if UNITY_EDITOR file means the
// runtime path is unchanged in a build and cannot fail to compile there. The runtime LOAD side uses Resources.Load,
// which is valid in both, so nothing about reading the cache is editor-only.

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>Where baked tiles are written, so the world build and a human can both find them.</summary>
        private const string NavMeshCacheAssetRoot = "Assets/01_Game/02_World/Streaming/Resources/" +
                                                    NavMeshCacheResourcesFolder;

        /// <summary>
        ///     Writes one baked tile to the cache. Returns the asset path written, or null when there is nothing to
        ///     write.
        /// </summary>
        /// <remarks>
        ///     Called from the bake itself rather than from the world-build stage, so it captures exactly the data
        ///     that was registered - a separate export step could drift from what the stage actually produced. The
        ///     name carries the settings hash, so a build under different settings writes new files and leaves the
        ///     old ones unused rather than overwriting them, which keeps an in-flight comparison possible.
        /// </remarks>
        private string TryWriteCachedTileNavMesh(WorldTileCoord coord, int agentTypeId, NavMeshData data)
        {
            if (!useBakedNavMeshCache) return null;
            if (data == null) return null;

            EnsureAssetFolder(NavMeshCacheAssetRoot);
            var assetPath = BuildNavMeshCacheAssetPath(coord, agentTypeId);

            // An existing asset at this exact name is the same tile, agent type and settings hash, so it is a
            // rewrite of identical content. Replacing it keeps the resource name stable and avoids a duplicate.
            if (AssetDatabase.LoadAssetAtPath<NavMeshData>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);

            AssetDatabase.CreateAsset(data, assetPath);
            writtenCacheAssetPaths.Add(assetPath);

            // c2: remember this asset's identity against the fingerprint the pass computed for this tile/agent, so the
            // NEXT pipeline bake can call it a HIT. No pass (a runtime bake under the editor) writes nothing here.
            _tileFingerprintPass?.RecordWritten(assetPath, agentTypeId);
            return assetPath;
        }

        /// <summary>
        ///     The asset path one tile and agent type occupies in THIS session's settings generation.
        /// </summary>
        /// <remarks>
        ///     The single place the write path and the delete path agree on a name, so a submerged tile's stale
        ///     entry cannot be deleted under a subtly different path from the one that would have been written.
        /// </remarks>
        private string BuildNavMeshCacheAssetPath(WorldTileCoord coord, int agentTypeId)
        {
            var fileName = Path.GetFileName(BuildNavMeshCacheResourcePath(coord, agentTypeId)) + ".asset";
            return NavMeshCacheAssetRoot + "/" + fileName;
        }

        /// <summary>
        ///     Deletes this session's cached asset for one tile and agent type, if it exists. True when a file went.
        /// </summary>
        private bool DeleteCurrentGenerationCachedTileNavMesh(WorldTileCoord coord, int agentTypeId)
        {
            var assetPath = BuildNavMeshCacheAssetPath(coord, agentTypeId);
            if (AssetDatabase.LoadAssetAtPath<NavMeshData>(assetPath) == null) return false;
            if (!AssetDatabase.DeleteAsset(assetPath)) return false;

            // The manifest must not keep describing a file that is gone: a submerged tile has no entry to hit.
            _tileFingerprintPass?.ForgetAsset(assetPath);
            return true;
        }

        /// <summary>Creates a nested asset folder, one level at a time, as AssetDatabase requires.</summary>
        private static void EnsureAssetFolder(string assetFolder)
        {
            if (AssetDatabase.IsValidFolder(assetFolder)) return;

            var segments = assetFolder.Split('/');
            var current = segments[0];
            for (var i = 1; i < segments.Length; i++)
            {
                var next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, segments[i]);

                current = next;
            }
        }

        /// <summary>
        ///     Deletes cached tiles whose settings hash no longer matches THIS service's hash, and reports how many
        ///     went.
        /// </summary>
        /// <remarks>
        ///     Only meaningful after a successful bake pass: it is what keeps a settings change from silently
        ///     doubling the cache's size on disk. Scoped to files this class named, so nothing else in the folder is
        ///     at risk, and its caller decides when it is safe - see <c>NavMeshCachePruneRules</c>, which refuses to
        ///     let a scoped, partial, timed-out or non-pipeline bake prune at all.
        /// </remarks>
        public int PruneOtherGenerationCachedTiles()
        {
            if (!AssetDatabase.IsValidFolder(NavMeshCacheAssetRoot)) return 0;

            var expectedSuffix = "_" + ResolveNavMeshCacheSettingsHash().ToString("x8");
            var guids = AssetDatabase.FindAssets("t:NavMeshData", new[] { NavMeshCacheAssetRoot });
            var removed = 0;

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var name = Path.GetFileNameWithoutExtension(path);
                if (!name.StartsWith("tile_", System.StringComparison.Ordinal)) continue;
                if (name.EndsWith(expectedSuffix, System.StringComparison.Ordinal)) continue;

                if (AssetDatabase.DeleteAsset(path)) removed++;
            }

            return removed;
        }

        /// <summary>
        ///     Prunes using the first service in the scene - a convenience wrapper over
        ///     <see cref="PruneOtherGenerationCachedTiles" />.
        /// </summary>
        /// <remarks>
        ///     WHICH SERVICE'S GENERATION IS KEPT IS AMBIGUOUS HERE, and that is exactly why the pipeline must not
        ///     use this overload: <c>FindFirstObjectByType</c> picks by search order, and a hub scene can carry two
        ///     services with different hashes (the same ambiguity <c>BakeTilesForBoundsEditor</c> documents for its
        ///     service/backend pair). The pipeline prunes through its own instance instead, so the generation it
        ///     keeps is the one it just wrote.
        /// </remarks>
        public static int PruneStaleCachedTiles()
        {
            var service = Object.FindFirstObjectByType<StreamingNavMeshTileService>(FindObjectsInactive.Include);
            return service != null ? service.PruneOtherGenerationCachedTiles() : 0;
        }

        /// <summary>Counts cached tile assets currently on disk, whatever their settings hash.</summary>
        public static int CountCachedTileAssets()
        {
            if (!AssetDatabase.IsValidFolder(NavMeshCacheAssetRoot)) return 0;
            return AssetDatabase.FindAssets("t:NavMeshData", new[] { NavMeshCacheAssetRoot }).Length;
        }

        /// <summary>Folder the baked tiles live in, as a project path.</summary>
        public static string NavMeshCacheFolderPath => NavMeshCacheAssetRoot;

        /// <summary>
        ///     The settings hash this session would look for in the cache, for tests and diagnostics.
        /// </summary>
        /// <remarks>
        ///     DERIVED, NEVER STORED. The whole safety property of the cache is that a settings change produces a
        ///     file name that does not exist, so the old files simply stop being used and the caller bakes instead.
        ///     That is invisible from the outside - a stale cache looks exactly like a fast, correct world - so the
        ///     hash needs to be readable to be assertable. The unit test compares this against the hash actually
        ///     encoded in the shipped file names, which fails the moment any input to the bake changes while the
        ///     cache on disk stays put.
        /// </remarks>
        public int ResolveNavMeshCacheSettingsHashForDiagnostics() => ResolveNavMeshCacheSettingsHash();

        /// <summary>Asset paths written during this session, for the bake report.</summary>
        private readonly List<string> writtenCacheAssetPaths = new();

        /// <summary>Number of tiles this session wrote to the cache.</summary>
        public int WrittenCacheAssetCount => writtenCacheAssetPaths.Count;
    }
}
#endif
