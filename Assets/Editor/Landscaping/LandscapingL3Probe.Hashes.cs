#if UNITY_EDITOR
// LandscapingL3Probe.Hashes.cs
// The byte-identity proof the Unity Queue asked for. FNV-1a 64 is taken over the raw four-byte representation
// of every float: the whole 513x513 heightmap and every alphamap layer of ONE tile. The pre hashes are stored
// in the baseline JSON; the post hashes are taken after the in-play restore and again by the edit-mode
// VerifyRestored() entry point. RestoreFromBaseline() writes the stored rect back with SetHeights/SetAlphamaps
// and never saves the asset or the scene.
//
// BOUNDED BY CONSTRUCTION: one terrain, looked up only in Terrain.activeTerrains by the stored name then by
// tile coordinate. Never a world-wide scan, never a second tile. Alphamaps are read in row chunks so the peak
// allocation stays a few MB instead of alphamapRes^2 * layers floats.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Landscaping;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        private const ulong FnvOffset = 1469598103934665603UL;
        private const ulong FnvPrime = 1099511628211UL;
        private const int AlphaChunkRows = 64;

        /// <summary>An adopted terrain is World-scene data that only exists in play, so it unloads with the session.</summary>
        internal const string RestoredByPlaySessionUnload = "play-session-unload";

        private struct TileHashes
        {
            public long height;
            public long alpha;
            public int heightSamples;
            public int alphaSamples;
        }

        private static TileHashes HashTile(Terrain terrain)
        {
            var result = new TileHashes { height = (long)FnvOffset, alpha = (long)FnvOffset };
            if (terrain == null || terrain.terrainData == null)
                return result;

            var data = terrain.terrainData;
            var resolution = data.heightmapResolution;
            if (resolution > 0)
            {
                var heights = data.GetHeights(0, 0, resolution, resolution);
                var hash = FnvOffset;
                for (var z = 0; z < resolution; z++)
                    for (var x = 0; x < resolution; x++)
                        hash = MixFloat(hash, heights[z, x]);
                result.height = (long)hash;
                result.heightSamples = resolution * resolution;
            }

            var layers = data.alphamapLayers;
            var alphaWidth = data.alphamapWidth;
            var alphaHeight = data.alphamapHeight;
            if (layers <= 0 || alphaWidth <= 0 || alphaHeight <= 0)
                return result;

            var alphaHash = FnvOffset;
            var samples = 0;
            for (var z0 = 0; z0 < alphaHeight; z0 += AlphaChunkRows)
            {
                var rows = Mathf.Min(AlphaChunkRows, alphaHeight - z0);
                var chunk = data.GetAlphamaps(0, z0, alphaWidth, rows);
                for (var z = 0; z < rows; z++)
                    for (var x = 0; x < alphaWidth; x++)
                        for (var layer = 0; layer < layers; layer++)
                        {
                            alphaHash = MixFloat(alphaHash, chunk[z, x, layer]);
                            samples++;
                        }
            }

            result.alpha = (long)alphaHash;
            result.alphaSamples = samples;
            return result;
        }

        private static TileHashes HashTile() => HashTile(_terrain);

        private static ulong MixFloat(ulong hash, float value)
        {
            var bits = (uint)BitConverter.SingleToInt32Bits(value);
            hash ^= (byte)(bits & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((bits >> 8) & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((bits >> 16) & 0xFF);
            hash *= FnvPrime;
            hash ^= (byte)((bits >> 24) & 0xFF);
            hash *= FnvPrime;
            return hash;
        }

        // ---------------------------------------------------------------- edit-mode entry points

        /// <summary>
        ///     Hashes the stored tile and reports whether it still matches the pre-edit hashes. When the stored
        ///     terrain is NOT loaded in edit mode (the shipped ADOPTED world: its terrains are World-scene data
        ///     that unload with the play session) the honest answer is not equal=false - it is equal=n/a, plus
        ///     the two counts that prove nothing persistent was touched.
        /// </summary>
        public static string VerifyRestored()
        {
            var started = NowMs();
            if (EditorApplication.isPlaying)
                return "REFUSED: call VerifyRestored after play mode exits; the edit is in memory only.";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "REFUSED: Unity is compiling or updating; retry once it is idle.";

            if (!LoadBaselineFile(out var baseline, out var error))
            {
                WriteVerifyReport(null, null, default, false, "verify", error, (float)(NowMs() - started));
                return "NO BASELINE: " + error + " -> " + VerifyPath();
            }

            if (!TryFindTerrain(baseline, out var terrain))
                return VerifyAdoptedUnloaded(baseline, started);

            var post = HashTile(terrain);
            var heightEqual = post.height == baseline.preHeightHash;
            var alphaEqual = post.alpha == baseline.preAlphaHash;
            var equal = heightEqual && alphaEqual;
            WriteVerifyReport(baseline, terrain, post, equal, "verify", null, (float)(NowMs() - started));
            return "equal=" + (equal ? "true" : "false") +
                   " heightEqual=" + (heightEqual ? "true" : "false") +
                   " alphaEqual=" + (alphaEqual ? "true" : "false") +
                   " elapsedMs=" + F((float)(NowMs() - started)) + " -> " + VerifyPath();
        }

        /// <summary>
        ///     The adopted-terrain verdict: PASS only when edit mode holds NO loaded TerrainData and NO
        ///     persistent TerrainData is dirty. Anything else is a FAIL that names the dirty assets.
        /// </summary>
        private static string VerifyAdoptedUnloaded(LandscapeBaseline baseline, double started)
        {
            var loaded = 0;
            var dirtyPaths = new List<string>(4);
            var all = Resources.FindObjectsOfTypeAll<TerrainData>();
            for (var i = 0; i < all.Length; i++)
            {
                var data = all[i];
                if (data == null)
                    continue;
                loaded++;
                if (!EditorUtility.IsPersistent(data) || !EditorUtility.IsDirty(data))
                    continue;
                var path = AssetDatabase.GetAssetPath(data);
                dirtyPaths.Add(string.IsNullOrEmpty(path) ? data.name : path);
            }

            var pass = loaded == 0 && dirtyPaths.Count == 0;
            WriteAdoptedVerifyReport(baseline, loaded, dirtyPaths, pass, (float)(NowMs() - started));

            var summary = "equal=n/a restoredBy=" + RestoredByPlaySessionUnload +
                          " loadedTerrainData=" + loaded +
                          " dirtyPersistentTerrainData=" + dirtyPaths.Count +
                          " verdict=" + (pass ? "PASS" : "FAIL");
            if (dirtyPaths.Count > 0)
                summary += " dirty=" + string.Join(",", dirtyPaths.ToArray());
            return summary + " -> " + VerifyPath();
        }

        private static void WriteAdoptedVerifyReport(LandscapeBaseline baseline, int loaded,
                                                    List<string> dirtyPaths, bool pass, float elapsedMs)
        {
            var b = new StringBuilder();
            b.AppendLine("probe=" + ProbeName);
            b.AppendLine("action=verify");
            b.AppendLine("generatedUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            b.AppendLine("tile=" + baseline.tileX + "," + baseline.tileZ);
            b.AppendLine("terrain=" + (string.IsNullOrEmpty(baseline.terrainName)
                ? "<none>"
                : baseline.terrainName));
            b.AppendLine("terrainLoadedInEditMode=false");
            b.AppendLine("restoredBy=" + RestoredByPlaySessionUnload);
            b.AppendLine("equal=n/a");
            b.AppendLine("loadedTerrainData=" + loaded);
            b.AppendLine("dirtyPersistentTerrainData=" + dirtyPaths.Count);
            for (var i = 0; i < dirtyPaths.Count; i++)
                b.AppendLine("dirtyPath=" + dirtyPaths[i]);
            b.AppendLine("verdict=" + (pass ? "PASS" : "FAIL"));
            b.AppendLine("elapsedMs=" + F(elapsedMs));

            try
            {
                Directory.CreateDirectory(ArtifactDirectory());
                File.WriteAllText(VerifyPath(), b.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Debug.LogWarning("[LandscapingL3] could not write verify report: " + exception.Message);
            }
        }

        /// <summary>Writes the stored baseline rect back when the hashes differ, then re-hashes. No save.</summary>
        public static string RestoreFromBaseline()
        {
            var started = NowMs();
            if (EditorApplication.isPlaying)
                return "REFUSED: call RestoreFromBaseline after play mode exits; the edit is in memory only.";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "REFUSED: Unity is compiling or updating; retry once it is idle.";

            if (!TryLoadBaseline(out var baseline, out var terrain, out var error))
            {
                WriteVerifyReport(null, null, default, false, "restore", error, (float)(NowMs() - started));
                return "NO BASELINE: " + error + " -> " + VerifyPath();
            }

            var before = HashTile(terrain);
            if (before.height == baseline.preHeightHash && before.alpha == baseline.preAlphaHash)
            {
                WriteVerifyReport(baseline, terrain, before, true, "restore", "already equal",
                    (float)(NowMs() - started));
                return "equal=true (no write needed) elapsedMs=" + F((float)(NowMs() - started)) +
                       " -> " + VerifyPath();
            }

            if (!WriteBaselineToTerrain(baseline, terrain, out error))
            {
                WriteVerifyReport(baseline, terrain, before, false, "restore", error,
                    (float)(NowMs() - started));
                return "FAILED: " + error + " -> " + VerifyPath();
            }

            var after = HashTile(terrain);
            var heightEqual = after.height == baseline.preHeightHash;
            var alphaEqual = after.alpha == baseline.preAlphaHash;
            var equal = heightEqual && alphaEqual;
            WriteVerifyReport(baseline, terrain, after, equal, "restore", null,
                (float)(NowMs() - started));
            return "equal=" + (equal ? "true" : "false") +
                   " restored=true heightEqual=" + (heightEqual ? "true" : "false") +
                   " alphaEqual=" + (alphaEqual ? "true" : "false") +
                   " elapsedMs=" + F((float)(NowMs() - started)) + " -> " + VerifyPath();
        }

        private static bool TryLoadBaseline(out LandscapeBaseline baseline, out Terrain terrain,
                                            out string error)
        {
            terrain = null;
            if (!LoadBaselineFile(out baseline, out error))
                return false;

            if (!TryFindTerrain(baseline, out terrain))
            {
                error = "terrain not found by name '" + baseline.terrainName + "' or tile " +
                        baseline.tileX + "," + baseline.tileZ;
                return false;
            }

            return true;
        }

        private static bool LoadBaselineFile(out LandscapeBaseline baseline, out string error)
        {
            baseline = null;
            error = null;
            var path = Path.Combine(ArtifactDirectory(), BaselineFileName);
            if (!File.Exists(path))
            {
                error = "no baseline at " + path;
                return false;
            }

            try
            {
                baseline = JsonUtility.FromJson<LandscapeBaseline>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                error = "baseline unreadable: " + exception.Message;
                return false;
            }

            if (baseline == null || baseline.heights == null)
            {
                error = "baseline is empty or corrupt: " + path;
                return false;
            }

            return true;
        }

        private static bool TryFindTerrain(LandscapeBaseline baseline, out Terrain terrain)
        {
            terrain = null;
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return false;

            if (!string.IsNullOrEmpty(baseline.terrainName))
            {
                for (var i = 0; i < terrains.Length; i++)
                {
                    var candidate = terrains[i];
                    if (candidate == null || candidate.terrainData == null)
                        continue;
                    if (!string.Equals(candidate.name, baseline.terrainName, StringComparison.Ordinal))
                        continue;
                    if (!TileCoordMatches(candidate, baseline))
                        continue;
                    terrain = candidate;
                    return true;
                }
            }

            for (var i = 0; i < terrains.Length; i++)
            {
                var candidate = terrains[i];
                if (candidate == null || candidate.terrainData == null)
                    continue;
                if (!TileCoordMatches(candidate, baseline))
                    continue;
                terrain = candidate;
                return true;
            }

            if (!string.IsNullOrEmpty(baseline.terrainName))
            {
                for (var i = 0; i < terrains.Length; i++)
                {
                    var candidate = terrains[i];
                    if (candidate != null && candidate.terrainData != null &&
                        string.Equals(candidate.name, baseline.terrainName, StringComparison.Ordinal))
                    {
                        terrain = candidate;
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TileCoordMatches(Terrain candidate, LandscapeBaseline baseline)
        {
            var position = candidate.transform.position;
            var tileX = Mathf.RoundToInt(position.x / LandscapeConstants.TileSizeMeters);
            var tileZ = Mathf.RoundToInt(position.z / LandscapeConstants.TileSizeMeters);
            return tileX == baseline.tileX && tileZ == baseline.tileZ;
        }

        private static bool WriteBaselineToTerrain(LandscapeBaseline baseline, Terrain terrain,
                                                   out string error)
        {
            error = null;
            var data = terrain != null ? terrain.terrainData : null;
            if (data == null)
            {
                error = "no TerrainData for the stored terrain";
                return false;
            }

            if (baseline.heights == null || baseline.width <= 0 || baseline.height <= 0)
            {
                error = "baseline has no height rect";
                return false;
            }

            try
            {
                var height = new float[baseline.height, baseline.width];
                var baseY = terrain.transform.position.y;
                var inverse = data.size.y > 0.0001f ? 1f / data.size.y : 1f;
                for (var z = 0; z < baseline.height; z++)
                    for (var x = 0; x < baseline.width; x++)
                        height[z, x] = Mathf.Clamp01(
                            (baseline.heights[z * baseline.width + x] - baseY) * inverse);
                data.SetHeights(baseline.localX, baseline.localZ, height);

                if (baseline.alphamap != null && baseline.alphaLayers == data.alphamapLayers &&
                    baseline.alphaWidth > 0 && baseline.alphaHeight > 0)
                {
                    var alpha = new float[baseline.alphaHeight, baseline.alphaWidth, baseline.alphaLayers];
                    var cursor = 0;
                    for (var z = 0; z < baseline.alphaHeight; z++)
                        for (var x = 0; x < baseline.alphaWidth; x++)
                            for (var layer = 0; layer < baseline.alphaLayers; layer++)
                                alpha[z, x, layer] = baseline.alphamap[cursor++];
                    data.SetAlphamaps(baseline.alphaX, baseline.alphaZ, alpha);
                }

                data.SyncHeightmap();
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                RecordFailure(exception, StepRestore);
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
        }

        private static void WriteVerifyReport(LandscapeBaseline baseline, Terrain terrain,
                                              TileHashes post, bool equal, string action,
                                              string reason, float elapsedMs)
        {
            var b = new StringBuilder();
            b.AppendLine("probe=" + ProbeName);
            b.AppendLine("action=" + action);
            b.AppendLine("generatedUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            if (baseline != null)
            {
                b.AppendLine("tile=" + baseline.tileX + "," + baseline.tileZ);
                b.AppendLine("terrain=" + (terrain != null ? terrain.name : baseline.terrainName));
                b.AppendLine("pre=height:" + baseline.preHeightHash + " alpha:" + baseline.preAlphaHash);
            }
            else
            {
                b.AppendLine("tile=<none>");
                b.AppendLine("terrain=<none>");
                b.AppendLine("pre=none");
            }

            b.AppendLine("post=height:" + post.height + " alpha:" + post.alpha);
            b.AppendLine("preHeightHash=" + (baseline != null ? baseline.preHeightHash : 0L));
            b.AppendLine("preAlphaHash=" + (baseline != null ? baseline.preAlphaHash : 0L));
            b.AppendLine("postHeightHash=" + post.height);
            b.AppendLine("postAlphaHash=" + post.alpha);
            b.AppendLine("heightEqual=" +
                          ((baseline != null && post.height == baseline.preHeightHash) ? "true" : "false"));
            b.AppendLine("alphaEqual=" +
                          ((baseline != null && post.alpha == baseline.preAlphaHash) ? "true" : "false"));
            b.AppendLine("equal=" + (equal ? "true" : "false"));
            if (!string.IsNullOrEmpty(reason))
                b.AppendLine("reason=" + reason);
            b.AppendLine("elapsedMs=" + F(elapsedMs));

            try
            {
                Directory.CreateDirectory(ArtifactDirectory());
                File.WriteAllText(VerifyPath(), b.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Debug.LogWarning("[LandscapingL3] could not write verify report: " + exception.Message);
            }
        }

        private static string VerifyPath() =>
            Path.Combine(ArtifactDirectory(), ProbeName + "-verify.txt");
    }
}
#endif
