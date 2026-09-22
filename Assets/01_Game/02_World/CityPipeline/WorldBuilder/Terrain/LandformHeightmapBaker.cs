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

        /// <summary>
        ///     Shared, allocation-free bilinear sampler for the tile raster.
        /// </summary>
        /// <remarks>
        ///     Held rather than constructed per tile: a whole-map bake is 144 tiles of 263,169 samples each, and the
        ///     sampler's own tables only change when the raster resolution does.
        /// </remarks>
        private static readonly LandformFieldRasterSampler RasterSampler = new();

        /// <summary>Session counters for hub baseline / optimization (reset via <see cref="ResetBakeCounters"/>).</summary>
        public static int SetHeightsCallCount { get; private set; }

        public static int TilesBakedCount { get; private set; }

        /// <summary>Index in <see cref="BakeProfiles"/> at which the most recent bake pass begins.</summary>
        /// <remarks>
        ///     A PASS is one <see cref="BakeScopedTiles"/> call, and several run per session: the hub runs one, and
        ///     every live replay runs another. Summing the whole list made four consecutive bakes read as a single
        ///     779 s pass - a number no single run could have produced, and one that hid which pass was slow.
        /// </remarks>
        private static int _lastPassStart;

        public static void ResetBakeCounters()
        {
            SetHeightsCallCount = 0;
            TilesBakedCount = 0;
            BakeProfiles.Clear();
            _lastPassStart = 0;
            InlandWaterBankSmoothing.ResetDiagnostics();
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

        /// <summary>
        ///     World X for an EXTENDED raster, where raster index <c>i</c> is tile sample <c>i - halo</c>.
        /// </summary>
        /// <remarks>
        ///     The samples outside the tile are not padding: they are the neighbour's ground, computed from the same
        ///     world position by the same formula, so this tile's halo and the neighbour's interior are identical
        ///     numbers. That identity is what makes the tile join disappear rather than merely shrink.
        /// </remarks>
        private static float[] RentExtendedWorldXScratch(int res, int halo, Vector3 origin, Vector3 size)
        {
            var total = res + halo * 2;
            if (_extWorldXScratch == null || _extWorldXScratch.Length != total)
                _extWorldXScratch = new float[total];

            var denom = Mathf.Max(1, res - 1);
            for (var i = 0; i < total; i++)
                _extWorldXScratch[i] = origin.x + (i - halo) / (float)denom * size.x;

            return _extWorldXScratch;
        }

        /// <summary>World Z for an extended raster. See <see cref="RentExtendedWorldXScratch" />.</summary>
        private static float[] RentExtendedWorldZScratch(int res, int halo, Vector3 origin, Vector3 size)
        {
            var total = res + halo * 2;
            if (_extWorldZScratch == null || _extWorldZScratch.Length != total)
                _extWorldZScratch = new float[total];

            var denom = Mathf.Max(1, res - 1);
            for (var i = 0; i < total; i++)
                _extWorldZScratch[i] = origin.z + (i - halo) / (float)denom * size.z;

            return _extWorldZScratch;
        }

        /// <summary>The flat raster the bake fills, extended by the halo when the bank brush will run.</summary>
        private static float[] RentRasterScratch(int total)
        {
            if (_rasterScratch == null || _rasterScratch.Length != total)
                _rasterScratch = new float[total];

            return _rasterScratch;
        }

        private static float[] _extWorldXScratch;
        private static float[] _extWorldZScratch;
        private static float[] _rasterScratch;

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
            InlandWaterBankSmoothing.ResetDiagnostics();
            _lastPassStart = BakeProfiles.Count;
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

            // Skipped wholesale for a tile no segment reaches. The overlay only reshapes ground within a few tens of
            // metres of a river, so on a whole-map bake most tiles are untouched, and asking each of their 263,169
            // samples to discover that individually is most of the cost of the pass.
            var overlayApplies =
                inlandWaterOverlay != null &&
                inlandWaterOverlay.MayAffect(origin.x + size.x * 0.5f, origin.z + size.z * 0.5f);

            // THE RASTER IS EXTENDED BEFORE ANYTHING IS COMPUTED ON IT. The bank brush is a blur, and a blur that can
            // only see its own tile reads a clamped edge where its neighbour's ground should be - which bent every
            // tile's border and lifted the map into 1000 m squares. The halo is built from the same world-position
            // formula as the tile's own samples, so the two agree at the join by construction rather than by luck.
            var halo = overlayApplies ? InlandWaterBankSmoothing.HaloSamples : 0;
            var rasterRes = res + halo * 2;
            var worldXByColumn = halo > 0
                ? RentExtendedWorldXScratch(res, halo, origin, size)
                : RentWorldXScratch(res, origin, size);
            var worldZByRow = halo > 0
                ? RentExtendedWorldZScratch(res, halo, origin, size)
                : RentWorldZScratch(res, origin, size);

            // The field sample is the only per-sample cost on a tile the river does not reach, so its taps are
            // tabulated for the whole raster here rather than resolved per sample inside the loop. See
            // LandformFieldRasterSampler: it carries the same arithmetic as LandformFieldSampling.SampleBilinear,
            // and the two agree to within float rounding (measured worst case 2 ULP, 0.1 mm at 536 m).
            var fieldHeights = field.WorldHeights;
            var useSampler =
                fieldHeights != null &&
                fieldHeights.Length > 0 &&
                RasterSampler.Prepare(field, worldXByColumn, worldZByRow, rasterRes);

            // Per-phase timing. The bake is the single most expensive operation in the pipeline, and it is called
            // per tile, so which of the two per-sample costs dominates is the only thing that makes it addressable:
            // the field sample runs on every sample, while the overlay only runs on the tiles river geometry reaches.
            var sampleTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            var overlayEvaluations = 0;
            var raster = RentRasterScratch(rasterRes * rasterRes);

            for (var z = 0; z < rasterRes; z++)
            {
                var worldZ = worldZByRow[z];
                var row = z * rasterRes;
                for (var x = 0; x < rasterRes; x++)
                {
                    var worldX = worldXByColumn[x];
                    var worldY = useSampler
                        ? RasterSampler.Sample(fieldHeights, x, z)
                        : 0f;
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
                        // THE BANK IS RAISED BEFORE THE BRUSH SEES IT. A blur conserves the local mean, so at the lake
                        // join - where the ground beside the river is 13-22 m below the lake surface - a shore the
                        // brush may touch is a shore the brush pulls down. The owner's remedy, and it is the right
                        // shape: raise the bank near the join, then let the brush blend it into a higher area.
                        worldY = inlandWaterOverlay.ApplyLakeShoreBank(worldX, worldZ, worldY);
                        overlayEvaluations++;
                    }

                    raster[row + x] = Mathf.Clamp01((worldY - terrainBaseY) * invVertical);
                }
            }

            var sampleMs = (System.Diagnostics.Stopwatch.GetTimestamp() - sampleTicks) * 1000L /
                           System.Diagnostics.Stopwatch.Frequency;

            // THE OWNER'S SMOOTH BRUSH, AS CODE. Last writer of the three, so what reaches the TerrainData is the
            // smoothed surface rather than a smoothed value some later pass re-interprets - the ordering mistake that
            // produced §7.63.
            if (halo > 0)
            {
                InlandWaterBankSmoothing.Apply(
                    raster, rasterRes, res, halo, worldXByColumn, worldZByRow, inlandWaterOverlay, verticalSize);
            }

            // Only the tile's own samples reach the TerrainData; the halo was scaffolding for the blur.
            for (var z = 0; z < res; z++)
            {
                var source = (halo + z) * rasterRes + halo;
                for (var x = 0; x < res; x++)
                    heights[z, x] = raster[source + x];
            }

            var tap = System.Diagnostics.Stopwatch.GetTimestamp();
            data.SetHeights(0, 0, heights);
            var setHeightsMs = (System.Diagnostics.Stopwatch.GetTimestamp() - tap) * 1000L /
                               System.Diagnostics.Stopwatch.Frequency;

            SetHeightsCallCount++;
            TilesBakedCount++;
            BakeProfiles.Add(new BakeProfile(
                terrain.name, res, sampleMs, setHeightsMs, overlayEvaluations, overlayApplies));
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

            /// <summary>True when this tile's samples were run through the river overlay.</summary>
            public readonly bool OverlayApplied;

            public BakeProfile(
                string terrainName,
                int resolution,
                long sampleMs,
                long setHeightsMs,
                int overlayEvaluations,
                bool overlayApplied)
            {
                TerrainName = terrainName;
                Resolution = resolution;
                SampleMs = sampleMs;
                SetHeightsMs = setHeightsMs;
                OverlayEvaluations = overlayEvaluations;
                OverlayApplied = overlayApplied;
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
        ///     <para>
        ///     ALSO SPLITS THE TILES THE RIVER OVERLAY REACHED FROM THE REST. Only a handful of tiles hold river
        ///     geometry, so one whole-pass average mixes two entirely different per-sample costs and hides whichever
        ///     dominates. Both groups fill the SAME number of samples, so the gap between their averages IS the
        ///     overlay's per-tile cost - obtained with no extra clock read inside the loop.
        ///     </para>
        /// </remarks>
        public static void LogBakeSummary()
        {
            var start = Mathf.Clamp(_lastPassStart, 0, BakeProfiles.Count);
            var count = BakeProfiles.Count - start;
            if (count <= 0)
                return;

            long plainLoopMs = 0;
            long plainSetMs = 0;
            long overlayLoopMs = 0;
            long overlaySetMs = 0;
            var plainTiles = 0;
            var overlayTiles = 0;
            var evaluations = 0;
            var slowestMs = -1L;
            string slowestTile = null;

            for (var i = start; i < BakeProfiles.Count; i++)
            {
                var profile = BakeProfiles[i];
                evaluations += profile.OverlayEvaluations;
                if (profile.OverlayApplied)
                {
                    overlayTiles++;
                    overlayLoopMs += profile.SampleMs;
                    overlaySetMs += profile.SetHeightsMs;
                }
                else
                {
                    plainTiles++;
                    plainLoopMs += profile.SampleMs;
                    plainSetMs += profile.SetHeightsMs;
                }

                if (profile.SampleMs <= slowestMs)
                    continue;
                slowestMs = profile.SampleMs;
                slowestTile = profile.TerrainName;
            }

            var plainAvgMs = plainTiles > 0 ? plainLoopMs / plainTiles : 0L;
            var overlayAvgMs = overlayTiles > 0 ? overlayLoopMs / overlayTiles : 0L;
            var overlayShareMs = overlayTiles * System.Math.Max(0L, overlayAvgMs - plainAvgMs);

            Debug.Log(
                $"[LandformHeightmapBaker] bake pass: tiles={count} res={BakeProfiles[start].Resolution} " +
                $"loopMs={plainLoopMs + overlayLoopMs} setHeightsMs={plainSetMs + overlaySetMs} " +
                $"slowest={slowestTile}({slowestMs}ms) " +
                $"plainTiles={plainTiles} avgPlainLoopMs={plainAvgMs} " +
                $"overlayTiles={overlayTiles} avgOverlayLoopMs={overlayAvgMs} overlayShareMs={overlayShareMs} " +
                $"overlayEvaluations={evaluations} " +
                $"overlaySectionsResolved={InlandWaterHeightmapOverlay.LastSegmentsTested} " +
                $"overlaySectionsRejected={InlandWaterHeightmapOverlay.LastSegmentsRejected} " +
                // THE BANK SMOOTH MUST REPORT WHAT IT MOVED, not merely that it ran. `SmoothRiverBanks` was
                // measurably inert for three builds before anyone noticed, precisely because "it ran" was the only
                // thing being reported. A zero here is a finding, not a pass.
                $"bankSmoothTiles={InlandWaterBankSmoothing.LastTilesSmoothed} " +
                $"bankSmoothSamples={InlandWaterBankSmoothing.LastSamplesWritten} " +
                $"bankSmoothMaxMove={InlandWaterBankSmoothing.LastMaxMoveMeters:F3}m");
        }
    }
}
