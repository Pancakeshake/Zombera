using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Bakes <see cref="LandformField"/> world heights into scoped Unity Terrain heightmaps.</summary>
    public static class LandformHeightmapBaker
    {
        private static float[,] _heightScratch;
        private static int _heightScratchRes;
        private static float[] _worldXScratch;
        private static int _worldXScratchRes;
        private static float[] _worldZScratch;
        private static int _worldZScratchRes;

        /// <summary>Session counters for hub baseline / optimization (reset via <see cref="ResetBakeCounters"/>).</summary>
        public static int SetHeightsCallCount { get; private set; }

        public static int TilesBakedCount { get; private set; }

        public static void ResetBakeCounters()
        {
            SetHeightsCallCount = 0;
            TilesBakedCount = 0;
            BakeProfiles.Clear();
        }

        private static float[,] RentHeightBuffer(int res)
        {
            if (_heightScratch == null || _heightScratchRes != res)
            {
                _heightScratch = new float[res, res];
                _heightScratchRes = res;
            }

            return _heightScratch;
        }

        private static float[] RentWorldXScratch(int res, Vector3 origin, Vector3 size)
        {
            if (_worldXScratch == null || _worldXScratchRes != res)
            {
                _worldXScratch = new float[res];
                _worldXScratchRes = res;
            }

            var denom = Mathf.Max(1, res - 1);
            for (var x = 0; x < res; x++)
                _worldXScratch[x] = origin.x + x / (float)denom * size.x;

            return _worldXScratch;
        }

        private static float[] RentWorldZScratch(int res, Vector3 origin, Vector3 size)
        {
            if (_worldZScratch == null || _worldZScratchRes != res)
            {
                _worldZScratch = new float[res];
                _worldZScratchRes = res;
            }

            var denom = Mathf.Max(1, res - 1);
            for (var z = 0; z < res; z++)
                _worldZScratch[z] = origin.z + z / (float)denom * size.z;

            return _worldZScratch;
        }

        public static void BakeScopedTiles(
            LandformField field,
            TerrainGridProfile gridProfile,
            HydrologyProfile hydrologyProfile,
            WorldTileCatalog catalog,
            IReadOnlyList<WorldTileCoord> tiles,
            int detailSeed,
            bool applyDetailNoise = true,
            InlandWaterHeightmapOverlay inlandWaterOverlay = null)
        {
            if (field == null || catalog == null || tiles == null || gridProfile == null) return;

            InlandWaterHeightmapOverlay.ResetDiagnostics();
            var seaLevel = hydrologyProfile != null ? hydrologyProfile.SeaLevelWorldY : 0f;
            var baseY = gridProfile.GetTerrainBaseY(seaLevel);
            var vertical = Mathf.Max(1f, gridProfile.TerrainVerticalSize);
            var detailNoise = applyDetailNoise ? new DeterministicNoise2D(detailSeed) : null;

            for (var i = 0; i < tiles.Count; i++)
            {
                if (!catalog.TryGetTile(tiles[i], out var info) ||
                    !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain))
                    continue;
                BakeTerrain(terrain, field, baseY, vertical, detailNoise, seaLevel, inlandWaterOverlay);
            }

            LogBakeSummary();
        }

        public static void BakeTerrain(
            Terrain terrain,
            LandformField field,
            float terrainBaseY,
            float verticalSize,
            DeterministicNoise2D detailNoise,
            float seaLevel = float.NegativeInfinity,
            InlandWaterHeightmapOverlay inlandWaterOverlay = null)
        {
            if (terrain == null || terrain.terrainData == null || field == null) return;

            var data = terrain.terrainData;
            var res = data.heightmapResolution;
            var size = data.size;
            var origin = terrain.transform.position;
            var heights = RentHeightBuffer(res);
            var invVertical = 1f / Mathf.Max(0.01f, verticalSize);
            var worldXByColumn = RentWorldXScratch(res, origin, size);
            var worldZByRow = RentWorldZScratch(res, origin, size);

            // Per-phase timing. The bake is the single most expensive operation in the pipeline (measured 388 s of a
            // 398 s world build), and it is called per tile, so which of the two per-sample costs dominates is the only
            // thing that makes it addressable: the field sample runs on every sample, while the overlay is expected to
            // early-exit on most of them.
            var sampleTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            var overlayEvaluations = 0;

            // Skipped wholesale for a tile no segment reaches. The overlay only reshapes ground within a few tens of
            // metres of a river, so on a whole-map bake most tiles are untouched, and asking each of their 263,169 samples
            // to discover that individually is most of the cost of the pass.
            var overlayApplies =
                inlandWaterOverlay != null &&
                inlandWaterOverlay.MayAffect(origin.x + size.x * 0.5f, origin.z + size.z * 0.5f);

            for (var z = 0; z < res; z++)
            {
                var worldZ = worldZByRow[z];
                for (var x = 0; x < res; x++)
                {
                    var worldX = worldXByColumn[x];
                    var worldY = LandformFieldSampling.SampleBilinear(field, worldX, worldZ);
                    if (detailNoise != null && worldY > seaLevel - 12f)
                    {
                        var detail = detailNoise.Fbm(worldX / 36f, worldZ / 36f, 3);
                        var detailRidge = detailNoise.Ridged(worldX / 88f, worldZ / 88f, 2);
                        worldY += (detail - 0.5f) * 10f;
                        worldY += detailRidge * 8f;
                    }

                    // The precision overlay runs LAST, so neither the planner's own blur nor the detail noise can
                    // re-raise a bed the cross-section has already placed. Without it the baked terrain carries the
                    // coarse 15 m trench and the 39 m opening cannot survive the resample at all.
                    if (overlayApplies)
                    {
                        worldY = inlandWaterOverlay.Resolve(worldX, worldZ, worldY);
                        overlayEvaluations++;
                    }

                    heights[z, x] = Mathf.Clamp01((worldY - terrainBaseY) * invVertical);
                }
            }

            var sampleMs = (System.Diagnostics.Stopwatch.GetTimestamp() - sampleTicks) * 1000L /
                           System.Diagnostics.Stopwatch.Frequency;

            var tap = System.Diagnostics.Stopwatch.GetTimestamp();
            data.SetHeights(0, 0, heights);
            var setHeightsMs = (System.Diagnostics.Stopwatch.GetTimestamp() - tap) * 1000L /
                               System.Diagnostics.Stopwatch.Frequency;

            SetHeightsCallCount++;
            TilesBakedCount++;
            BakeProfiles.Add(new BakeProfile(terrain.name, res, sampleMs, setHeightsMs, overlayEvaluations));
        }

        /// <summary>One tile's bake cost, kept so a run can report where the whole-map bake went.</summary>
        public readonly struct BakeProfile
        {
            public readonly string TerrainName;
            public readonly int Resolution;

            /// <summary>Time spent building the height array, in milliseconds.</summary>
            public readonly long SampleMs;

            /// <summary>Time spent in <c>TerrainData.SetHeights</c>, in milliseconds.</summary>
            public readonly long SetHeightsMs;

            public readonly int OverlayEvaluations;

            public BakeProfile(
                string terrainName, int resolution, long sampleMs, long setHeightsMs, int overlayEvaluations)
            {
                TerrainName = terrainName;
                Resolution = resolution;
                SampleMs = sampleMs;
                SetHeightsMs = setHeightsMs;
                OverlayEvaluations = overlayEvaluations;
            }
        }

        /// <summary>
        ///     Per-tile bake profiles from the current bake pass. Diagnostic only - cleared by
        ///     <see cref="ResetBakeCounters"/> so a run's numbers are its own.
        /// </summary>
        public static readonly List<BakeProfile> BakeProfiles = new();

        /// <summary>Writes a one-line summary of the last bake pass, so a slow world build names its own hotspot.</summary>
        /// <remarks>
        ///     Splits the loop from <c>SetHeights</c> because the two need opposite fixes: a slow loop is per-sample
        ///     arithmetic, while a slow <c>SetHeights</c> is Unity reallocating and re-uploading the whole heightmap and
        ///     cannot be helped from this side at all.
        /// </remarks>
        public static void LogBakeSummary()
        {
            if (BakeProfiles.Count == 0)
                return;

            long totalSample = 0;
            long totalSetHeights = 0;
            var evaluations = 0;
            for (var i = 0; i < BakeProfiles.Count; i++)
            {
                totalSample += BakeProfiles[i].SampleMs;
                totalSetHeights += BakeProfiles[i].SetHeightsMs;
                evaluations += BakeProfiles[i].OverlayEvaluations;
            }

            Debug.Log(
                $"[LandformHeightmapBaker] bake profile: tiles={BakeProfiles.Count} res={BakeProfiles[0].Resolution} " +
                $"bakeLoopMs={totalSample} setHeightsMs={totalSetHeights} totalMs={totalSample + totalSetHeights} " +
                $"overlayEvaluations={evaluations} " +
                $"overlaySegmentTests={InlandWaterHeightmapOverlay.LastSegmentsTested} " +
                $"perTileLoopMs={(BakeProfiles.Count > 0 ? totalSample / BakeProfiles.Count : 0)}");
        }
    }
}
