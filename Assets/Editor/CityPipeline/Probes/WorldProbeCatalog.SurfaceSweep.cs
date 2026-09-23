#if UNITY_EDITOR
// WorldProbeCatalog.SurfaceSweep.cs
// The correlation sweep: render several tiles with the fixed rig, and for each one report the rendered
// REGION-BOUNDARY WIDTH in metres next to the ALPHA COMPETITION in that same framed region.
//
// WHY: every phase so far changed one thing and moved a whole-frame variance number that could not be tied
// back to the artifact. This is the measurement that can settle the question instead. If tiles whose alpha
// carries two or more same-family layers at partial weight show NARROWER rendered boundaries than tiles
// where it does not, the mush is implicated and worth attacking. If the two do not track, the mechanism is
// somewhere else entirely and every candidate on the list is guesswork.
//
// It also answers a simpler question that has been outstanding since P0: is the fixed rig's subject
// (Terrain_7_3) even representative? The sweep reports each tile's own competition and its own layer
// presence, so a tile with no grass at all cannot be mistaken for evidence about grass.
//
// Renders are read-only and bounded: one camera, one RenderTexture, one tile at a time, destroyed in a
// finally block.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string SurfaceSweepProbe = "surface-sweep";

        /// <summary>Tiles rendered by one sweep. Bounded: each render is ~15 ms plus readback.</summary>
        private const int SweepTileCount = 12;

        /// <summary>
        ///     Stride coprime with any plausible row length, so the walk cuts ACROSS rows.
        ///     <para>
        ///     <c>SortedTiles</c> is ordered by x then z, so the list is row-major. The shared
        ///     <c>StrideSelect</c> uses a stride of count/max, which for 144 tiles and 12 samples is exactly
        ///     12 - the row length - so the first sweep sampled <c>Terrain_0_0, 1_0, 2_0 ... 11_0</c>: the
        ///     map's southern EDGE row and nothing else. That is a biased sample of a world whose interior is
        ///     the subject (edge tiles are ocean, coast and sand). A stride sharing no factor with 12 walks
        ///     the diagonal instead.
        ///     </para>
        /// </summary>
        private const int SweepStride = 13;

        /// <summary>
        ///     Tiles that MUST be in every sweep, ahead of the diagonal sample.
        ///     <para>
        ///     The first four are the reported camera region: the scene camera sits on <c>Terrain_0_6</c> at
        ///     world (956.6, 6993.1), so that tile and its three neighbours are where the artefact actually
        ///     is. A diagonal sample over 144 tiles would usually MISS the one tile the report is about, which
        ///     is how a sweep can look healthy while the region under investigation is not measured at all.
        ///     </para>
        ///     <para>
        ///     <c>Terrain_7_3</c> is pinned because it is the tile every earlier recorded number was taken
        ///     on; dropping it would silently break comparability with the whole history of this lane.
        ///     </para>
        ///     <para>
        ///     Tiles that are not loaded are skipped, so a partial grid still sweeps.
        ///     </para>
        /// </summary>
        private static readonly string[] SurfaceSweepPinnedTiles =
        {
            "Terrain_0_6", "Terrain_1_6", "Terrain_0_7", "Terrain_1_7", "Terrain_7_3"
        };

        /// <summary>
        ///     Puts the pinned tiles first, then fills the rest of the budget from the diagonal sample.
        ///     Order is deterministic: pinned in declared order, then the sweep's own order.
        /// </summary>
        private static List<BlendTile> PinNamedTiles(
            List<BlendTile> selected, List<BlendTile> ordered, string[] pinned, int max)
        {
            if (pinned == null || pinned.Length == 0)
                return selected;

            var result = new List<BlendTile>(max);
            var seen = new HashSet<Terrain>();

            for (var p = 0; p < pinned.Length && result.Count < max; p++)
            {
                for (var i = 0; i < ordered.Count; i++)
                {
                    if (ordered[i].Terrain == null || ordered[i].Terrain.name != pinned[p])
                        continue;
                    if (seen.Add(ordered[i].Terrain))
                        result.Add(ordered[i]);
                    break;
                }
            }

            for (var i = 0; i < selected.Count && result.Count < max; i++)
            {
                if (selected[i].Terrain == null || !seen.Add(selected[i].Terrain))
                    continue;
                result.Add(selected[i]);
            }

            return result;
        }

        private static List<BlendTile> SweepSelect(List<BlendTile> ordered, int max)
        {
            if (ordered.Count <= max)
                return ordered;

            var selected = new List<BlendTile>(max);
            var seen = new HashSet<int>();
            for (var i = 0; selected.Count < max && i < ordered.Count * 4; i += SweepStride)
            {
                var index = i % ordered.Count;
                if (!seen.Add(index))
                    continue;
                selected.Add(ordered[index]);
            }

            // A short list can exhaust the diagonal; top up with the even stride so the count is never cut.
            for (var i = 0; selected.Count < max && i < ordered.Count; i += SweepStride)
            {
                if (!seen.Add(i))
                    continue;
                selected.Add(ordered[i]);
            }

            return selected;
        }

        private static EditorJobResult RunSurfaceSweep(int sampleBudget)
        {
            _ = sampleBudget;
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return EditorJobResult.Failure("no active terrain; build the world first");

            var ordered = SortedTiles(terrains);
            if (ordered.Count == 0)
                return EditorJobResult.Failure("no terrain with TerrainData");

            var selected = SweepSelect(ordered, SweepTileCount);
            selected = PinNamedTiles(selected, ordered, SurfaceSweepPinnedTiles, SweepTileCount);
            var builder = new StringBuilder();
            builder.AppendLine("=== surface sweep (fixed rig, per tile) ===");
            builder.AppendLine("tiles=" + selected.Count + "/" + ordered.Count +
                               " rig=" + RenderWidth + "x" + RenderHeight +
                               " span=" + RenderSpanMeters.ToString("F0", CultureInfo.InvariantCulture) + "m");
            builder.AppendLine();
            builder.AppendLine("tile            luma  hard%  bounds  meanWid  narrow%  step  | alpha: partial sameFam 2+fam%");
            builder.AppendLine("------------------------------------------------------------------------------------------------");

            var failures = 0;
            var rows = new List<string>(selected.Count);
            for (var i = 0; i < selected.Count; i++)
            {
                var terrain = selected[i].Terrain;
                if (!TryRenderTile(terrain, out var frame, out var error))
                {
                    failures++;
                    rows.Add(terrain.name.PadRight(14) + " RENDER FAILED: " + error);
                    continue;
                }

                try
                {
                    var luma = SurfaceRenderMetrics.Analyse(frame.Luma);
                    SurfaceRenderMetrics.AccumulateDeltas(
                        frame.Luma, frame.Width, frame.Height,
                        out _, out var hard, out _);
                    luma = new LumaStats(
                        luma.Mean, luma.StdDev, 0d, hard, 0d, luma.Pale140, luma.Pale170);

                    var boundaries = SurfaceRenderMetrics.AnalyseBoundaries(
                        frame.Luma, frame.Width, frame.Height, BoundaryScanStride);
                    var census = MeasureFrameCensus(terrain, out _);

                    rows.Add(SurfaceRenderMetrics.Row(
                        terrain.name, luma, boundaries, frame.MetresPerPixel,
                        census.MeanPartial, census.MeanSameFamily, census.ShareTwoPlus));
                }
                finally
                {
                    frame.Dispose();
                }
            }

            for (var i = 0; i < rows.Count; i++)
                builder.AppendLine(rows[i]);

            builder.AppendLine();
            builder.AppendLine("READ: sort the eye by meanWid. Tiles with a NARROW mean width next to a high");
            builder.AppendLine("sameFam/2+fam% are the correlation the same-family hypothesis predicts. If the");
            builder.AppendLine("narrow tiles are spread evenly across the alpha column, that hypothesis is dead and");
            builder.AppendLine("the cause is in the shader feature set rather than in the paint.");
            if (failures > 0)
                builder.AppendLine("NOTE: " + failures + " tile(s) failed to render; see their rows.");

            return EditorJobResult.Success(builder.ToString());
        }
    }
}
#endif
