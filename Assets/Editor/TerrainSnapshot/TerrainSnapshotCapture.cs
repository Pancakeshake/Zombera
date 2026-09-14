// TerrainSnapshotCapture.cs
// Captures alphamap + heightmap state for every terrain in the active scene into a labelled snapshot folder.
// Capture is resumable: Begin -> Chunk (repeat) -> End, so a long capture can be driven from MCP without a timeout.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.TerrainSnapshot
{
    public static class TerrainSnapshotCapture
    {
        public const string BaselineLabel = "baseline";
        public const int DefaultChunkSize = 24;

        /// <summary>Wipes/creates the snapshot folder and writes an empty manifest seeded with the layer legend.</summary>
        public static string Begin(string label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return "begin failed: label required";

            var dir = TerrainSnapshotIO.SnapshotDir(label);
            TerrainSnapshotIO.ResetDirectory(dir);

            var terrains = CollectTerrains();
            var manifest = new TerrainSnapshotManifest
            {
                label = label,
                createdUtc = DateTime.UtcNow.ToString("o"),
                scenePath = SceneManager.GetActiveScene().path,
                unityVersion = Application.unityVersion,
                projectRoot = TerrainSnapshotIO.ProjectRoot,
                terrainCount = terrains.Count,
                capturedCount = 0,
                complete = false,
                layers = BuildLayerLegend(terrains),
            };

            WriteManifest(dir, manifest);
            return $"begin label={label} terrains={terrains.Count} dir={dir}";
        }

        /// <summary>Captures up to <paramref name="maxTerrains"/> not-yet-captured terrains.</summary>
        public static string Chunk(string label, int maxTerrains)
        {
            var processed = ProcessChunk(label, maxTerrains);
            var manifest = ReadManifest(TerrainSnapshotIO.SnapshotDir(label));
            var captured = manifest != null ? manifest.capturedCount : -1;
            var total = manifest != null ? manifest.terrainCount : -1;
            return $"chunk label={label} processed={processed} captured={captured}/{total}";
        }

        public static string End(string label)
        {
            var dir = TerrainSnapshotIO.SnapshotDir(label);
            var manifest = ReadManifest(dir);
            if (manifest == null)
                return "end failed: no manifest for " + label;

            manifest.capturedCount = manifest.terrains.Count;
            manifest.complete = manifest.terrains.Count >= manifest.terrainCount;
            WriteManifest(dir, manifest);
            return $"end label={label} captured={manifest.capturedCount}/{manifest.terrainCount} complete={manifest.complete}";
        }

        /// <summary>Begin + all chunks + End. Blocks the editor; prefer chunking for very large worlds.</summary>
        public static string CaptureAll(string label, int chunkSize = DefaultChunkSize)
        {
            var log = new StringBuilder();
            log.AppendLine(Begin(label));

            var guard = 0;
            while (true)
            {
                var processed = ProcessChunk(label, chunkSize);
                log.AppendLine($"chunk processed={processed}");
                if (processed <= 0 || ++guard > 4096)
                    break;
            }

            log.AppendLine(End(label));
            return log.ToString();
        }

        public static TerrainSnapshotManifest ReadManifest(string dir)
        {
            var json = TerrainSnapshotIO.ReadTextIfExists(TerrainSnapshotIO.ManifestPath(dir));
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                return JsonUtility.FromJson<TerrainSnapshotManifest>(json);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[TerrainSnapshot] unreadable manifest at {dir}: {exception.Message}");
                return null;
            }
        }

        /// <summary>Newest snapshot label by manifest timestamp, optionally excluding one label.</summary>
        public static string FindNewestLabel(string excluding = null)
        {
            if (!System.IO.Directory.Exists(TerrainSnapshotIO.RootDir))
                return null;

            string newest = null;
            var newestStamp = DateTime.MinValue;
            foreach (var dir in System.IO.Directory.GetDirectories(TerrainSnapshotIO.RootDir))
            {
                var manifest = ReadManifest(dir);
                if (manifest == null || manifest.label == excluding)
                    continue;
                if (!DateTime.TryParse(manifest.createdUtc, out var stamp))
                    stamp = DateTime.MinValue;
                if (newest != null && stamp <= newestStamp)
                    continue;
                newest = manifest.label;
                newestStamp = stamp;
            }
            return newest;
        }

        internal static List<Terrain> CollectTerrains()
        {
            var found = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var terrains = new List<Terrain>(found);
            terrains.Sort(CompareByGrid);
            return terrains;
        }

        private static int CompareByGrid(Terrain a, Terrain b)
        {
            var byZ = ParseGridIndex(a.name, 2).CompareTo(ParseGridIndex(b.name, 2));
            return byZ != 0 ? byZ : ParseGridIndex(a.name, 1).CompareTo(ParseGridIndex(b.name, 1));
        }

        /// <summary>Reads the X (index 1) or Z (index 2) tile coordinate out of a "Terrain_X_Z" name.</summary>
        internal static int ParseGridIndex(string terrainName, int index)
        {
            if (string.IsNullOrEmpty(terrainName))
                return -1;
            var parts = terrainName.Split('_');
            if (index >= parts.Length)
                return -1;
            return int.TryParse(parts[index], out var value) ? value : -1;
        }

        private static int ProcessChunk(string label, int maxTerrains)
        {
            var dir = TerrainSnapshotIO.SnapshotDir(label);
            var manifest = ReadManifest(dir);
            if (manifest == null || maxTerrains <= 0)
                return 0;

            var alreadyCaptured = new HashSet<string>();
            foreach (var entry in manifest.terrains)
                alreadyCaptured.Add(entry.name);

            var processed = 0;
            foreach (var terrain in CollectTerrains())
            {
                if (processed >= maxTerrains)
                    break;
                if (alreadyCaptured.Contains(terrain.name))
                    continue;
                var entry = CaptureTerrain(terrain, dir);
                if (entry == null)
                    continue;
                manifest.terrains.Add(entry);
                processed++;
            }

            manifest.capturedCount = manifest.terrains.Count;
            manifest.complete = manifest.terrains.Count >= manifest.terrainCount;
            WriteManifest(dir, manifest);
            return processed;
        }

        private static TerrainSnapshotEntry CaptureTerrain(Terrain terrain, string dir)
        {
            var data = terrain.terrainData;
            if (data == null)
                return null;

            var alpha = TerrainSnapshotPacking.PackAlphamap(data, out var width, out _, out var layers, out var stats);
            var height = TerrainSnapshotPacking.PackHeightmap(data, out var heightResolution);

            TerrainSnapshotIO.WriteGzip(TerrainSnapshotIO.AlphaPath(dir, terrain.name), alpha);
            TerrainSnapshotIO.WriteGzip(TerrainSnapshotIO.HeightPath(dir, terrain.name), height);

            var position = terrain.transform.position;
            var size = data.size;
            return new TerrainSnapshotEntry
            {
                name = terrain.name,
                gridX = ParseGridIndex(terrain.name, 1),
                gridZ = ParseGridIndex(terrain.name, 2),
                posX = position.x,
                posY = position.y,
                posZ = position.z,
                sizeX = size.x,
                sizeY = size.y,
                sizeZ = size.z,
                heightmapResolution = heightResolution,
                alphamapResolution = width,
                layerCount = layers,
                layerStackHash = HashLayerStack(data.terrainLayers),
                alphaHash = TerrainSnapshotIO.HashBytes(alpha),
                heightHash = TerrainSnapshotIO.HashBytes(height),
                layerStats = stats,
            };
        }

        private static string HashLayerStack(TerrainLayer[] terrainLayers)
        {
            var parts = new string[terrainLayers.Length];
            for (var i = 0; i < terrainLayers.Length; i++)
            {
                var layer = terrainLayers[i];
                parts[i] = layer == null ? "<null>" : AssetDatabase.GetAssetPath(layer) + "#" + layer.name;
            }
            return TerrainSnapshotIO.HashStrings(parts);
        }

        private static List<TerrainLayerLegend> BuildLayerLegend(List<Terrain> terrains)
        {
            var legend = new List<TerrainLayerLegend>();
            var reference = terrains.Count > 0 ? terrains[0].terrainData : null;
            if (reference == null)
                return legend;

            var layers = reference.terrainLayers;
            for (var i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                var path = layer != null ? AssetDatabase.GetAssetPath(layer) : string.Empty;
                legend.Add(new TerrainLayerLegend
                {
                    index = i,
                    name = layer != null ? layer.name : "layer_" + i,
                    assetPath = path,
                    guid = string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.AssetPathToGUID(path),
                });
            }
            return legend;
        }

        private static void WriteManifest(string dir, TerrainSnapshotManifest manifest)
        {
            TerrainSnapshotIO.EnsureDirectory(dir);
            TerrainSnapshotIO.WriteText(TerrainSnapshotIO.ManifestPath(dir), JsonUtility.ToJson(manifest, true));
        }
    }
}
