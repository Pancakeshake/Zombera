// TerrainSnapshotRestore.cs
// Writes a snapshot's alphamaps + heightmaps back onto the scene terrains and re-syncs MicroSplat controls.
// Uses MicroSplatTerrainBinder.SyncControlTexturesOnly for the re-sync: cheap (_Control0..7 <- alphamapTextures)
// and avoids the vendor Sync() path, which does AssetDatabase work and can rewrite terrainLayers.

using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor.TerrainSnapshot
{
    public static class TerrainSnapshotRestore
    {
        /// <summary>Restores every terrain present in the snapshot. Returns a per-terrain summary log.</summary>
        public static string Run(string label, bool restoreAlphamaps = true, bool restoreHeights = false)
        {
            var dir = TerrainSnapshotIO.SnapshotDir(label);
            var manifest = TerrainSnapshotCapture.ReadManifest(dir);
            if (manifest == null)
                return "restore failed: no manifest at " + dir;

            var terrains = TerrainSnapshotCapture.CollectTerrains();
            var byName = new System.Collections.Generic.Dictionary<string, Terrain>(terrains.Count);
            foreach (var terrain in terrains)
                byName[terrain.name] = terrain;

            var restored = 0;
            var missing = 0;
            Undo.SetCurrentGroupName("Restore terrain snapshot " + label);
            var group = Undo.GetCurrentGroup();

            foreach (var entry in manifest.terrains)
            {
                if (!byName.TryGetValue(entry.name, out var terrain))
                {
                    missing++;
                    continue;
                }
                if (RestoreTerrain(dir, terrain, entry, restoreAlphamaps, restoreHeights))
                    restored++;
            }

            Undo.CollapseUndoOperations(group);
            SceneView.RepaintAll();
            return $"restore label={label} terrains={restored} missing={missing} alphamaps={restoreAlphamaps} heights={restoreHeights}";
        }

        private static bool RestoreTerrain(
            string dir,
            Terrain terrain,
            TerrainSnapshotEntry entry,
            bool restoreAlphamaps,
            bool restoreHeights)
        {
            var data = terrain.terrainData;
            if (data == null)
                return false;

            var touched = false;
            if (restoreAlphamaps)
                touched |= RestoreAlphamap(dir, terrain, data, entry);
            if (restoreHeights)
                touched |= RestoreHeightmap(dir, terrain, data, entry);

            if (!touched)
                return false;

            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(terrain);
            return true;
        }

        private static bool RestoreAlphamap(string dir, Terrain terrain, TerrainData data, TerrainSnapshotEntry entry)
        {
            var packed = TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.AlphaPath(dir, entry.name));
            if (packed == null)
                return false;

            int width = data.alphamapWidth;
            int height = data.alphamapHeight;
            int layers = data.alphamapLayers;
            if (packed.Length != TerrainSnapshotPacking.AlphaEntryCount(width, height, layers))
            {
                Debug.LogWarning($"[TerrainSnapshot] alphamap size mismatch for {entry.name}; skipped");
                return false;
            }

            Undo.RegisterCompleteObjectUndo(data, "Restore terrain alphamaps");
            data.SetAlphamaps(0, 0, TerrainSnapshotPacking.UnpackAlphamap(packed, width, height, layers));
            MicroSplatTerrainBinder.SyncControlTexturesOnly(terrain);
            return true;
        }

        private static bool RestoreHeightmap(string dir, Terrain terrain, TerrainData data, TerrainSnapshotEntry entry)
        {
            var packed = TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.HeightPath(dir, entry.name));
            if (packed == null)
                return false;

            var resolution = data.heightmapResolution;
            if (packed.Length != resolution * resolution * sizeof(float))
            {
                Debug.LogWarning($"[TerrainSnapshot] heightmap size mismatch for {entry.name}; skipped");
                return false;
            }

            Undo.RegisterCompleteObjectUndo(data, "Restore terrain heights");
            data.SetHeights(0, 0, TerrainSnapshotPacking.UnpackHeightmap(packed, resolution));
            return true;
        }

        /// <summary>Convenience: restore the current scene from the most recent snapshot.</summary>
        public static string RunNewest()
        {
            var label = TerrainSnapshotCapture.FindNewestLabel();
            if (label == null)
                return "restore failed: no snapshots found in " + TerrainSnapshotIO.RootDir;
            return Run(label);
        }

        internal static string ActiveSceneName() => SceneManager.GetActiveScene().name;

        internal static bool HasSnapshotFile(string dir, string terrainName)
            => File.Exists(TerrainSnapshotIO.AlphaPath(dir, terrainName));
    }
}
