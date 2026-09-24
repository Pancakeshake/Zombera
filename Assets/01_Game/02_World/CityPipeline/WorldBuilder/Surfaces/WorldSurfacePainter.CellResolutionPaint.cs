using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Landform-cell coarse paint + bilinear upscale for hub fast iteration.</summary>
    /// <remarks>
    ///     THIS FILE IS THE GRID/STAGE MACHINERY, and it is deliberately the least clever code in the painter.
    ///     Every tile is painted at a LOW resolution first, softened, then upscaled to the 512-texel alphamap,
    ///     because painting 512x512x32 directly costs roughly six times more than painting 256x256x32 and
    ///     upscaling. The whole stage exists as a performance measure, and every decision below is a
    ///     performance decision - except where the comments say otherwise, which is where the visible seams
    ///     come from.
    ///     <para>
    ///     THE GRID IS PER TILE, AND THAT IS THE ROOT OF THE SEAM INVESTIGATION. Each tile paints its own
    ///     coarse buffer from its own origin, then softens and upscales that buffer in isolation. There is no
    ///     shared halo and no cross-tile read anywhere in this file, so nothing here can blend a value across
    ///     a tile boundary - a discontinuity in the coarse buffer stays a discontinuity in the alphamap.
    ///     Whether that matters is decided upstream, by whether the PAINT produces the same values on both
    ///     sides; this file only carries them.
    ///     </para>
    ///     <para>
    ///     Two facts worth having before reading further, both measured rather than assumed:
    ///     <list type="bullet">
    ///         <item><c>SampleSrcAxis</c> places the LAST destination texel exactly on the last SOURCE texel
    ///         (<c>i0 == i1</c>, <c>t == 0</c>), so the upscale copies the boundary value rather than
    ///         interpolating toward anything outside the tile. It cannot invent a difference, and it cannot
    ///         smooth one away either.</item>
    ///         <item>The measured seam at X=1000 is already present in the coarse buffer, BEFORE the soften
    ///         (<c>CaptureCoarseBoundary</c> reports the two sides holding the same layer set and the same
    ///         total weight but distributing it differently by up to 0.297 of a layer). So both the soften and
    ///         the upscale are carriers of that defect, not sources of it.</item>
    ///     </list>
    ///     </para>
    /// </remarks>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>
        ///     Coarse and fine grid dimensions for a tile.
        /// </summary>
        /// <remarks>
        ///     <paramref name="maxResolution"/> is the knob that matters and it is normally SET (256), which is
        ///     why this returns a square 256x256 for every tile regardless of tile size or landform cell size.
        ///     The <c>tileSize / cellSize</c> branch below is the fallback used when no resolution is
        ///     configured, and it is NOT the path the pipeline takes - do not reason about the live paint grid
        ///     from the tile-size arithmetic, because that branch is dead in practice.
        ///     <para>
        ///     The consequence is worth stating plainly: the coarse grid does NOT follow the landform cell
        ///     grid. A 1000 m tile at 256 columns gives 3.906 m per coarse texel, whereas the landform and
        ///     biome fields are 16 m cells. Two neighbouring coarse texels therefore sample the SAME field cell
        ///     most of the time, and the field's own 16 m quantisation is invisible to the paint loop.
        ///     </para>
        /// </remarks>
        public static void ComputeCoarsePaintDimensions(
            float tileSizeX,
            float tileSizeZ,
            float landformCellSize,
            int maxResolution,
            out int coarseW,
            out int coarseH)
        {
            if (maxResolution > 0)
            {
                coarseW = maxResolution;
                coarseH = maxResolution;
                return;
            }

            coarseW = Mathf.Max(1, Mathf.CeilToInt(tileSizeX / landformCellSize));
            coarseH = Mathf.Max(1, Mathf.CeilToInt(tileSizeZ / landformCellSize));
        }

        /// <summary>
        /// Soft radius was tuned for full alphamap texels; scale down on coarse grids so
        /// world-space blur stays comparable (radius 2 @ 512 ≈ radius 1 @ 128).
        /// </summary>
        public static int SoftRadiusForGrid(int gridResolution, int referenceAlphamapResolution, int configuredRadius)
        {
            var radius = Mathf.Max(1, configuredRadius);
            if (gridResolution <= 0 || referenceAlphamapResolution <= 0)
                return radius;
            if (gridResolution >= referenceAlphamapResolution)
                return radius;
            return Mathf.Max(1, Mathf.RoundToInt(radius * (gridResolution / (float)referenceAlphamapResolution)));
        }

        private void PaintNaturalSurfaceAtCellResolution(in NaturalSurfacePaintArgs args) =>
            PaintCellResolutionCore(in args, applyAlphamap: true, out _, out _, out _);

        private void PaintCellResolutionCpu(
            in NaturalSurfacePaintArgs args,
            out long loopMs,
            out long softenMs,
            out long upscaleMs) =>
            PaintCellResolutionCore(in args, applyAlphamap: false, out loopMs, out softenMs, out upscaleMs);

        private void PaintAlphamapResolutionCpu(
            in NaturalSurfacePaintArgs args,
            out long loopMs,
            out long softenMs,
            out long upscaleMs) =>
            PaintAlphamapResolutionCore(in args, applyAlphamap: false, out loopMs, out softenMs, out upscaleMs);

        private void PaintCellResolutionCore(
            in NaturalSurfacePaintArgs args,
            bool applyAlphamap,
            out long loopMs,
            out long softenMs,
            out long upscaleMs)
        {
            var coarseRes = Mathf.Max(8, _coarsePaintResolution);
            ComputeCoarsePaintDimensions(
                args.Size.x, args.Size.z, args.Landforms.CellSize, coarseRes,
                out var coarseW, out var coarseH);
            var coarseMap = RentCoarseAlphamapBufferThreadAware(coarseW, coarseH, args.Layers);
            ClearAlphamapBuffer(coarseMap);
            var invCoarseW = 1f / coarseW;
            var invCoarseH = 1f / coarseH;
            // Stamped because the ledger's row index is derived from these three numbers and nothing else can say
            // what they were: `row = (z + 0.5) * alphamapHeight / coarseH`, with z iterating the COARSE grid.
            RecordBoundaryLedgerPaintGrid(_currentPaintTileId, args.Height, args.Width, coarseW, coarseH);
            var sw = Stopwatch.StartNew();
            using (PaintLoopMarker.Auto())
                PaintCoarseMap(args, coarseMap, coarseW, coarseH, invCoarseW, invCoarseH);

            // Sampled HERE, between the paint loop and the soften: the coarse buffer holds exactly what the paint
            // decisions produced. The upscale reads only its own tile's last source texel and the soften is a
            // local blur, so a composition difference in the final alphamap must already be visible here.
            CaptureCoarseBoundary(_currentPaintTileId, false, coarseW, coarseH, coarseMap, args.Layers);
            CaptureCoarseBoundary(_currentPaintTileId, true, coarseW, coarseH, coarseMap, args.Layers);

            loopMs = sw.ElapsedMilliseconds;
            sw.Restart();
            using (SoftenMarker.Auto())
                SoftenCoarseMapBeforeUpscale(args, coarseMap, coarseW, coarseH, coarseRes);

            // Sampled AGAIN, on the other side of the blur: the pre-soften capture above shows the two sides
            // holding the same layer set with a 0.297-per-layer difference, while the final alphamap step at the
            // same rows is 0.678. One capture at one end of the pipeline cannot say which stage did that.
            CaptureCoarseBoundaryAfterSoften(_currentPaintTileId, false, coarseW, coarseH, coarseMap, args.Layers);
            CaptureCoarseBoundaryAfterSoften(_currentPaintTileId, true, coarseW, coarseH, coarseMap, args.Layers);

            softenMs = sw.ElapsedMilliseconds;
            sw.Restart();
            using (UpscaleMarker.Auto())
                UpscaleCoarseMap(args, coarseMap, coarseW, coarseH);

            upscaleMs = sw.ElapsedMilliseconds;
            sw.Restart();
            using (SoftenMarker.Auto())
            {
                if (SoftenUpscaledMap(args))
                    softenMs += sw.ElapsedMilliseconds;
            }

            if (!applyAlphamap)
                return;

            sw.Restart();
            using (SetAlphamapMarker.Auto())
                args.Data.SetAlphamaps(0, 0, args.Map);
            _paintLoopMs += loopMs;
            _paintSoftenMs += softenMs;
            _paintUpscaleMs += upscaleMs;
            _paintSetAlphamapMs += sw.ElapsedMilliseconds;
            _paintTileCount++;
            MarkOrSyncPaintedTile(args.Terrain, args.Width, args.Height);
        }

        /// <summary>Paints the coarse landform-cell grid, serially on tile workers and in parallel otherwise.</summary>
        private void PaintCoarseMap(
            in NaturalSurfacePaintArgs args,
            float[,,] coarseMap,
            int coarseW,
            int coarseH,
            float invCoarseW,
            float invCoarseH)
        {
            var origin = args.Origin;
            var size = args.Size;
            var layers = args.Layers;
            var landforms = args.Landforms;
            var water = args.Water;
            var biomes = args.Biomes;
            var naturalRecords = args.NaturalRecords;
            var seaLevel = args.SeaLevel;
            var alphaHeight = args.Height;
            Action<int> paintRow = z =>
            {
                // Attribution is reported in ALPHAMAP rows because that is the grid the seam lives in - the
                // coarse backing grid is an implementation detail, and an owner recorded against it would not
                // line up with the texels the probes read.
                SetAttributionRow((int)((z + 0.5f) * alphaHeight / coarseH));
                // ROWS keep the cell-CENTRE convention, because a tile's vertical extent is not where the defect
                // was measured and changing it would move every row index the probes are keyed on for no gain.
                var worldZ = origin.z + (z + 0.5f) * invCoarseH * size.z;
                for (var x = 0; x < coarseW; x++)
                {
                    // Column is recorded in COARSE columns; the seam capture converts the band through
                    // SeamCaptureBand and only ever looks at the last few, which exist in both resolutions.
                    SetAttributionColumn(x);
                    // COLUMNS are anchored on their CORNERS, not their centres, and that is the fix for the tile
                    // seam. With cell centres, the last column of a tile sits half a cell INSIDE its own edge and
                    // the first column of the next tile sits half a cell inside ITS edge, so the two samples that
                    // straddle a shared edge are a whole cell apart with neither on the edge - at X=1000 that is
                    // 998.05 against 1001.95, and the field's own gradient across those 3.9 m moves the height
                    // sample by up to 1.86 m, which changes the sampled biome weight and therefore what is painted.
                    // The two sides then hold the same layer set with a 0.297-per-layer difference.
                    //
                    // COLUMNS keep the cell-CENTRE convention too. A corner-anchored lattice (sampling at
                    // `origin + i * size/(coarseW-1)`) does put a sample exactly on each tile's edge and therefore
                    // makes both tiles read the same height there - it was built and measured, and it made the seam
                    // WORSE, not better: `rowsOverBar 94 -> 215`, `worstStep 0.678 -> 1.000`, with the whole
                    // boundary row range 0..90 and 441..511 newly affected. The reason is the edge cell: anchoring
                    // on corners leaves the last cell DOUBLE WIDTH with no sample in its outer half, so the edge
                    // texel is painted from a value evaluated a full cell inside the tile. Matched samples are not
                    // worth a mis-evaluated edge. Reverted; see the P21n entry in docs/terrain-blend-log.md.
                    var worldX = origin.x + (x + 0.5f) * invCoarseW * size.x;
                    PaintTexel(new PaintTexelArgs
                    {
                        Target = new AlphamapWriteTarget(coarseMap, z, x, layers),
                        WorldX = worldX,
                        WorldZ = worldZ,
                        Landforms = landforms,
                        Water = water,
                        Biomes = biomes,
                        NaturalRecords = naturalRecords,
                        SeaLevel = seaLevel
                    });
                }
            };
            if (AlphamapSoftBlendUtility.TileWorkerMode)
            {
                for (var z = 0; z < coarseH; z++)
                    paintRow(z);
            }
            else
                Parallel.For(0, coarseH, paintRow);
        }

        private void PaintNaturalSurfaceAtAlphamapResolution(in NaturalSurfacePaintArgs args) =>
            PaintAlphamapResolutionCore(in args, applyAlphamap: true, out _, out _, out _);

        /// <summary>
        ///     The alternative to the coarse path: paint the alphamap grid directly, optionally on a stride.
        /// </summary>
        /// <remarks>
        ///     Not the shipping path (Quality mode sets <c>_useCellResolutionPaint = true</c>), and it is the
        ///     expensive one - it exists for correctness comparison and for modes that need full resolution.
        ///     Two details that matter if you ever enable it:
        ///     <list type="bullet">
        ///         <item>Attribution row and column are set PER TEXEL here, so the seam captures work at full
        ///         resolution. Under the coarse path the same captures see coarse indices instead, which is why
        ///         <c>NaturalSurfaceCpuJob.ColumnCount</c> is resolved to the COARSE width on the main thread -
        ///         passing the alphamap width there puts every coarse column outside the capture band and
        ///         reports a false "the blend never ran".</item>
        ///         <item>With <c>stride &gt; 1</c> the skipped texels are filled afterwards by
        ///         <c>FillStrideGapsBilinear</c>, so a strided run is not directly comparable to a stride-1 run
        ///         at the texel level.</item>
        ///     </list>
        /// </remarks>
        private void PaintAlphamapResolutionCore(
            in NaturalSurfacePaintArgs args,
            bool applyAlphamap,
            out long loopMs,
            out long softenMs,
            out long upscaleMs)
        {
            var stride = Mathf.Max(1, _paintTexelStride);
            var invH = 1f / args.Height;
            var invW = 1f / args.Width;
            ClearAlphamapBuffer(args.Map);
            var sw = Stopwatch.StartNew();
            using (PaintLoopMarker.Auto())
            {
                var zCount = (args.Height + stride - 1) / stride;
                var origin = args.Origin;
                var size = args.Size;
                var map = args.Map;
                var width = args.Width;
                var layers = args.Layers;
                var landforms = args.Landforms;
                var water = args.Water;
                var biomes = args.Biomes;
                var naturalRecords = args.NaturalRecords;
                var seaLevel = args.SeaLevel;
                Action<int> paintZi = zi =>
                {
                    var z = zi * stride;
                    var worldZ = origin.z + (z + 0.5f) * invH * size.z;
                    for (var x = 0; x < width; x += stride)
                    {
                        SetAttributionRow(z);
                        SetAttributionColumn(x);
                        var worldX = origin.x + (x + 0.5f) * invW * size.x;
                        PaintTexel(new PaintTexelArgs
                        {
                            Target = new AlphamapWriteTarget(map, z, x, layers),
                            WorldX = worldX,
                            WorldZ = worldZ,
                            Landforms = landforms,
                            Water = water,
                            Biomes = biomes,
                            NaturalRecords = naturalRecords,
                            SeaLevel = seaLevel
                        });
                    }
                };
                if (AlphamapSoftBlendUtility.TileWorkerMode)
                {
                    for (var zi = 0; zi < zCount; zi++)
                        paintZi(zi);
                }
                else
                    Parallel.For(0, zCount, paintZi);

                if (stride > 1)
                    AlphamapSoftBlendUtility.FillStrideGapsBilinear(
                        args.Map, args.Width, args.Height, args.Layers, stride);
            }

            loopMs = sw.ElapsedMilliseconds;
            upscaleMs = 0;
            sw.Restart();
            using (SoftenMarker.Auto())
            {
                if (_softenAlphamapEdges && !_skipAlphamapSoften &&
                    _effectivePostSoftRadius > 0 && _effectivePostSoftStrength > 0.001f)
                {
                    var softArgs = new AlphamapSoftBlendUtility.SoftenNaturalEdgesArgs(
                        args.Map,
                        RentAlphamapSoftScratchThreadAware(args.Width, args.Height, args.Layers),
                        args.Width,
                        args.Height,
                        args.Layers,
                        _effectivePostSoftRadius,
                        _effectivePostSoftStrength);
                    var passes = Mathf.Max(1, _effectivePostSoftPasses);
                    if (_configuredPaintMode == SurfacePaintQualityMode.Quality &&
                        args.Width >= 256 &&
                        args.Height >= 256)
                        AlphamapSoftBlendUtility.SoftenNaturalEdgesPassesDownsampled(
                            softArgs, passes, divisor: 4);
                    else
                        AlphamapSoftBlendUtility.SoftenNaturalEdgesPasses(softArgs, passes);
                }
            }

            softenMs = sw.ElapsedMilliseconds;
            if (!applyAlphamap)
                return;

            sw.Restart();
            using (SetAlphamapMarker.Auto())
                args.Data.SetAlphamaps(0, 0, args.Map);
            _paintLoopMs += loopMs;
            _paintSoftenMs += softenMs;
            _paintSetAlphamapMs += sw.ElapsedMilliseconds;
            _paintTileCount++;
            MarkOrSyncPaintedTile(args.Terrain, args.Width, args.Height);
        }

        private void MarkOrSyncPaintedTile(Terrain terrain, int width, int height)
        {
            if (SyncBackend != null)
                SyncBackend.MarkDirty(terrain, new RectInt(0, 0, width, height));
            else
                MicroSplatTerrainBinder.SyncControlTexturesOnly(terrain);
        }

        private static void ClearAlphamapBuffer(float[,,] map)
        {
            if (map == null)
                return;
            Array.Clear(map, 0, map.Length);
        }
    }
}
