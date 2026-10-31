using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The carve's equivalent of the owner's SMOOTH HEIGHT brush, applied to the baked heightmap over the bank.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE OWNER'S OWN DIAGNOSIS, and the reason this exists: *"the problem is usually resolved by me manually
    ///     using my smooth height brush over the bank area at 100 opacity - what is the equivalent of doing this to
    ///     the carve?"* Unity's Smooth Height is
    ///     <c>h &lt;- lerp(h, mean(neighbourhood), opacity * falloff(distanceFromBrushCentre))</c>, evaluated per
    ///     heightmap sample. At 100 opacity, inside the falloff, <c>h</c> BECOMES the local mean, and sweeping the
    ///     brush is repeated application. That is a Gaussian blur of the heightmap, and this is the same operation.
    ///     </para>
    ///     <para>
    ///     IT HAS TO RUN AT HEIGHTMAP RESOLUTION, AND THAT IS THE WHOLE POINT. The pipeline already has a bank
    ///     relaxation - <c>InlandWaterFootprintPlan.SmoothRiverBanks</c> - and it acts on the 15 m PLANNING raster.
    ///     Three builds with it, without it, and with its neighbour average changed produced **byte-identical**
    ///     acceptance numbers, which is what proved the coarse field was never where the roughness lived. A blur can
    ///     only remove detail finer than its own sample spacing; at 15 m it cannot see a 2 m wall at all. This runs at
    ///     <see cref="InlandWaterHeightmapOverlay" />'s evaluation spacing - 1.95 m at the production raster.
    ///     </para>
    ///     <para>
    ///     IT IS A FINISHER, NOT A FIX, AND IT MUST NOT BE MISTAKEN FOR ONE. A blur conserves the local mean, so it
    ///     removes a STEP - which is high frequency - while preserving the bed, the waterline and the hillside, which
    ///     are not. It therefore cannot repair ground that is in the wrong PLACE: the 23.50 m `proud` outlier is
    ///     ground missing 23.50 m of height, and blurring spreads that deficit over a wider area rather than filling
    ///     it. Its purpose is to take the TAIL off a profile that is already right - `river-bank`'s median step is
    ///     0.33 m either way, and it is the 4.31 m worst case this is for.
    ///     </para>
    ///     <para>
    ///     WHICH IS ALSO ITS DANGER, and the reason it reports what it moved. A pass that makes a metric green can
    ///     hide the next regression - `SmoothRiverBanks` was measurably inert for three builds before anyone
    ///     noticed. <see cref="LastSamplesWritten" /> and <see cref="LastMaxMoveMeters" /> exist so that "the
    ///     smoothing fixed it" stays distinguishable from "the smoothing hid it".
    ///     </para>
    /// </remarks>
    public static class InlandWaterBankSmoothing
    {
        /// <summary>
        ///     Gaussian kernel half-width in heightmap samples. Three gives a 7-tap kernel.
        /// </summary>
        /// <remarks>
        ///     SIZED FROM THE DEFECT, NOT FROM TASTE. The worst surviving step is `river-bank`'s 4.31 m; spreading
        ///     that over the ~4 sigma a Gaussian needs puts the slope at roughly 0.28 m/m, comfortably inside the
        ///     0.5 m/m a bank can carry. At the production 1.95 m spacing sigma = 2 samples = 3.9 m, which is the
        ///     3-4 m the arithmetic asks for and about the radius of the brush the owner was using by hand.
        /// </remarks>
        private const int KernelRadius = 3;

        /// <summary>
        ///     exp(-k^2 / (2 * SigmaSamples^2)) for k = -3..3, normalised. Written out rather than computed so the
        ///     shape is reviewable, and so nothing depends on static initialisation order.
        /// </summary>
        private static readonly float[] Kernel =
        {
            0.070154f, 0.131092f, 0.190713f, 0.216106f, 0.190713f, 0.131092f, 0.070154f
        };

        /// <summary>
        ///     How many times the brush is swept. The owner sweeps by hand; each pass here is one sweep, and each
        ///     reads the PREVIOUS pass's masked result, which is what makes repeated application behave like a brush
        ///     rather than like one very wide kernel.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     TWELVE, WHICH DOUBLES THE BLUR RADIUS. sigma grows as the square root of the sweep count, so the
        ///     progression is 1 sweep = 3.9 m, 3 = 6.8 m, **12 = 13.5 m**. The owner asked for a doubling after the
        ///     first increase, and this is the sweep count that actually delivers one.
        ///     </para>
        ///     <para>
        ///     THREE SWEEPS MEASURED AS ALMOST NOTHING, WHICH IS WHY THE JUMP IS THIS LARGE. Going 1 -> 3 sweeps
        ///     moved `step INSIDE` p90 only 0.84 -> 0.81 and left the HIGHEST-surface worst step at **1.96 m,
        ///     unchanged**. A blur removes detail finer than its own radius; between 3.9 m and 6.8 m there was nothing
        ///     left to remove, so the roughness that survives must live at a coarser scale than either. 13.5 m is the
        ///     first value that reaches it.
        ///     </para>
        ///     <para>
        ///     COVERAGE WAS NOT THE PROBLEM, AND THAT WAS MEASURED BEFORE TOUCHING THIS NUMBER. `BANKCOV` walks both
        ///     banks at +/-40 m along all 105 controls: **208 probes, 4 with zero weight (1.9 per cent), longest
        ///     zero run one control**. The brush already ran the whole 2854 m; what it lacked was strength.
        ///     </para>
        ///     <para>
        ///     A WIDER BLUR REACHES FARTHER INTO THE CHANNEL FROM THE PARTIAL-WEIGHT BAND, which is why the weight is
        ///     exactly zero at and inside `half` (see the mask). The edge sample itself is never blended, at any
        ///     sigma, so raising this cannot reintroduce the `proud 59 -> 352` failure - but it is re-measured rather
        ///     than assumed, because that failure was also "obviously safe" beforehand.
        ///     </para>
        /// </remarks>
        private const int Sweeps = 12;

        /// <summary>Below this a weight or a move is treated as nothing, so untouched tiles cost nothing.</summary>
        private const float Epsilon = 0.0001f;

        /// <summary>
        ///     How far the bake raster is extended beyond the tile on every side before the brush runs, in samples.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WITHOUT THIS THE PASS LIFTED THE TILES, AND THE OWNER PHOTOGRAPHED IT. The first version blurred each
        ///     tile in isolation with its edges clamped, so a sample near a tile edge was pulled toward its OWN edge
        ///     value instead of the neighbour's interior - and the neighbour did the mirror image. Each tile's
        ///     near-edge band therefore bent toward a different value and the whole map came out in visible 1000 m
        ///     squares, worst exactly where the brush was strongest.
        ///     </para>
        ///     <para>
        ///     The comment that used to sit on the vertical blur claimed the MASK would keep that seam invisible. It
        ///     did not, and it could not: the weight controls how much a sample blends, not what it blends TOWARD, and
        ///     the thing it was blending toward was a clamped edge. A wrong reason recorded confidently is worse than
        ///     no reason, so it is replaced by this.
        ///     </para>
        ///     <para>
        ///     THE HALO IS EXACT, NOT A MARGIN. Sequential convolution grows the support by <see cref="KernelRadius" />
        ///     per sweep, so `KernelRadius * Sweeps` is the full reach of the combined kernel - nothing outside it can
        ///     influence the result. The extended samples are built by the SAME world-position formula as the tile's
        ///     own, so this tile's halo and the neighbour's interior are the same numbers by construction, which is
        ///     what makes the join disappear rather than merely get smaller.
        ///     </para>
        /// </remarks>
        public const int HaloSamples = KernelRadius * Sweeps;

        private static float[] _current = System.Array.Empty<float>();
        private static float[] _horizontal = System.Array.Empty<float>();
        private static float[] _vertical = System.Array.Empty<float>();
        private static float[] _weights = System.Array.Empty<float>();

        /// <summary>Per-row span of cells whose weight exceeds <see cref="Epsilon" />; min &gt; max means empty.</summary>
        private static int[] _rowMin = System.Array.Empty<int>();
        private static int[] _rowMax = System.Array.Empty<int>();

        /// <summary>Samples the pass rewrote on the last bake pass.</summary>
        public static long LastSamplesWritten { get; private set; }

        /// <summary>The largest distance any one sample moved on the last bake pass, in METRES.</summary>
        /// <remarks>
        ///     CONVERTED FROM THE NORMALISED BUFFER, and the first version of this reported the raw buffer value
        ///     under a `Meters` name. A heightmap sample is `0..1` of the terrain's vertical size - 1600 m on the
        ///     production grid - so `0.005` was reported as five millimetres when it is eight METRES. That is the
        ///     difference between "the pass is inert" and "the pass is moving ground", which are opposite
        ///     conclusions drawn from the same number, so the conversion lives here rather than in the reader's
        ///     head.
        /// </remarks>
        public static float LastMaxMoveMeters { get; private set; }

        /// <summary>Tiles the pass actually wrote to on the last bake pass.</summary>
        public static int LastTilesSmoothed { get; private set; }

        /// <summary>Clears the diagnostics, so a bake pass reports its own numbers rather than a running total.</summary>
        public static void ResetDiagnostics()
        {
            LastSamplesWritten = 0;
            LastMaxMoveMeters = 0f;
            LastTilesSmoothed = 0;
        }

        /// <summary>
        ///     Brushes the bank area of one baked tile. Returns the number of samples it changed.
        /// </summary>
        /// <remarks>
        ///     Called AFTER the precision overlay and BEFORE the heights reach the TerrainData, so what the owner
        ///     sees is smoothed rather than a smoothed value being re-interpreted by a later writer. Tiles no river
        ///     reaches are rejected by the weight scan, which is the same walk the blur would do - so a tile with no
        ///     bank costs one weight evaluation per sample and nothing else.
        /// </remarks>
        public static int Apply(
            float[] raster,
            int rasterResolution,
            int innerResolution,
            int halo,
            float[] worldXByColumn,
            float[] worldZByRow,
            InlandWaterHeightmapOverlay overlay,
            float terrainVerticalSizeMeters)
        {
            if (!CanApply(raster, rasterResolution, worldXByColumn, worldZByRow, overlay))
                return 0;

            var count = rasterResolution * rasterResolution;
            EnsureBuffers(count);
            EnsureBand(rasterResolution);

            if (!ScanWeights(rasterResolution, worldXByColumn, worldZByRow, overlay))
                return 0;

            System.Array.Copy(raster, _current, count);

            for (var sweep = 0; sweep < Sweeps; sweep++)
            {
                BlurHorizontallyBanded(_current, _horizontal, rasterResolution);
                BlurVerticallyBanded(_horizontal, _vertical, rasterResolution);
                ApplyMaskedBand(rasterResolution);
            }

            var changed = CopyBackInner(raster, rasterResolution, innerResolution, halo, out var maxMove);
            if (changed == 0)
                return 0;

            LastTilesSmoothed++;
            LastSamplesWritten += changed;
            var movedMetres = maxMove * Mathf.Max(1f, terrainVerticalSizeMeters);
            if (movedMetres > LastMaxMoveMeters)
                LastMaxMoveMeters = movedMetres;
            return changed;
        }

        private static bool CanApply(
            float[] raster,
            int rasterResolution,
            float[] worldXByColumn,
            float[] worldZByRow,
            InlandWaterHeightmapOverlay overlay)
        {
            if (raster == null || overlay == null || rasterResolution < KernelRadius * 2 + 1)
                return false;
            if (worldXByColumn == null || worldZByRow == null)
                return false;
            if (worldXByColumn.Length < rasterResolution || worldZByRow.Length < rasterResolution)
                return false;
            return raster.Length >= rasterResolution * rasterResolution;
        }

        /// <summary>
        ///     ONLY THE INNER REGION IS WRITTEN BACK. The halo exists so the blur has real neighbours to read; the
        ///     ground it computes out there belongs to the tile next door, which computes its own and must not be
        ///     overwritten with this tile's copy of it. The per-row span keeps the walk over the halo out of this
        ///     loop as well; a row with no weighted cell is skipped whole.
        /// </summary>
        private static int CopyBackInner(
            float[] raster, int rasterResolution, int innerResolution, int halo, out float maxMove)
        {
            var changed = 0;
            maxMove = 0f;
            for (var z = 0; z < innerResolution; z++)
            {
                var rasterRow = halo + z;
                var minX = Mathf.Max(_rowMin[rasterRow], halo);
                var maxX = Mathf.Min(_rowMax[rasterRow], halo + innerResolution - 1);
                var row = rasterRow * rasterResolution;
                for (var x = minX; x <= maxX; x++)
                {
                    var i = row + x;
                    var value = _current[i];
                    var move = Mathf.Abs(value - raster[i]);
                    if (move <= Epsilon)
                        continue;

                    raster[i] = value;
                    changed++;
                    if (move > maxMove)
                        maxMove = move;
                }
            }

            return changed;
        }

        /// <summary>
        ///     Scans the weight mask once and records, per row, the span of cells it actually writes.
        /// </summary>
        /// <remarks>
        ///     THE BAND IS EXACT, NOT A MARGIN, AND THAT IS THE WHOLE ARGUMENT FOR B2. A cell is written only by
        ///     the masked lerp, and only when its weight exceeds <see cref="Epsilon" />; every other cell of
        ///     <c>_current</c> is therefore identical to the input raster at every sweep, in the full-raster
        ///     algorithm and in this one. The span recorded here is the set of cells that can be written, so the
        ///     blur and the lerp can be restricted to it without changing a single value.
        /// </remarks>
        private static bool ScanWeights(
            int resolution, float[] worldXByColumn, float[] worldZByRow, InlandWaterHeightmapOverlay overlay)
        {
            var any = false;
            for (var z = 0; z < resolution; z++)
            {
                var row = z * resolution;
                var worldZ = worldZByRow[z];
                var min = resolution;
                var max = -1;
                for (var x = 0; x < resolution; x++)
                {
                    var weight = overlay.BankSmoothWeight(worldXByColumn[x], worldZ);
                    _weights[row + x] = weight;
                    if (weight <= Epsilon)
                        continue;
                    any = true;
                    if (x < min)
                        min = x;
                    if (x > max)
                        max = x;
                }

                _rowMin[z] = min;
                _rowMax[z] = max;
            }

            return any;
        }

        /// <summary>
        ///     Horizontal pass over only the columns the vertical pass will read.
        /// </summary>
        /// <remarks>
        ///     Row <c>r</c>'s columns are the union of the weighted spans of the rows within
        ///     <see cref="KernelRadius" /> of it, because those are exactly the rows whose vertical result reads
        ///     row <c>r</c>'s horizontal value at its own column. Everything else is never read by a written
        ///     cell, and leaving it stale costs nothing - it is not in any band.
        /// </remarks>
        private static void BlurHorizontallyBanded(float[] source, float[] destination, int resolution)
        {
            for (var z = 0; z < resolution; z++)
            {
                var lo = resolution;
                var hi = -1;
                var first = Mathf.Max(0, z - KernelRadius);
                var last = Mathf.Min(resolution - 1, z + KernelRadius);
                for (var r = first; r <= last; r++)
                {
                    if (_rowMin[r] > _rowMax[r])
                        continue;
                    lo = Mathf.Min(lo, _rowMin[r]);
                    hi = Mathf.Max(hi, _rowMax[r]);
                }

                if (hi < 0)
                    continue;

                var row = z * resolution;
                for (var x = lo; x <= hi; x++)
                {
                    var sum = 0f;
                    for (var k = -KernelRadius; k <= KernelRadius; k++)
                        sum += source[row + Mathf.Clamp(x + k, 0, resolution - 1)] * Kernel[k + KernelRadius];
                    destination[row + x] = sum;
                }
            }
        }

        /// <summary>
        ///     Vertical pass at the weighted cells only - the only cells the masked lerp reads.
        /// </summary>
        /// <remarks>
        ///     THE CLAMP IS HARMLESS BECAUSE THE RASTER IS EXTENDED FIRST: it only ever bites outside the halo,
        ///     which is <see cref="HaloSamples" /> samples beyond anything written back. Each source cell read here
        ///     has already been computed by <see cref="BlurHorizontallyBanded" />, because row <c>z</c> is inside
        ///     the radius of every row this loop reads.
        /// </remarks>
        private static void BlurVerticallyBanded(float[] source, float[] destination, int resolution)
        {
            for (var z = 0; z < resolution; z++)
            {
                if (_rowMin[z] > _rowMax[z])
                    continue;

                var row = z * resolution;
                for (var x = _rowMin[z]; x <= _rowMax[z]; x++)
                {
                    var sum = 0f;
                    for (var k = -KernelRadius; k <= KernelRadius; k++)
                        sum += source[Mathf.Clamp(z + k, 0, resolution - 1) * resolution + x] *
                               Kernel[k + KernelRadius];
                    destination[row + x] = sum;
                }
            }
        }

        /// <summary>The masked lerp, restricted to the same written band. Same operator order as before.</summary>
        private static void ApplyMaskedBand(int resolution)
        {
            for (var z = 0; z < resolution; z++)
            {
                if (_rowMin[z] > _rowMax[z])
                    continue;

                var row = z * resolution;
                for (var x = _rowMin[z]; x <= _rowMax[z]; x++)
                {
                    var i = row + x;
                    var weight = _weights[i];
                    if (weight > Epsilon)
                        _current[i] = Mathf.Lerp(_current[i], _vertical[i], weight);
                }
            }
        }

        private static void EnsureBand(int resolution)
        {
            if (_rowMin.Length >= resolution)
                return;
            _rowMin = new int[resolution];
            _rowMax = new int[resolution];
        }

        /// <summary>Grows the scratch buffers once and never per tile - a tile is 263,169 samples.</summary>
        private static void EnsureBuffers(int count)
        {
            if (_current.Length >= count)
                return;

            _current = new float[count];
            _horizontal = new float[count];
            _vertical = new float[count];
            _weights = new float[count];
        }
    }
}
