using System.Collections.Generic;
using UnityEngine;
using Zombera.Debugging;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Bakes <see cref="LandformField"/> world heights into scoped Unity Terrain heightmaps.</summary>
    public static partial class LandformHeightmapBaker
    {
        /// <summary>
        ///     The one switch between the parallel pass and the original serial loop. A constant, not a
        ///     serialized field: the build must not depend on a scene object to choose its arithmetic, and
        ///     the A/B harness compares the two paths in one binary.
        /// </summary>
        private const bool ParallelFillEnabled = true;

        private static float[,] _heightScratch;
        private static int _heightScratchRes;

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

            // COLLECT EVERYTHING THE MAIN THREAD OWNS BEFORE ANY WORK STARTS. A worker may not see a Terrain,
            // a TerrainData or a Transform: those are Unity objects, and touching one off the main thread is
            // undefined. What crosses the boundary is this pure record - a rect, a resolution and the two
            // flags derived from the overlay - and the field array, which is read-only.
            var pure = new List<TilePureInput>(tiles.Count);
            var datas = new List<TerrainData>(tiles.Count);
            var names = new List<string>(tiles.Count);
            using (PerfTrace.Measure("Carve.Bake.Tiles"))
            {
                CollectJobs(catalog, tiles, inlandWaterOverlay, pure, datas, names);
                RunBakePass(pure, datas, names, field, baseY, vertical, detailNoise, seaLevel, inlandWaterOverlay);
            }

            LogBakeSummary();
        }

        private static void CollectJobs(
            WorldTileCatalog catalog,
            IReadOnlyList<WorldTileCoord> tiles,
            InlandWaterHeightmapOverlay inlandWaterOverlay,
            List<TilePureInput> pure,
            List<TerrainData> datas,
            List<string> names)
        {
            for (var i = 0; i < tiles.Count; i++)
            {
                if (!catalog.TryGetTile(tiles[i], out var info) ||
                    !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain))
                    continue;
                var data = terrain.terrainData;
                pure.Add(BuildPureInput(data, terrain.transform.position, inlandWaterOverlay));
                datas.Add(data);
                names.Add(terrain.name);
            }
        }

        private static void RunBakePass(
            List<TilePureInput> pure,
            List<TerrainData> datas,
            List<string> names,
            LandformField field,
            float baseY,
            float vertical,
            DeterministicNoise2D detailNoise,
            float seaLevel,
            InlandWaterHeightmapOverlay inlandWaterOverlay)
        {
            if (ParallelFillEnabled && pure.Count > 1)
            {
                BakeParallelized(pure, datas, names, field, baseY, vertical, detailNoise, seaLevel,
                    inlandWaterOverlay);
                return;
            }

            // THE SERIAL PATH IS KEPT WHOLE, not merely as a fallback: it is the only path that can run
            // when a caller has already put work on a worker, and it is what the A/B compares against.
            LastFillWorkers = 1;
            var scratch = RentSerialFillScratch();
            var flat = RentSerialInnerBuffer(pure.Count > 0 ? pure[0].Resolution : 0);
            for (var i = 0; i < pure.Count; i++)
            {
                var outcome = FillTile(pure[i], field, baseY, vertical, detailNoise, seaLevel,
                    inlandWaterOverlay, scratch, flat);
                var setHeightsMs = UploadTile(datas[i], flat, pure[i].Resolution);
                RecordProfile(names[i], pure[i], outcome, setHeightsMs);
            }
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
            var pure = BuildPureInput(data, terrain.transform.position, inlandWaterOverlay);
            var scratch = RentSerialFillScratch();
            var flat = RentSerialInnerBuffer(pure.Resolution);
            var outcome = FillTile(pure, field, terrainBaseY, verticalSize, detailNoise, seaLevel,
                inlandWaterOverlay, scratch, flat);
            var setHeightsMs = UploadTile(data, flat, pure.Resolution);
            RecordProfile(terrain.name, pure, outcome, setHeightsMs);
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
                // loopMs KEEPS ITS MEANING: the sum of every tile's own fill time. In the parallel pass that is
                // CPU-time, not wall, so fillWallMs carries the phase duration a wall-clock reader wants.
                $"loopMs={plainLoopMs + overlayLoopMs} setHeightsMs={plainSetMs + overlaySetMs} " +
                $"parallel={ParallelFillEnabled.ToString().ToLowerInvariant()} workers={LastFillWorkers} " +
                $"fillWallMs={LastFillWallMs} " +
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
