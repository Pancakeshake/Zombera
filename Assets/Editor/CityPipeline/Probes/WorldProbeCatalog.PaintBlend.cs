#if UNITY_EDITOR
// WorldProbeCatalog.PaintBlend.cs
// Measures the SHAPE of painted surface transitions, which is the one thing a render cannot tell you.
//
// WHY: "the terrain paint blends badly" is unfalsifiable from a screenshot - a hard edge, a 15 m ramp and
// a 31 m nearest-neighbour block all read as "hard" depending on camera distance, and the mechanisms that
// can produce a staircase live in different files (a point-sampled control map in the shader, a coarse
// paint grid, a soften running at the wrong resolution, a one-hot classification, and height blending
// collapsing a smooth alpha into a per-texel winner). This probe makes each one a number:
//
//   * pair 10-90% crossfade width, in texels and metres - the actual ramp width;
//   * intermediate texels per transition - 0 means a binary mask, NOT a gradient;
//   * how many layers, and how many of one FAMILY, hold simultaneous partial weight per texel - the
//     sparkle exposure, and the field height blending picks a winner from;
//   * which layers take over at boundaries, so the abrupt classification is named;
//   * the live painter's own mode/coarse-resolution/soften state, so the build that made the paint being
//     measured is identified rather than assumed;
//   * every control texture's real resolution, on the TerrainData and on the material the shader reads,
//     because a control map that is not the alphamap's size quantises the blend on its own.
//
// Budget unit is the alphamap ROW READ and the budget lives inside the read, per the WorldProbeCatalog rule.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string PaintBlendProbe = "paint-blend";

        /// <summary>
        ///     Rows read per tile. Deliberately small: a transition is a per-tile property, so BROAD coverage
        ///     across every tile beats deep coverage of a few. Stride-selecting 24 tiles once missed the city
        ///     entirely, which is exactly where a hard urban patch would live.
        /// </summary>
        private const int BlendRowsPerTerrain = 8;

        private const int BlendMaxTerrains = 144;

        /// <summary>A transition with this many intermediate texels or fewer is a hard cut.</summary>
        private const int HardCutTexelThreshold = 1;

        private static EditorJobResult RunPaintBlend(int sampleBudget)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return EditorJobResult.Failure("no active terrain; build the world first");

            var palette = AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePaletteAssetPath);
            var names = BiomeCoverageProductionRun.BuildSemanticNames(palette);

            var ordered = SortedTiles(terrains);
            var selected = StrideSelect(ordered, BlendMaxTerrains);
            var first = selected[0].Terrain.terrainData;
            if (first == null)
                return EditorJobResult.Failure("selected terrain has no TerrainData");

            var layers = first.alphamapLayers;
            var metresPerTexel = first.size.x / Mathf.Max(1, first.alphamapWidth);
            var scan = new BlendTransitionScan(layers, names);
            var cost = new ScanCost();
            ScanTiles(selected, layers, metresPerTexel, sampleBudget, scan, cost);

            var builder = new StringBuilder();
            AppendMode(builder);
            builder.AppendLine();
            AppendControlAudit(builder, terrains, selected);
            builder.AppendLine();
            builder.AppendLine("=== scan ===");
            builder.AppendLine("terrains=" + selected.Count + "/" + ordered.Count +
                               " rowsPerTerrain=" + BlendRowsPerTerrain +
                               " rowsRead=" + cost.Rows + "/" + sampleBudget +
                               (cost.Truncated ? " TRUNCATED" : string.Empty) +
                               " texelsScanned=" + scan.Texels +
                               " metresPerTexel=" + metresPerTexel.ToString("F3", CultureInfo.InvariantCulture));
            builder.AppendLine();
            AppendRamps(builder, scan, metresPerTexel);
            builder.AppendLine();
            AppendCensus(builder, scan);
            builder.AppendLine();
            AppendWriters(builder, scan, selected, layers);
            if (cost.Truncated)
            {
                builder.AppendLine();
                builder.AppendLine("NOTE: the sample budget ran out before every selected tile was read;");
                builder.AppendLine("raise the budget and re-run for a complete picture.");
            }

            return EditorJobResult.Success(builder.ToString());
        }

        // ---------------------------------------------------------------- tile selection

        private readonly struct BlendTile
        {
            public readonly Terrain Terrain;
            public readonly Vector3 Position;

            public BlendTile(Terrain terrain)
            {
                Terrain = terrain;
                Position = terrain != null ? terrain.transform.position : Vector3.zero;
            }
        }

        /// <summary>
        ///     Terrains in a deterministic order. <c>Terrain.activeTerrains</c> makes no ordering promise, and a
        ///     probe whose sample set moves between runs cannot be compared against itself - which is the only
        ///     thing this probe is for.
        /// </summary>
        private static List<BlendTile> SortedTiles(Terrain[] terrains)
        {
            var tiles = new List<BlendTile>(terrains.Length);
            for (var i = 0; i < terrains.Length; i++)
            {
                if (terrains[i] != null && terrains[i].terrainData != null)
                    tiles.Add(new BlendTile(terrains[i]));
            }

            tiles.Sort(static (a, b) =>
            {
                var byX = a.Position.x.CompareTo(b.Position.x);
                return byX != 0 ? byX : a.Position.z.CompareTo(b.Position.z);
            });
            return tiles;
        }

        /// <summary>Evenly spaced sample, so the selection spans the grid instead of one corner of it.</summary>
        private static List<BlendTile> StrideSelect(List<BlendTile> ordered, int max)
        {
            if (ordered.Count <= max)
                return ordered;

            var selected = new List<BlendTile>(max);
            var stride = ordered.Count / (float)max;
            for (var i = 0; i < max; i++)
                selected.Add(ordered[Mathf.Min(ordered.Count - 1, Mathf.FloorToInt(i * stride))]);
            return selected;
        }

        // ---------------------------------------------------------------- live painter state

        /// <summary>
        ///     Reports the painter's CURRENT configuration. <c>ConfigurePaintIteration</c> is the only writer of
        ///     these values and it runs once per paint stage, so what it holds now is what painted the world
        ///     that is loaded - the mode is READ, not inferred from the artwork.
        /// </summary>
        private static void AppendMode(StringBuilder builder)
        {
            builder.AppendLine("=== live painter configuration (what built the loaded world) ===");
            var painter = UnityEngine.Object.FindFirstObjectByType<WorldSurfacePainter>();
            if (painter == null)
            {
                builder.AppendLine("WorldSurfacePainter: NOT FOUND in the open scene, so the paint mode is unknown");
                builder.AppendLine("here. Read the last 'ConfigurePaintIteration mode=' line in the console or in");
                builder.AppendLine("artifacts/jobs/last-job.txt instead.");
                return;
            }

            builder.AppendLine("mode=" + painter.ConfiguredPaintMode +
                               " cellResolutionPaint=" + painter.UseCellResolutionPaint +
                               " coarseRes=" + painter.CoarsePaintResolution +
                               " fastSampling=" + painter.ConfiguredFastPaintSampling +
                               " texelStride=" + painter.PaintTexelStride +
                               " skipSoften=" + painter.SkipAlphamapSoften +
                               " coarseSoftRadius=" + painter.EffectiveCoarseSoftRadius +
                               " postSoftRadius=" + painter.EffectivePostSoftRadius);
            builder.AppendLine("=> coarse cells are " + CoarseCellMeters(painter.CoarsePaintResolution));
        }

        /// <summary>
        ///     The coarse grid is FIXED-RESOLUTION, so its cell size in metres - not its texel count - is what
        ///     decides how coarse a boundary's geometry can be.
        /// </summary>
        private static string CoarseCellMeters(int coarseResolution)
        {
            if (coarseResolution <= 0)
                return "n/a (coarse path not in use)";
            var terrains = Terrain.activeTerrains;
            var tile = terrains != null && terrains.Length > 0 && terrains[0] != null &&
                       terrains[0].terrainData != null
                ? terrains[0].terrainData.size.x
                : 1000f;
            return (tile / coarseResolution).ToString("F2", CultureInfo.InvariantCulture) +
                   "m (tile " + tile.ToString("F0", CultureInfo.InvariantCulture) + "m)";
        }

        // ---------------------------------------------------------------- control textures

        /// <summary>
        ///     Closes the "controls can differ in resolution" question with measurement instead of a comment.
        ///     The shader samples whichever texture the MATERIAL holds, so both sides are reported.
        /// </summary>
        private static void AppendControlAudit(
            StringBuilder builder, Terrain[] terrains, List<BlendTile> selected)
        {
            builder.AppendLine("=== control texture resolution ===");
            var alphamapShapes = new Dictionary<string, int>();
            var materialShapes = new Dictionary<string, int>();
            var resolutions = new Dictionary<int, int>();
            var layerCounts = new Dictionary<int, int>();
            var baseMapDistances = new Dictionary<string, int>();

            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null)
                    continue;

                var data = terrain.terrainData;
                Count(resolutions, data.alphamapResolution);
                Count(layerCounts, data.alphamapLayers);
                Count(baseMapDistances, terrain.basemapDistance.ToString("F0", CultureInfo.InvariantCulture));
                Count(alphamapShapes, DescribeShapes(data.alphamapTextures));

                var material = terrain.materialTemplate;
                Count(materialShapes, material == null ? "no materialTemplate" : DescribeMaterialControls(material));
            }

            builder.AppendLine("alphamapResolution: " + DescribeCounts(resolutions));
            builder.AppendLine("alphamapLayers: " + DescribeCounts(layerCounts));
            builder.AppendLine("basemapDistance: " + DescribeCounts(baseMapDistances));
            builder.AppendLine("TerrainData.alphamapTextures shapes: " + DescribeCounts(alphamapShapes));
            builder.AppendLine("material _Control0..7 shapes:       " + DescribeCounts(materialShapes));
            var distinct = materialShapes.Count;
            builder.AppendLine(distinct == 1
                ? "=> ONE control shape everywhere: the blend is NOT limited by control-map resolution."
                : "=> MORE THAN ONE control shape in use. A control smaller than the alphamap quantises the");
            if (distinct != 1)
                builder.AppendLine("   blend on its own, regardless of what the painter does.");
            builder.AppendLine("sample: " + DescribeTileControls(selected));
        }

        private static string DescribeMaterialControls(Material material)
        {
            var builder = new StringBuilder();
            for (var c = 0; c < 8; c++)
            {
                var texture = material.GetTexture("_Control" + c);
                if (c > 0)
                    builder.Append(',');
                builder.Append(texture == null ? "null" : texture.width + "x" + texture.height);
            }

            return builder.ToString();
        }

        private static string DescribeShapes(Texture2D[] controls)
        {
            if (controls == null || controls.Length == 0)
                return "none";
            var builder = new StringBuilder("n=" + controls.Length + ":");
            for (var i = 0; i < controls.Length; i++)
            {
                if (i > 0)
                    builder.Append(',');
                var texture = controls[i];
                builder.Append(texture == null ? "null" : texture.width + "x" + texture.height);
            }

            return builder.ToString();
        }

        private static string DescribeTileControls(List<BlendTile> selected)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < selected.Count && i < 4; i++)
            {
                var terrain = selected[i].Terrain;
                var data = terrain.terrainData;
                if (i > 0)
                    builder.Append(" | ");
                builder.Append(terrain.name + " alpha=" + data.alphamapWidth + "x" + data.alphamapHeight +
                               " tex=" + (data.alphamapTextures != null ? data.alphamapTextures.Length : 0));
            }

            return builder.ToString();
        }

        private static void Count<TKey>(Dictionary<TKey, int> counts, TKey key)
        {
            counts.TryGetValue(key, out var existing);
            counts[key] = existing + 1;
        }

        private static string DescribeCounts<TKey>(Dictionary<TKey, int> counts)
        {
            if (counts.Count == 0)
                return "none";
            var sorted = new List<KeyValuePair<TKey, int>>(counts);
            sorted.Sort(static (a, b) => b.Value.CompareTo(a.Value));
            var builder = new StringBuilder();
            for (var i = 0; i < sorted.Count; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(sorted[i].Key + " x" + sorted[i].Value);
                if (i >= 5)
                {
                    builder.Append(", ...");
                    break;
                }
            }

            return builder.ToString();
        }

        // ---------------------------------------------------------------- scan

        private sealed class ScanCost
        {
            public int Rows;
            public bool Truncated;
        }

        private static void ScanTiles(
            List<BlendTile> selected,
            int layers,
            float metresPerTexel,
            int sampleBudget,
            BlendTransitionScan scan,
            ScanCost cost)
        {
            var dominant = new int[1024];
            for (var t = 0; t < selected.Count; t++)
            {
                var data = selected[t].Terrain.terrainData;
                var width = data.alphamapWidth;
                var height = data.alphamapHeight;
                if (width <= 0 || height <= 0 || layers <= 0)
                    continue;
                if (dominant.Length < width)
                    dominant = new int[width];

                for (var row = 0; row < BlendRowsPerTerrain; row++)
                {
                    if (cost.Rows >= sampleBudget)
                    {
                        cost.Truncated = true;
                        return;
                    }

                    var y = Mathf.Clamp(row * height / BlendRowsPerTerrain, 0, height - 1);
                    var band = data.GetAlphamaps(0, y, width, 1);
                    cost.Rows++;
                    scan.AddRow(band, width, layers, metresPerTexel, dominant);
                }
            }
        }

        // ---------------------------------------------------------------- report sections

        private static void AppendRamps(StringBuilder builder, BlendTransitionScan scan, float metresPerTexel)
        {
            builder.AppendLine("=== transition shape (how the PAINT is graded) ===");
            builder.AppendLine("transitions=" + scan.Events +
                               " hardCuts(<= " + HardCutTexelThreshold + " intermediate texel)=" + scan.HardCuts +
                               " unresolvedWidth=" + scan.Unresolved +
                               " maxSingleTexelStep=" + scan.MaxStep.ToString("F2", CultureInfo.InvariantCulture));
            builder.AppendLine();
            builder.Append(scan.DescribeWidth1090());
            builder.AppendLine();
            builder.Append(scan.DescribeCrossfade());
            builder.AppendLine();
            builder.Append(scan.DescribeSteps());
            builder.AppendLine("READ: hardCuts>0 with ~100% steps means a binary mask - a paint-side problem.");
            builder.AppendLine("hardCuts=0 with small steps means the ALPHA IS ALREADY SMOOTH, and a hard-looking");
            builder.AppendLine("render is produced DOWNSTREAM of the alphamap, not by the painter.");
            builder.AppendLine("A width bucket at '160+ texels' is NOT a wide gradient: it means the pair never");
            builder.AppendLine("separates, i.e. two layers sit at comparable partial weight across the tile and the");
            builder.AppendLine("argmax flickers between them. That is the absence of a boundary, not a blend of one.");
        }

        /// <summary>
        ///     The per-texel layer census. This is the measure that decides which blend MODE is viable:
        ///     many same-family layers at partial weight cannot be mixed linearly without their speckle
        ///     showing (the documented 1.848% sparkle), and the same mush is what height blending collapses.
        /// </summary>
        private static void AppendCensus(StringBuilder builder, BlendTransitionScan scan)
        {
            builder.AppendLine("=== per-texel layer census (decides which blend mode is viable) ===");
            builder.Append(scan.DescribePartialLayers());
            builder.AppendLine();
            builder.Append(scan.DescribeSameFamily());
            builder.AppendLine();
            builder.Append(scan.DescribeDistinctFamilies());
            builder.AppendLine("READ: a peak at 4+ layers, or at 2+ of ONE family, means no blend mode is clean.");
            builder.AppendLine("Linear/Normalized mixes all of them (sparkle); HeightBlended picks one per texel");
            builder.AppendLine("(hard, mottled boundaries). The fix is to reduce simultaneous same-family weight.");
        }

        /// <summary>
        ///     Attributes the paint to a writer by SIGNATURE, and says so. The layer ranges are measured; the
        ///     inference from them is printed as a rule the reader can disagree with, because a probe that
        ///     asserts "the city painter did this" without proving it is worse than one that does not try.
        /// </summary>
        private static void AppendWriters(
            StringBuilder builder, BlendTransitionScan scan, List<BlendTile> selected, int layers)
        {
            builder.AppendLine("=== writer signature ===");
            builder.AppendLine("layers taking over at boundaries (most frequent first):");
            builder.Append(scan.TopIncoming());
            builder.AppendLine("most frequent handovers:");
            builder.Append(scan.TopPairs());
            builder.AppendLine("layer presence across scanned texels (share of texels above 0.05):");
            builder.Append(scan.DescribePresence(layers));

            var infraPresence = scan.InfraPresenceShare();
            builder.AppendLine();
            builder.AppendLine("infrastructure (" + WorldSurfacePalette.InfrastructureMinIndex + "-" +
                               WorldSurfacePalette.InfrastructureMaxIndex + "): presence=" +
                               (100f * infraPresence).ToString("F2", CultureInfo.InvariantCulture) + "%");
            builder.AppendLine(infraPresence > 0.001f
                ? "=> HARDSCAPE IS PAINTED. Layers 13-16 sit outside every soften range and every production"
                : "=> no hardscape paint in the sampled tiles, so an urban-looking patch is NOT alpha paint.");
            if (infraPresence > 0.001f)
                builder.AppendLine("   city call site passes blendMeters=0, so these edges are hard BY CONSTRUCTION.");
            builder.AppendLine();
            builder.AppendLine("inference rule: layers 13-16 present => CityLotTerrainPainter or RoadTerrainStamper.");
            builder.AppendLine("A hard cut into CliffDark(7) or WetRock(28) on a coastal tile =>");
            builder.AppendLine("CityPadSeawardSurfaceStamp, which stamps AFTER the natural soften. Else => natural painter.");
            builder.AppendLine("sampled tiles: " + TileLabels(selected));
        }

        private static string TileLabels(List<BlendTile> selected)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < selected.Count && i < 6; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(selected[i].Terrain.name + "@" +
                               selected[i].Position.x.ToString("F0", CultureInfo.InvariantCulture) + "," +
                               selected[i].Position.z.ToString("F0", CultureInfo.InvariantCulture));
            }

            if (selected.Count > 6)
                builder.Append(", ... (+" + (selected.Count - 6) + ")");
            return builder.ToString();
        }
    }
}
#endif
