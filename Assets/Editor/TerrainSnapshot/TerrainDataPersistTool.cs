// TerrainDataPersistTool.cs
// Makes a RUNTIME TerrainData into a project asset, which is the precondition Unity's terrain paint tools require.
//
// WHY THIS IS NEEDED AT ALL. The world builder allocates its tiles with `new TerrainData { ... }` and hands them to
// `Terrain.CreateTerrainGameObject` (WorldTerrainGridAllocator.AllocateTile), and it never calls
// AssetDatabase.CreateAsset. The TerrainData therefore lives only in memory, owned by the scene, and
// `EditorUtility.IsPersistent(terrainData)` is False. Unity will not offer the Paint Texture tool on a TerrainData
// that has nowhere durable to write alphamaps into, so a generated tile cannot be hand-painted in the Inspector -
// even though the Terrain component, the collider and all 32 terrain layers are present and correct.
//
// WHAT THIS DOES NOT DO. It does not change the terrain, its heights, its paint or its layers. It converts the
// existing TerrainData object in place from "scene-owned" to "asset-backed" and re-assigns it, so afterwards the
// Inspector treats the tile exactly like a hand-made one. Heights and alphamaps are written to the asset as they
// already are - the only difference is where they are stored.
//
// TREAT THE ASSET AS SCRATCH. The next ResetGeneratedWorld destroys these terrains and allocates fresh in-memory
// ones, which orphans whatever this wrote. It exists to make a hand-paint experiment possible, not to be a
// permanent home for the world's terrain data.

using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.TerrainSnapshot
{
    public static class TerrainDataPersistTool
    {
        /// <summary>Scratch folder for the test assets. Deliberately not a Resources folder.</summary>
        public const string TestFolder = "Assets/00_Scenes/01_Test_Dev/World_Gen/_PaintTest";

        /// <summary>
        ///     Converts one named tile's runtime TerrainData into an asset and re-assigns it.
        /// </summary>
        /// <remarks>
        ///     Returns a status string rather than throwing, because the caller is normally an MCP reflection call
        ///     where the return value IS the report. Every early exit names the specific precondition that failed, so a
        ///     refusal is diagnosable without opening the editor.
        /// </remarks>
        public static string PersistOne(string terrainName)
        {
            if (string.IsNullOrWhiteSpace(terrainName))
                return "persist failed: a terrain name is required, e.g. Terrain_0_0";

            var terrain = FindTerrain(terrainName);
            if (terrain == null)
                return $"persist failed: no Terrain named '{terrainName}' in the open scene(s)";

            var data = terrain.terrainData;
            if (data == null)
                return $"persist failed: '{terrainName}' has no TerrainData";

            if (EditorUtility.IsPersistent(data))
                return $"already persistent: '{terrainName}' -> {AssetDatabase.GetAssetPath(data)}";

            var path = TestFolder + "/" + terrainName + "_TerrainData.asset";
            try
            {
                EnsureFolder(TestFolder);
                // Reusing the SAME TerrainData object is the point: copying into a fresh one would duplicate the
                // heightmap and the 512x512x32 alphamap in memory first, which on a real tile is tens of megabytes
                // spent to achieve nothing the in-place conversion does not.
                AssetDatabase.CreateAsset(data, path);
                AssetDatabase.SaveAssets();
                var reloaded = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
                if (reloaded == null)
                    return $"persist FAILED: wrote '{path}' but it did not load back as a TerrainData";

                terrain.terrainData = reloaded;
                EditorUtility.SetDirty(terrain);
            }
            catch (Exception exception)
            {
                return "persist failed: " + exception.GetType().Name + ": " + exception.Message;
            }

            return $"persisted '{terrainName}' -> {path}  isPersistent=" +
                   EditorUtility.IsPersistent(terrain.terrainData) +
                   $"  alphamap={data.alphamapWidth}x{data.alphamapHeight}x{data.alphamapLayers} " +
                   $"layers={data.terrainLayers.Length}. Select the tile and the Paint Texture tool should now be usable.";
        }

        /// <summary>Reports whether a tile's TerrainData is asset-backed, without changing anything.</summary>
        public static string Status(string terrainName)
        {
            var terrain = FindTerrain(terrainName);
            if (terrain == null)
                return $"status: no Terrain named '{terrainName}'";
            var data = terrain.terrainData;
            if (data == null)
                return $"status '{terrainName}': no TerrainData";

            var assetPath = AssetDatabase.GetAssetPath(data);
            return $"status '{terrainName}': isPersistent={EditorUtility.IsPersistent(data)} " +
                   $"assetPath='{assetPath}' " +
                   $"alphamap={data.alphamapWidth}x{data.alphamapHeight}x{data.alphamapLayers} " +
                   $"layers={(data.terrainLayers != null ? data.terrainLayers.Length : 0)} " +
                   $"sceneDirty={terrain.gameObject.scene.isDirty}";
        }

        /// <summary>
        ///     Verifies a persisted tile still holds exactly the heights and paint it held before the conversion.
        /// </summary>
        /// <remarks>
        ///     THE CONVERSION MUST BE PROVEN LOSSLESS BEFORE IT IS REPEATED 143 TIMES. `AssetDatabase.CreateAsset`
        ///     writes the TerrainData through Unity's serializer, and the live in-memory object is then replaced by the
        ///     reloaded asset, so a field the serializer dropped would be gone from the scene immediately and silently -
        ///     visible only as a world that went flat or unpainted after the next domain reload. The check is exact
        ///     rather than approximate because the snapshot captured BEFORE the conversion used the same packing code
        ///     and recorded SHA256 per tile in its manifest: repacking the live terrain and comparing hashes answers
        ///     "is this bit-for-bit what it was" rather than "does it look right".
        /// </remarks>
        public static string VerifyOne(string terrainName, string snapshotLabel)
        {
            var terrain = FindTerrain(terrainName);
            if (terrain?.terrainData == null)
                return $"verify failed: no TerrainData for '{terrainName}'";

            var dir = TerrainSnapshotIO.SnapshotDir(snapshotLabel);
            var manifest = TerrainSnapshotCapture.ReadManifest(dir);
            if (manifest == null)
                return $"verify failed: no snapshot manifest at {dir}";

            TerrainSnapshotEntry entry = null;
            foreach (var candidate in manifest.terrains)
            {
                if (candidate != null && string.Equals(candidate.name, terrainName, StringComparison.Ordinal))
                {
                    entry = candidate;
                    break;
                }
            }

            if (entry == null)
                return $"verify failed: '{snapshotLabel}' holds no entry for '{terrainName}'";

            var alpha = TerrainSnapshotPacking.PackAlphamap(terrain.terrainData, out var w, out _, out var layers, out _);
            var height = TerrainSnapshotPacking.PackHeightmap(terrain.terrainData, out _);
            var alphaHash = TerrainSnapshotIO.HashBytes(alpha);
            var heightHash = TerrainSnapshotIO.HashBytes(height);
            var alphaOk = string.Equals(alphaHash, entry.alphaHash, StringComparison.Ordinal);
            var heightOk = string.Equals(heightHash, entry.heightHash, StringComparison.Ordinal);

            return $"verify '{terrainName}' vs '{snapshotLabel}': paint={(alphaOk ? "IDENTICAL" : "DIFFERS")} " +
                   $"height={(heightOk ? "IDENTICAL" : "DIFFERS")}  ({w}x{layers} layers, " +
                   $"asset={AssetDatabase.GetAssetPath(terrain.terrainData)})";
        }

        /// <summary>
        ///     Persists up to <paramref name="maxTiles"/> not-yet-persisted tiles and returns the running total.
        /// </summary>
        /// <remarks>
        ///     Chunked for the same reason <c>TerrainSnapshotCapture</c> is: each tile writes a multi-megabyte asset and
        ///     forces an import, so doing all 144 in one MCP call would run past the client timeout and be re-executed.
        ///     Skipping already-persistent tiles makes a repeat call - including a retried one - continue rather than
        ///     start over, which is what makes that safe.
        /// </remarks>
        public static string PersistChunk(int maxTiles, string namePrefix = "Terrain_")
        {
            var terrains = UnityEngine.Object.FindObjectsByType<Terrain>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            Array.Sort(terrains, (a, b) => string.CompareOrdinal(a != null ? a.name : string.Empty,
                b != null ? b.name : string.Empty));

            var limit = Mathf.Max(1, maxTiles);
            var done = 0;
            var skipped = 0;
            var failed = 0;
            string lastError = null;
            foreach (var terrain in terrains)
            {
                if (terrain?.terrainData == null)
                    continue;
                if (!string.IsNullOrEmpty(namePrefix) && !terrain.name.StartsWith(namePrefix, StringComparison.Ordinal))
                    continue;
                if (EditorUtility.IsPersistent(terrain.terrainData))
                    continue;

                if (done >= limit)
                {
                    skipped++;
                    continue;
                }

                var report = PersistOne(terrain.name);
                if (report.StartsWith("persisted", StringComparison.Ordinal))
                {
                    done++;
                    continue;
                }

                failed++;
                lastError = report;
            }

            var total = 0;
            var persisted = 0;
            foreach (var terrain in terrains)
            {
                if (terrain?.terrainData == null)
                    continue;
                total++;
                if (EditorUtility.IsPersistent(terrain.terrainData))
                    persisted++;
            }

            return $"persistChunk wrote={done} remaining={skipped} failed={failed} total={persisted}/{total}" +
                   (lastError != null ? "  lastError=" + lastError : string.Empty);
        }

        private static Terrain FindTerrain(string name)
        {
            var terrains = UnityEngine.Object.FindObjectsByType<Terrain>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var terrain in terrains)
            {
                if (terrain != null && string.Equals(terrain.name, name, StringComparison.Ordinal))
                    return terrain;
            }

            return null;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;

            var parent = Path.GetDirectoryName(folder);
            var leaf = Path.GetFileName(folder);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(leaf))
                throw new InvalidOperationException("not a creatable asset folder: " + folder);
            AssetDatabase.CreateFolder(parent.Replace('\\', '/'), leaf);
        }

        [MenuItem("Tools/World/Terrain Snapshot/Persist Terrain_0_0 TerrainData (paint test)")]
        private static void PersistFirstTileFromMenu()
        {
            var report = PersistOne("Terrain_0_0");
            Debug.Log("[TerrainDataPersistTool] " + report);
        }
    }
}
