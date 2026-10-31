using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The parallel half of <see cref="LandformHeightmapBaker" />: a pure per-tile fill that runs on workers,
    ///     and an ordered upload that stays on the calling thread.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE SPLIT IS THE WHOLE PATCH. <c>BakeTerrain</c> used one shared raster, one shared sampler and one
    ///     shared height buffer, so 144 independent tiles could not run together: the scratch was the dependency.
    ///     Every piece of per-tile scratch now lives in a <see cref="FillScratch" /> owned by exactly one worker,
    ///     and the only object shared between workers is the read-only field array.
    ///     </para>
    ///     <para>
    ///     OVERLAY TILES STAY ON THE CALLING THREAD, AND THAT IS NOT A MISSED OPTIMISATION. The bank overlay
    ///     writes <c>_carvedCellIndex</c> on the instance and reads it back inside the same <c>Resolve</c> call
    ///     (<c>InlandWaterHeightmapOverlay.cs:202</c>, <c>:377</c>), so two concurrent Resolves race on state that
    ///     changes the returned height. Only 6 of 144 tiles take that path, so serialising them costs a fraction
    ///     of the pass and buys bitwise identity by construction instead of by luck.
    ///     </para>
    ///     <para>
    ///     THE PASS IS WINDOWED, NOT ONE GIANT JOIN. Holding all 144 inner arrays until the upload loop would
    ///     need ~151 MB of LOH; a window of <see cref="ParallelWindowTiles" /> caps that at ~17 MB and keeps the
    ///     upload order identical to the serial path (a window is filled, then uploaded, in tile order).
    ///     </para>
    /// </remarks>
    public static partial class LandformHeightmapBaker
    {
        /// <summary>Bounded window of per-tile inner arrays held between fill and upload (~17 MB at 16 tiles).</summary>
        private const int ParallelWindowTiles = 16;

        /// <summary>Wall time of the fill phase(s) of the last pass. <c>loopMs</c> is the per-tile CPU sum.</summary>
        public static long LastFillWallMs { get; private set; }

        /// <summary>Workers the last parallel pass could use; 1 when the serial path ran.</summary>
        public static int LastFillWorkers { get; private set; } = 1;

        /// <summary>Everything a worker is allowed to know about one tile. No Unity object is in here.</summary>
        private readonly struct TilePureInput
        {
            public readonly int Resolution;
            public readonly Vector3 Origin;
            public readonly Vector3 Size;
            public readonly bool OverlayApplies;
            public readonly int Halo;

            public TilePureInput(int resolution, Vector3 origin, Vector3 size, bool overlayApplies, int halo)
            {
                Resolution = resolution;
                Origin = origin;
                Size = size;
                OverlayApplies = overlayApplies;
                Halo = halo;
            }
        }

        /// <summary>Per-worker scratch. Nothing in here may be reachable from another worker.</summary>
        private sealed class FillScratch
        {
            public readonly LandformFieldRasterSampler Sampler = new();
            public float[] WorldX = Array.Empty<float>();
            public float[] WorldZ = Array.Empty<float>();
            public float[] Raster = Array.Empty<float>();
            public int RasterRes;

            public void Ensure(int innerRes, int halo)
            {
                var total = innerRes + halo * 2;
                RasterRes = total;
                if (WorldX.Length < total)
                {
                    WorldX = new float[total];
                    WorldZ = new float[total];
                }

                var count = total * total;
                if (Raster.Length < count)
                    Raster = new float[count];
            }
        }

        private struct FillOutcome
        {
            public long SampleMs;
            public int OverlayEvaluations;
            public bool OverlayApplied;
        }

        private static readonly ConcurrentBag<FillScratch> ScratchPool = new();
        private static float[][] _parallelSlots = Array.Empty<float[]>();
        private static FillScratch _serialFillScratch;
        private static float[] _serialInner = Array.Empty<float>();

        private static FillScratch RentSerialFillScratch()
        {
            _serialFillScratch ??= new FillScratch();
            return _serialFillScratch;
        }

        private static float[] RentSerialInnerBuffer(int res)
        {
            var count = Math.Max(0, res * res);
            if (_serialInner.Length < count)
                _serialInner = new float[count];
            return _serialInner;
        }

        private static TilePureInput BuildPureInput(
            TerrainData data, Vector3 origin, InlandWaterHeightmapOverlay overlay)
        {
            var res = data.heightmapResolution;
            var size = data.size;
            // Skipped wholesale for a tile no segment reaches: the same test, against the same centre, as
            // BakeTerrain has always used, and it is now the worker's own decision because only the answer crosses.
            var overlayApplies =
                overlay != null && overlay.MayAffect(origin.x + size.x * 0.5f, origin.z + size.z * 0.5f);
            var halo = overlayApplies ? InlandWaterBankSmoothing.HaloSamples : 0;
            return new TilePureInput(res, origin, size, overlayApplies, halo);
        }

        /// <summary>
        ///     Fills one tile's inner raster into <paramref name="destination" />. Pure: no Unity object is read
        ///     or written. The arithmetic is the body of the original <c>BakeTerrain</c>, unchanged.
        /// </summary>
        private static FillOutcome FillTile(
            TilePureInput input,
            LandformField field,
            float terrainBaseY,
            float verticalSize,
            DeterministicNoise2D detailNoise,
            float seaLevel,
            InlandWaterHeightmapOverlay overlay,
            FillScratch scratch,
            float[] destination)
        {
            var res = input.Resolution;
            var halo = input.Halo;
            var rasterRes = res + halo * 2;
            scratch.Ensure(res, halo);
            BuildWorldCoordinates(input, halo, rasterRes, scratch.WorldX, scratch.WorldZ);

            var fieldHeights = field.WorldHeights;
            var useSampler =
                fieldHeights != null &&
                fieldHeights.Length > 0 &&
                scratch.Sampler.Prepare(field, scratch.WorldX, scratch.WorldZ, rasterRes);

            var sampleTicks = Stopwatch.GetTimestamp();
            var evaluations = FillRaster(
                input, field, fieldHeights, useSampler, terrainBaseY, verticalSize, detailNoise, seaLevel,
                overlay, scratch, rasterRes);
            var sampleMs = MsSince(sampleTicks);

            if (halo > 0)
            {
                InlandWaterBankSmoothing.Apply(
                    scratch.Raster, rasterRes, res, halo, scratch.WorldX, scratch.WorldZ, overlay, verticalSize);
            }

            CopyInner(scratch.Raster, destination, res, rasterRes, halo);
            return new FillOutcome
            {
                SampleMs = sampleMs,
                OverlayEvaluations = evaluations,
                OverlayApplied = input.OverlayApplies
            };
        }

        /// <summary>The two world-coordinate tables, built by the same formula as the original extended rasters.</summary>
        private static void BuildWorldCoordinates(
            TilePureInput input, int halo, int rasterRes, float[] worldX, float[] worldZ)
        {
            var denom = Mathf.Max(1, input.Resolution - 1);
            for (var i = 0; i < rasterRes; i++)
            {
                worldX[i] = input.Origin.x + (i - halo) / (float)denom * input.Size.x;
                worldZ[i] = input.Origin.z + (i - halo) / (float)denom * input.Size.z;
            }
        }

        /// <summary>The original per-sample loop, unchanged in order and in arithmetic.</summary>
        private static int FillRaster(
            TilePureInput input,
            LandformField field,
            float[] fieldHeights,
            bool useSampler,
            float terrainBaseY,
            float verticalSize,
            DeterministicNoise2D detailNoise,
            float seaLevel,
            InlandWaterHeightmapOverlay overlay,
            FillScratch scratch,
            int rasterRes)
        {
            var raster = scratch.Raster;
            var worldX = scratch.WorldX;
            var worldZ = scratch.WorldZ;
            var invVertical = 1f / Mathf.Max(0.01f, verticalSize);
            var evaluations = 0;
            for (var z = 0; z < rasterRes; z++)
            {
                var worldZv = worldZ[z];
                var row = z * rasterRes;
                for (var x = 0; x < rasterRes; x++)
                {
                    var worldXv = worldX[x];
                    var worldY = useSampler ? scratch.Sampler.Sample(fieldHeights, x, z) : 0f;
                    worldY = AddDetail(detailNoise, worldXv, worldZv, worldY, seaLevel);
                    if (input.OverlayApplies)
                    {
                        worldY = overlay.Resolve(worldXv, worldZv, worldY);
                        worldY = overlay.ApplyLakeShoreBank(worldXv, worldZv, worldY);
                        evaluations++;
                    }

                    raster[row + x] = Mathf.Clamp01((worldY - terrainBaseY) * invVertical);
                }
            }

            return evaluations;
        }

        private static float AddDetail(
            DeterministicNoise2D detailNoise, float worldX, float worldZ, float worldY, float seaLevel)
        {
            if (detailNoise == null || worldY <= seaLevel - 12f)
                return worldY;

            var detail = detailNoise.Fbm(worldX / 36f, worldZ / 36f, 3);
            var detailRidge = detailNoise.Ridged(worldX / 88f, worldZ / 88f, 2);
            return worldY + (detail - 0.5f) * 10f + detailRidge * 8f;
        }

        /// <summary>Copies the tile's own samples out; the halo was scaffolding for the blur.</summary>
        private static void CopyInner(float[] raster, float[] destination, int res, int rasterRes, int halo)
        {
            for (var z = 0; z < res; z++)
            {
                var source = (halo + z) * rasterRes + halo;
                var target = z * res;
                for (var x = 0; x < res; x++)
                    destination[target + x] = raster[source + x];
            }
        }

        /// <summary>Main-thread upload: the only place a tile touches its TerrainData.</summary>
        private static long UploadTile(TerrainData data, float[] inner, int res)
        {
            var heights = RentHeightBuffer(res);
            for (var z = 0; z < res; z++)
            {
                var row = z * res;
                for (var x = 0; x < res; x++)
                    heights[z, x] = inner[row + x];
            }

            var tap = Stopwatch.GetTimestamp();
            data.SetHeights(0, 0, heights);
            return MsSince(tap);
        }

        private static void RecordProfile(
            string terrainName, TilePureInput input, FillOutcome outcome, long setHeightsMs)
        {
            SetHeightsCallCount++;
            TilesBakedCount++;
            BakeProfiles.Add(new BakeProfile(
                terrainName, input.Resolution, outcome.SampleMs, setHeightsMs,
                outcome.OverlayEvaluations, outcome.OverlayApplied));
        }

        /// <summary>
        ///     Fills the collected tiles on workers in bounded windows, then uploads each window in tile order.
        /// </summary>
        private static void BakeParallelized(
            List<TilePureInput> pure,
            List<TerrainData> datas,
            List<string> names,
            LandformField field,
            float baseY,
            float vertical,
            DeterministicNoise2D detailNoise,
            float seaLevel,
            InlandWaterHeightmapOverlay overlay)
        {
            var total = pure.Count;
            var window = Mathf.Min(total, ParallelWindowTiles);
            if (_parallelSlots.Length < window)
                Array.Resize(ref _parallelSlots, window);
            var slots = _parallelSlots;
            var outcomes = new FillOutcome[total];
            var fillWallMs = 0L;
            LastFillWorkers = Mathf.Max(1, System.Environment.ProcessorCount);

            for (var start = 0; start < total; start += window)
            {
                var count = Mathf.Min(window, total - start);
                EnsureSlots(slots, count, pure, start);
                var fillTicks = Stopwatch.GetTimestamp();
                FillWindow(pure, start, count, field, baseY, vertical, detailNoise, seaLevel, overlay, slots,
                    outcomes);
                fillWallMs += MsSince(fillTicks);
                UploadWindow(datas, names, pure, start, count, slots, outcomes);
            }

            LastFillWallMs = fillWallMs;
        }

        /// <summary>One window's fill: plain tiles on workers, overlay tiles serial for the reason in the remark.</summary>
        private static void FillWindow(
            List<TilePureInput> pure,
            int start,
            int count,
            LandformField field,
            float baseY,
            float vertical,
            DeterministicNoise2D detailNoise,
            float seaLevel,
            InlandWaterHeightmapOverlay overlay,
            float[][] slots,
            FillOutcome[] outcomes)
        {
            Parallel.For(
                0,
                count,
                () => TakeScratch(),
                (i, state, scratch) =>
                {
                    var index = start + i;
                    if (!pure[index].OverlayApplies)
                    {
                        outcomes[index] = FillTile(
                            pure[index], field, baseY, vertical, detailNoise, seaLevel, overlay,
                            scratch, slots[i]);
                    }

                    return scratch;
                },
                scratch => ScratchPool.Add(scratch));

            var serial = RentSerialFillScratch();
            for (var i = 0; i < count; i++)
            {
                var index = start + i;
                if (!pure[index].OverlayApplies)
                    continue;
                outcomes[index] = FillTile(
                    pure[index], field, baseY, vertical, detailNoise, seaLevel, overlay, serial, slots[i]);
            }
        }

        /// <summary>One window's uploads, in the original tile order, on the calling thread.</summary>
        private static void UploadWindow(
            List<TerrainData> datas,
            List<string> names,
            List<TilePureInput> pure,
            int start,
            int count,
            float[][] slots,
            FillOutcome[] outcomes)
        {
            for (var i = 0; i < count; i++)
            {
                var index = start + i;
                var setHeightsMs = UploadTile(datas[index], slots[i], pure[index].Resolution);
                RecordProfile(names[index], pure[index], outcomes[index], setHeightsMs);
            }
        }

        private static void EnsureSlots(float[][] slots, int count, List<TilePureInput> pure, int start)
        {
            for (var i = 0; i < count; i++)
            {
                var res = pure[start + i].Resolution;
                var needed = res * res;
                if (slots[i] == null || slots[i].Length < needed)
                    slots[i] = new float[needed];
            }
        }

        private static FillScratch TakeScratch() =>
            ScratchPool.TryTake(out var scratch) ? scratch : new FillScratch();

        private static long MsSince(long startTicks) =>
            (Stopwatch.GetTimestamp() - startTicks) * 1000L / Stopwatch.Frequency;
    }
}
