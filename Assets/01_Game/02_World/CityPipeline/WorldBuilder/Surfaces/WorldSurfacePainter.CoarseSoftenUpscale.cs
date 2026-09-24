using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The soften and upscale half of the coarse paint stage, split out of
    ///     <c>WorldSurfacePainter.CellResolutionPaint.cs</c> to keep each file well under the 500-line limit.
    /// </summary>
    /// <remarks>
    ///     WHAT LIVES HERE AND WHY IT MATTERS. Every tile paints a low-resolution coarse buffer and then softens
    ///     and upscales it, purely as a performance measure: painting 512x512x32 directly costs roughly six
    ///     times more than painting 256x256x32 and upscaling. The two stages below are the entire post-paint
    ///     treatment, and between them they have been blamed for visible tile seams more than once.
    ///     <para>
    ///     BOTH ARE CARRIERS, NOT SOURCES. That is worth stating up front because it retires a whole class of
    ///     hypothesis:
    ///     <list type="bullet">
    ///         <item>The blur reads only the tile's own coarse buffer, so it cannot import a neighbour's values
    ///         and cannot smooth a boundary difference either - at the tile edge the kernel effectively repeats
    ///         the edge value.</item>
    ///         <item>The upscale's <c>SampleSrcAxis</c> places the last destination texel exactly on the last
    ///         source texel (<c>i0 == i1</c>, <c>t == 0</c>), so it copies rather than interpolating toward
    ///         anything outside the tile.</item>
    ///     </list>
    ///     Measured on the world seam at X=1000: the difference between the two tiles is ALREADY present in the
    ///     coarse buffer before either of these runs (<c>CaptureCoarseBoundary</c>: same layer set, same total
    ///     weight, up to 0.297 of a layer differently distributed). So neither widen-the-blur nor
    ///     change-the-upscale can fix it, and both have been tried and reverted.
    ///     </para>
    /// </remarks>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>Softens the coarse grid before upscale so world-space blur stays comparable at low resolution.</summary>
        /// <remarks>
        ///     THIS BLUR IS WHY THE PIPELINE QUALITY SETTING DOES NOT NEED A FULL-RESOLUTION PASS. Blurring at
        ///     256 achieves the same WORLD-space softening as blurring at 512 for a quarter of the work, which
        ///     is what <see cref="SoftRadiusForGrid"/> is compensating for: a radius tuned for 512 texels is
        ///     scaled DOWN when applied to a coarser grid, or the blur would reach twice as far in metres.
        ///     <para>
        ///     <c>_softBeforeUpscaleOnly</c> is true in the shipping configuration, and it changes this method
        ///     from "the cheap blur" into "the ONLY blur" - it takes the POST-upscale radius and strength
        ///     instead of the coarse ones, and enforces a minimum radius of 2. <see cref="SoftenUpscaledMap"/>
        ///     then declines to run. Read the two together: the intent is that softening happens exactly once,
        ///     here, on the small grid.
        ///     </para>
        ///     <para>
        ///     THE BLUR IS PER TILE AND CLAMPED AT THE EDGE, as described in the type-level note. That was
        ///     tested as a seam cause and is not one: a variant that widened the halo measured WORSE
        ///     (17 -> 24 rows over the 0.25 step bar), and the boundary difference is present before this runs.
        ///     </para>
        /// </remarks>
        private void SoftenCoarseMapBeforeUpscale(
            in NaturalSurfacePaintArgs args,
            float[,,] coarseMap,
            int coarseW,
            int coarseH,
            int coarseRes)
        {
            if (!_softenAlphamapEdges || _skipAlphamapSoften)
                return;

            var softRadiusSrc = _softBeforeUpscaleOnly
                ? _effectivePostSoftRadius
                : _effectiveCoarseSoftRadius;
            var coarseSoftRadius = SoftRadiusForGrid(coarseRes, args.Width, softRadiusSrc);
            if (_softBeforeUpscaleOnly)
                coarseSoftRadius = Mathf.Max(2, coarseSoftRadius);
            var softStrength = _softBeforeUpscaleOnly
                ? _effectivePostSoftStrength
                : _coarseSoftStrength;
            var softPasses = _softBeforeUpscaleOnly
                ? Mathf.Max(1, _effectivePostSoftPasses)
                : 1;
            AlphamapSoftBlendUtility.SoftenNaturalEdgesPasses(
                new AlphamapSoftBlendUtility.SoftenNaturalEdgesArgs(
                    coarseMap,
                    RentCoarseAlphamapSoftScratchThreadAware(coarseW, coarseH, args.Layers),
                    coarseW,
                    coarseH,
                    args.Layers,
                    coarseSoftRadius,
                    softStrength),
                softPasses);
        }

        /// <summary>
        ///     Blows the coarse grid back up to the alphamap. Two strategies, chosen by the paint mode.
        /// </summary>
        /// <remarks>
        ///     <c>UpscaleBilinearPreserveWeights</c> is the quality path. Read <c>SampleSrcAxis</c> alongside it:
        ///     for the LAST destination texel on an axis it computes <c>srcF = srcSize - 0.5</c>, clamps
        ///     <c>i0 = i1 = srcSize - 1</c> and sets <c>t = 0</c>, so it reads only that tile's own final source
        ///     texel. Two consequences, and they point in opposite directions:
        ///     <list type="bullet">
        ///         <item>It CANNOT create a value that is not already in the coarse buffer, so a seam visible
        ///         after this call is a seam in the coarse data.</item>
        ///         <item>It also cannot SMOOTH one, so widening or blurring here is not a lever for a
        ///         boundary discontinuity.</item>
        ///     </list>
        ///     <para>
        ///     <c>UpscaleBlockReplicate</c> is the fast-iteration path and is deliberately blocky - it is only
        ///     reached when <c>_skipAlphamapSoften &amp;&amp; UseFastPaintSampling</c>, i.e. when the caller has
        ///     accepted visible texel blocks in exchange for speed. Do not compare a fast-mode render against a
        ///     quality-mode one when judging blending.
        ///     </para>
        /// </remarks>
        private void UpscaleCoarseMap(
            in NaturalSurfacePaintArgs args,
            float[,,] coarseMap,
            int coarseW,
            int coarseH)
        {
            if (!_skipAlphamapSoften || !UseFastPaintSampling)
            {
                AlphamapSoftBlendUtility.UpscaleBilinearPreserveWeights(
                    coarseMap, coarseW, coarseH, args.Map, args.Width, args.Height, args.Layers);
                return;
            }

            ClearAlphamapBuffer(args.Map);
            AlphamapSoftBlendUtility.UpscaleBlockReplicate(
                coarseMap, coarseW, coarseH, args.Map, args.Width, args.Height, args.Layers);
        }

        /// <summary>Post-upscale soften; returns false when the configuration skips it.</summary>
        /// <remarks>
        ///     THIS RETURNS FALSE IN THE SHIPPING CONFIGURATION, BY DESIGN. <c>_softBeforeUpscaleOnly</c> is
        ///     true, so the work is done by <see cref="SoftenCoarseMapBeforeUpscale"/> on the small grid and this
        ///     method is dead code at runtime. It is kept because the alternative was measured and rejected, and
        ///     the numbers are the reason to leave it off: softening the 512 grid instead cost
        ///     <c>21,665 -> 130,451 ms</c> of CPU (the coarse-grid cost model does NOT transfer - a 512 pass is
        ///     roughly six times more expensive per pass), took the paint stage from <c>24,761 -> 46,987 ms</c>
        ///     (+90%) and the whole build from <c>68,491 -> 90,798 ms</c>, while moving the render by
        ///     <c>meanAbsLumaDelta 3.450 -> 3.437</c> (-0.4%) and hard pairs by -2.4%. A wider blur is not the
        ///     lever for the visible hardness.
        /// </remarks>
        private bool SoftenUpscaledMap(in NaturalSurfacePaintArgs args)
        {
            if (_softBeforeUpscaleOnly ||
                !_softenAlphamapEdges || _skipAlphamapSoften ||
                _effectivePostSoftRadius <= 0 || _effectivePostSoftStrength <= 0.001f)
                return false;

            AlphamapSoftBlendUtility.SoftenNaturalEdgesPasses(
                new AlphamapSoftBlendUtility.SoftenNaturalEdgesArgs(
                    args.Map,
                    RentAlphamapSoftScratchThreadAware(args.Width, args.Height, args.Layers),
                    args.Width,
                    args.Height,
                    args.Layers,
                    _effectivePostSoftRadius,
                    _effectivePostSoftStrength),
                Mathf.Max(1, _effectivePostSoftPasses));
            return true;
        }
    }
}
