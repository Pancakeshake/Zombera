// Editor-only verification for the baked NavMesh cache.
//
// WHY THIS EXISTS. The cache is written by the world-build pipeline and read by a playing session, but the world
// build is far too heavy to run as a test. This drives the REAL production path instead of a copy of it: it opens the
// shipped world scene, asks StreamingNavMeshTileService to bake named tiles through the same BakeTileDetailed the
// pipeline uses, and then reports whether the cache was written and whether a reload serves it back. If the cache
// only worked in a test-specific code path it would prove nothing.
//
// HOW TO RUN. Queue it through EditorJobQueue, or call RunBatch from a script-execute. Results land in
// artifacts/navmesh-cache-test.txt - read that file, not the console.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.LiveEdit;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Editor.Diagnostics
{
    /// <summary>Verifies the baked-NavMesh cache round-trips through the production bake path.</summary>
    public static class NavMeshCacheVerification
    {
        private const string WorldScenePath = "Assets/00_Scenes/00_Game/World.unity";
        private const string ReportPath = "artifacts/navmesh-cache-test.txt";

        /// <summary>How many tiles to bake. Small on purpose: each miss costs ~2.5 s of real Recast work.</summary>
        private const int TilesToBake = 6;

        public static void RunDefault() => RunBatch(TilesToBake, pruneFirst: false);

        /// <summary>
        ///     Bakes a handful of tiles, then re-bakes them and asserts the second pass is served from the cache.
        /// </summary>
        /// <remarks>
        ///     The second pass is the actual assertion. A write-only test would pass while the read path stayed
        ///     broken, which is the failure mode that matters - the cache's whole job is to be found again.
        /// </remarks>
        public static void RunBatch(int tilesToBake, bool pruneFirst)
        {
            var report = new StringBuilder();
            var worldScene = EditorSceneManager.GetSceneByPath(WorldScenePath);
            var openedHere = false;

            try
            {
                if (!worldScene.IsValid() || !worldScene.isLoaded)
                {
                    worldScene = EditorSceneManager.OpenScene(WorldScenePath, OpenSceneMode.Additive);
                    openedHere = true;
                }

                report.AppendLine("worldScene loaded=" + worldScene.isLoaded + " name=" + worldScene.name);
                report.AppendLine("cachedAssetsBefore=" + StreamingNavMeshTileService.CountCachedTileAssets());

                if (pruneFirst)
                {
                    var pruned = StreamingNavMeshTileService.PruneStaleCachedTiles();
                    report.AppendLine("prunedStaleAssets=" + pruned);
                    report.AppendLine("cachedAssetsAfterPrune=" + StreamingNavMeshTileService.CountCachedTileAssets());
                }

                var service = UnityEngine.Object.FindFirstObjectByType<StreamingNavMeshTileService>(
                    FindObjectsInactive.Include);
                if (service == null)
                {
                    report.AppendLine("RESULT: no StreamingNavMeshTileService in the World scene");
                    return;
                }

                report.AppendLine("service=" + service.name + " path=" + HierarchyPath(service.transform));

                // THE CATALOG IS EMPTY IN AN EDIT-ONLY WORLD SCENE, and that is not a fault: it is configured by
                // WorldBuilderService.EnsureBuildSession, which only runs for a live session. So the test builds the
                // same session the shipped world was authored with and adopts the standing terrains through
                // TerrainAdoption - the SAME production call the runtime path uses - rather than inventing tiles.
                // Without this the test measured its own scaffolding, not the cache.
                var catalog = ResolveCatalogInScene(worldScene);
                if (catalog == null)
                {
                    report.AppendLine("RESULT: no WorldTileCatalog in the World scene");
                    return;
                }

                var session = BuildSessionFromStandingTerrains(worldScene, report);
                if (!session.HasValue)
                {
                    report.AppendLine("RESULT: could not derive a world session from the standing terrains");
                    return;
                }

                catalog.Configure(session.Value);
                var adopted = TerrainAdoption.Adopt(
                    catalog,
                    session.Value,
                    WorldTileState.TerrainReady,
                    out var adoptionError);

                report.AppendLine("catalog=" + catalog.name + " tiles=" + catalog.Count
                                  + " adopted=" + adopted
                                  + (string.IsNullOrEmpty(adoptionError) ? string.Empty : " note=" + adoptionError));

                var targets = CollectBakeTargets(catalog, worldScene, tilesToBake);
                report.AppendLine("bakeTargets=" + targets.Count);
                if (targets.Count == 0)
                {
                    report.AppendLine("RESULT: no TerrainReady catalog tile had a matching live terrain");
                    return;
                }

                var bake = ResolveBakeMethod(service);
                if (bake == null)
                {
                    report.AppendLine("RESULT: BakeTileDetailed not found - the server-side test needs updating");
                    return;
                }

                service.ResetNavMeshCacheCounters();
                var passOneStarted = DateTime.UtcNow;
                var passOneSuccesses = 0;
                for (var i = 0; i < targets.Count; i++)
                {
                    var outcome = bake.Invoke(service, new object[] { targets[i] });
                    if (outcome != null && outcome.ToString() == "Success") passOneSuccesses++;
                    report.AppendLine("  pass1 tile " + targets[i].Coord + " outcome=" + outcome);
                }

                var passOneSeconds = (DateTime.UtcNow - passOneStarted).TotalSeconds;
                AssetDatabase.SaveAssets();

                report.AppendLine("pass1 seconds=" + passOneSeconds.ToString("0.00")
                                  + " successes=" + passOneSuccesses
                                  + " cacheHits=" + service.CachedTileHits
                                  + " cacheMisses=" + service.CachedTileMisses
                                  + " cacheRejections=" + service.CachedTileRejections);
                report.AppendLine("cachedAssetsAfterPass1=" + StreamingNavMeshTileService.CountCachedTileAssets());

                // Re-import so Resources.Load sees the files this same session just wrote.
                AssetDatabase.Refresh();

                // THE ASSERTION: bake the identical tiles again. Every one must now be a cache hit with no Recast.
                service.ResetNavMeshCacheCounters();
                var passTwoStarted = DateTime.UtcNow;
                var passTwoSuccesses = 0;
                for (var i = 0; i < targets.Count; i++)
                {
                    var outcome = bake.Invoke(service, new object[] { targets[i] });
                    if (outcome != null && outcome.ToString() == "Success") passTwoSuccesses++;
                    report.AppendLine("  pass2 tile " + targets[i].Coord + " outcome=" + outcome);
                }

                var passTwoSeconds = (DateTime.UtcNow - passTwoStarted).TotalSeconds;

                report.AppendLine("pass2 seconds=" + passTwoSeconds.ToString("0.00")
                                  + " successes=" + passTwoSuccesses
                                  + " cacheHits=" + service.CachedTileHits
                                  + " cacheMisses=" + service.CachedTileMisses
                                  + " cacheRejections=" + service.CachedTileRejections);
                report.AppendLine("navMeshTriangles=" + StreamingNavMeshTileService.AggregateNavMeshTriangles());
                report.AppendLine();
                report.AppendLine(BuildVerdict(targets.Count, passOneSeconds, passTwoSeconds,
                    service.CachedTileHits, service.CachedTileMisses));
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
            }
            finally
            {
                if (openedHere && worldScene.IsValid() && worldScene.isLoaded)
                    EditorSceneManager.CloseScene(worldScene, true);

                WriteReport(report.ToString());
            }
        }

        private static string BuildVerdict(
            int tileCount,
            double passOneSeconds,
            double passTwoSeconds,
            int passTwoHits,
            int passTwoMisses)
        {
            if (passTwoHits >= tileCount && passTwoMisses == 0)
            {
                var speedup = passOneSeconds > 0.01 ? passOneSeconds / Math.Max(0.001, passTwoSeconds) : 0;
                return "RESULT: PASS - all " + tileCount + " tiles served from cache on the second pass "
                       + "(bake " + passOneSeconds.ToString("0.00") + "s -> load " + passTwoSeconds.ToString("0.00")
                       + "s, " + speedup.ToString("0.0") + "x faster)";
            }

            return "RESULT: FAIL - second pass hits=" + passTwoHits + " misses=" + passTwoMisses
                   + " of " + tileCount + " tiles (expected all hits, no misses)";
        }

        /// <summary>
        ///     Catalog tiles that are ContentReady AND have a live terrain in this scene, so the bake has sources.
        /// </summary>
        /// <remarks>
        ///     Matched by terrain reference rather than by coordinate arithmetic: the tile's own <c>Terrain</c> is
        ///     what <c>BakeTileDetailed</c> reads, so using anything else could pair a tile with another tile's
        ///     ground and still look like a success.
        /// </remarks>
        private static List<WorldTileInfo> CollectBakeTargets(
            WorldTileCatalog catalog,
            Scene worldScene,
            int limit)
        {
            var all = new List<WorldTileInfo>(256);
            catalog.CopyTilesAtOrAbove(WorldTileState.TerrainReady, all);

            var found = new List<WorldTileInfo>(limit);
            for (var i = 0; i < all.Count && found.Count < limit; i++)
            {
                var info = all[i];
                var terrain = info.Terrain;
                if (terrain == null || terrain.terrainData == null) continue;
                if (terrain.gameObject.scene != worldScene) continue;
                found.Add(info);
            }

            return found;
        }

        private static WorldTileCatalog ResolveCatalogInScene(Scene worldScene)
        {
            var catalogs = UnityEngine.Object.FindObjectsByType<WorldTileCatalog>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < catalogs.Length; i++)
            {
                if (catalogs[i] != null && catalogs[i].gameObject.scene == worldScene)
                    return catalogs[i];
            }

            return null;
        }

        /// <summary>
        ///     Derives the world session from the terrains standing in the scene.
        /// </summary>
        /// <remarks>
        ///     Derived rather than hardcoded: the grid origin is the minimum terrain corner and the side count is the
        ///     square root of the terrain count, so a world authored at a different size cannot silently make this
        ///     test measure a grid that does not exist. The tile size is the project constant the authoring pipeline
        ///     itself uses, so it cannot drift from the real layout.
        /// </remarks>
        private static WorldMapSession? BuildSessionFromStandingTerrains(Scene worldScene, StringBuilder report)
        {
            var terrains = UnityEngine.Object.FindObjectsByType<Terrain>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            var count = 0;
            var minX = float.MaxValue;
            var minZ = float.MaxValue;
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null) continue;
                if (terrain.gameObject.scene != worldScene) continue;

                count++;
                var position = terrain.transform.position;
                if (position.x < minX) minX = position.x;
                if (position.z < minZ) minZ = position.z;
            }

            if (count == 0) return null;

            var side = Mathf.RoundToInt(Mathf.Sqrt(count));
            if (side * side != count)
            {
                report.AppendLine("warning: " + count + " terrains is not a square grid; using side=" + side);
                side = Mathf.Max(1, side);
            }

            var tileSize = WorldMapSizeSettings.TileSizeMeters;
            var session = WorldMapSession.Create(
                WorldMapSizeTierDefaults.Default,
                seed: 1,
                profileVersion: 1,
                originXZ: new Vector2(minX, minZ),
                tilesPerSide: side,
                tileSizeMeters: tileSize);

            report.AppendLine("derivedSession terrains=" + count + " side=" + side
                              + " tileSize=" + tileSize + " origin=(" + minX + ", " + minZ + ")");
            return session;
        }

        private static MethodInfo ResolveBakeMethod(StreamingNavMeshTileService service)
        {
            return service.GetType().GetMethod(
                "BakeTileDetailed",
                BindingFlags.NonPublic | BindingFlags.Instance);
        }

        private static string HierarchyPath(Transform transform)
        {
            var path = transform.name;
            var parent = transform.parent;
            var guard = 0;
            while (parent != null && guard++ < 14)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }

            return path;
        }

        private static void WriteReport(string text)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var path = Path.Combine(root, ReportPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
            File.WriteAllText(path, text);
            Debug.Log("NAVMESH_CACHE_TEST written to " + path);
        }
    }
}
#endif
