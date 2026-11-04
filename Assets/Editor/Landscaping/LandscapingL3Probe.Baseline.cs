#if UNITY_EDITOR
// LandscapingL3Probe.Baseline.cs
// The pre-edit ground. Captured before the first write, persisted so a re-run can restore it, and re-applied
// on every exit path. Heights and the alphamap are both captured: the dig paints Dirt, and leaving the splat
// behind would make a second run start from a different surface even though the heights matched. The whole
// tile's pre-edit height and alphamap hashes live in the same JSON, so the edit-mode VerifyRestored() can
// prove byte identity after play mode exits. The file is DELIBERATELY KEPT after a restore.

using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Landscaping;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        [Serializable]
        private sealed class LandscapeBaseline
        {
            public int tileX;
            public int tileZ;
            public int localX;
            public int localZ;
            public int width;
            public int height;
            public float[] heights;
            public int alphaX;
            public int alphaZ;
            public int alphaWidth;
            public int alphaHeight;
            public int alphaLayers;
            public float[] alphamap;
            public string capturedUtc;
            public string terrainName;
            public long preHeightHash;
            public long preAlphaHash;
        }

        private static bool CaptureBaseline(out string reason)
        {
            reason = null;
            var plan = _job.Plan;
            var localX = plan.OriginX - _tileX * LandscapeConstants.CellsPerTileEdge;
            var localZ = plan.OriginZ - _tileZ * LandscapeConstants.CellsPerTileEdge;
            if (localX < 0 || localZ < 0 || localX + plan.Width > _data.heightmapResolution ||
                localZ + plan.Height > _data.heightmapResolution)
            {
                reason = "the scripted brush rect crosses a tile edge (local " + localX + "," + localZ +
                         " + " + plan.Width + "x" + plan.Height + "); spot selection should have prevented it.";
                return false;
            }

            var baseline = new LandscapeBaseline
            {
                tileX = _tileX,
                tileZ = _tileZ,
                localX = localX,
                localZ = localZ,
                width = plan.Width,
                height = plan.Height,
                heights = new float[plan.Width * plan.Height],
                capturedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            };
            _surface.Collect = false;
            _surface.ReadHeights(localX, localZ, plan.Width, plan.Height, baseline.heights);
            _surface.Collect = true;

            CaptureAlphamap(baseline);
            baseline.terrainName = _terrain.name;
            var hashes = HashTile(_terrain);
            baseline.preHeightHash = hashes.height;
            baseline.preAlphaHash = hashes.alpha;
            _baseline = baseline;
            PersistBaseline(baseline);
            return true;
        }

        private static void CaptureAlphamap(LandscapeBaseline baseline)
        {
            var alphaWidth = _data.alphamapWidth;
            var alphaHeight = _data.alphamapHeight;
            var layers = _data.alphamapLayers;
            if (layers <= 0)
                return;

            // The registry's reapply calls PaintDirt on the whole dirty CHUNK (up to 32 samples), not just the
            // committed rect, so the baseline alpha must cover the chunk fringe or the post-restore alpha hash
            // will not match. Heights need no such margin: the delta is zero outside the committed rect.
            const int margin = LandscapeConstants.ChunkSamples;
            var x0 = Mathf.Max(0, baseline.localX - margin);
            var z0 = Mathf.Max(0, baseline.localZ - margin);
            var x1 = Mathf.Min(_data.heightmapResolution - 1,
                baseline.localX + baseline.width - 1 + margin);
            var z1 = Mathf.Min(_data.heightmapResolution - 1,
                baseline.localZ + baseline.height - 1 + margin);

            var scaleX = alphaWidth / (float)_data.heightmapResolution;
            var scaleZ = alphaHeight / (float)_data.heightmapResolution;
            var ax = Mathf.Clamp(Mathf.FloorToInt(x0 * scaleX), 0, alphaWidth - 1);
            var az = Mathf.Clamp(Mathf.FloorToInt(z0 * scaleZ), 0, alphaHeight - 1);
            var aw = Mathf.Clamp(Mathf.CeilToInt((x1 + 1) * scaleX) - ax, 1, alphaWidth - ax);
            var ah = Mathf.Clamp(Mathf.CeilToInt((z1 + 1) * scaleZ) - az, 1, alphaHeight - az);
            var alpha = _data.GetAlphamaps(ax, az, aw, ah);
            baseline.alphaX = ax;
            baseline.alphaZ = az;
            baseline.alphaWidth = aw;
            baseline.alphaHeight = ah;
            baseline.alphaLayers = layers;
            baseline.alphamap = new float[aw * ah * layers];
            var cursor = 0;
            for (var z = 0; z < ah; z++)
                for (var x = 0; x < aw; x++)
                    for (var layer = 0; layer < layers; layer++)
                        baseline.alphamap[cursor++] = alpha[z, x, layer];
        }

        private static void PersistBaseline(LandscapeBaseline baseline)
        {
            try
            {
                var dir = ArtifactDirectory();
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, BaselineFileName), JsonUtility.ToJson(baseline, false),
                    new System.Text.UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                RecordFailure(exception, StepBegin);
                Debug.LogWarning("[LandscapingL3] could not persist the baseline: " + exception.Message);
            }
        }

        private static bool RestorePersistedBaseline(out string reason)
        {
            reason = null;
            var path = Path.Combine(ArtifactDirectory(), BaselineFileName);
            if (!File.Exists(path))
                return true;

            LandscapeBaseline baseline;
            try
            {
                baseline = JsonUtility.FromJson<LandscapeBaseline>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                RecordFailure(exception, StepBegin);
                reason = "a previous baseline exists but could not be read: " + exception.Message;
                return false;
            }

            if (baseline == null || baseline.heights == null)
            {
                reason = "the persisted baseline file is empty or corrupt: " + path;
                return false;
            }

            var stream = WorldTileStreamSourceUtility.FindBridge();
            if (stream == null ||
                !stream.TryGetTile(new WorldTileCoord(baseline.tileX, baseline.tileZ), out var info) ||
                !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain))
            {
                reason = "a previous baseline for tile " + baseline.tileX + "," + baseline.tileZ +
                         " exists, but that tile is not live in this session; refusing to edit on top of it.";
                return false;
            }

            var surface = new TerrainTileSurface(terrain, _palette);
            if (!RestoreBaselineWith(surface, terrain.terrainData, baseline, out var error))
            {
                reason = "could not restore the previous baseline before a re-run: " + error;
                return false;
            }

            Debug.Log("[LandscapingL3] idempotent restore: reverted tile " + baseline.tileX + "," +
                      baseline.tileZ + " to the baseline a previous run captured.");
            return true;
        }

        private static bool RestoreBaseline(LandscapeBaseline baseline, out string error)
        {
            if (_surface == null || _data == null)
            {
                error = "no surface bound";
                return false;
            }

            _surface.Collect = false;
            var ok = RestoreBaselineWith(_surface, _data, baseline, out error);
            _surface.Collect = true;
            return ok;
        }

        private static bool RestoreBaselineWith(ITerrainTileSurface surface, TerrainData data,
                                                LandscapeBaseline baseline, out string error)
        {
            error = null;
            if (baseline.heights == null || baseline.width <= 0 || baseline.height <= 0)
            {
                error = "baseline has no heights";
                return false;
            }

            try
            {
                surface.WriteHeightsDelayLod(baseline.localX, baseline.localZ, baseline.width,
                    baseline.height, baseline.heights);
                surface.SyncHeightmap();
                if (baseline.alphamap != null && baseline.alphaLayers == data.alphamapLayers)
                {
                    var alpha = new float[baseline.alphaHeight, baseline.alphaWidth, baseline.alphaLayers];
                    var cursor = 0;
                    for (var z = 0; z < baseline.alphaHeight; z++)
                        for (var x = 0; x < baseline.alphaWidth; x++)
                            for (var layer = 0; layer < baseline.alphaLayers; layer++)
                                alpha[z, x, layer] = baseline.alphamap[cursor++];
                    data.SetAlphamaps(baseline.alphaX, baseline.alphaZ, alpha);
                }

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

        private static long HashWholeTile() => HashTile(_terrain).height;
    }
}
#endif
