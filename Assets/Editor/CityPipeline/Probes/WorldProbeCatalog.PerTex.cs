#if UNITY_EDITOR
// WorldProbeCatalog.PerTex.cs
// Dumps MicroSplat's PER-TEXTURE settings, which is where this project's blend quality actually lives.
//
// WHY: MicroSplat stores most of its look per texture, not per material - interpolation contrast (blend
// sharpness), tint, brightness, contrast, saturation, height offset/contrast, the noise and anti-tile
// strengths - in one 32x32 RGBA texture (_PerTexProps) bound to every terrain. The material's globals
// (_Contrast 0.4, _NoiseUVParams) are only the BASE an individual layer's value is added to, so reading
// the material alone tells you nothing about how any particular layer blends.
//
// This matters because the paint census measured four layers of ONE family sitting at partial weight in
// the typical texel. Whether those four mix acceptably or collapse into a mottled per-texel winner is
// decided by the values this probe prints - not by anything on the alpha side.
//
// READ FROM THE LIVE TERRAIN when one is loaded: the component's own propData / templateMaterial are what
// the shader is using, whereas an asset path is a guess that can silently point somewhere else.
//
// Values are printed RAW per attribute row, with the channel meanings MicroSplat documents. The row
// sampled for interpolation contrast is printed both raw (.a) and via the PerTexFloat accessor, because
// the package's row comment and its own enum disagree about which channel that is - and the SHADER reads
// .a of row 1, so the raw channel is the one that changes what you see.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using JBooth.MicroSplat;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string MicroSplatPerTexProbe = "microsplat-pertex";

        /// <summary>Attribute rows carrying anything that affects how a layer blends or how bright it reads.</summary>
        private static readonly int[] AuditRows = { 1, 2, 3, 4, 9, 10, 14, 19 };

        /// <summary>Documented meaning of each audited row, from MicroSplatPropData's own header comment.</summary>
        private static readonly string[] AuditRowLabels =
        {
            "1  Tint(rgb) + interpolation contrast(a)",
            "2  NormalStrength, Smoothness, AO, Metallic",
            "3  Brightness, Contrast, Porosity, Foam",
            "4  DetailNoiseStrength, DistanceNoiseStrength, DistanceResample, DisplacementMip",
            "9  TriplanarMode, TriplanarContrast, Stochastic, Saturation",
            "10 TextureClusterContrast, TextureClusterBoost, HeightOffset, HeightContrast",
            "14 AntiTileArray Normal/Detail/Distance, DisplaceShaping",
            "19 CurveWeight(r) - splat weight CURVE, see the warning below"
        };

        /// <summary>
        ///     The documented default for <c>ptCurveWeight</c>. The shader evaluates
        ///     <c>weights = lerp(smoothstep(0.5 - r, 0.5 + r, w), w, r * 2)</c>, so at 0.5 the lerp factor is
        ///     1.0 and the smoothstep is discarded - the weight passes through unchanged. Anything near 0
        ///     makes the lerp factor ~0 and the smoothstep window ~[0.5, 0.5], i.e. a BINARY THRESHOLD on
        ///     every splat weight, which discards a smooth alpha entirely.
        /// </summary>
        private const float NeutralCurveWeight = 0.5f;

        private static EditorJobResult RunMicroSplatPerTex(int sampleBudget)
        {
            _ = sampleBudget;
            var palette = AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePaletteAssetPath);
            var names = BiomeCoverageProductionRun.BuildSemanticNames(palette);

            if (!TryResolvePropData(palette, out var propData, out var source, out var material, out var terrainName))
            {
                return EditorJobResult.Failure(
                    "no MicroSplatPropData found: no live terrain with a MicroSplatTerrain component, and " +
                    "the palette/default propdata asset did not load");
            }

            var builder = new StringBuilder();
            builder.AppendLine("=== per-texture settings (raw attribute rows) ===");
            builder.AppendLine("propData=" + propData.name + "  resolvedFrom=" + source);
            builder.AppendLine("maxTextures=" + propData.maxTextures +
                               " attributeRows=" + MicroSplatPropData.sMaxAttributes +
                               " values=" + propData.values.Length);
            var propTex = propData.propTex;
            builder.AppendLine("propTex=" + (propTex == null
                ? "null (not yet generated)"
                : propTex.width + "x" + propTex.height + " " + propTex.format));
            builder.AppendLine("terrain=" + terrainName);
            AppendMaterialContext(builder, material);
            builder.AppendLine();

            var layers = Mathf.Min(32, Mathf.Max(1, propData.maxTextures));
            AppendLayerTable(builder, propData, names, layers);
            builder.AppendLine();
            AppendTextureMapping(builder, names, layers);
            builder.AppendLine();
            AppendTunedValues(builder, propData, names, layers);
            builder.AppendLine();
            AppendSummary(builder, propData, names, layers);

            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     The AUTHORITATIVE layer-to-texture mapping, read from the live TerrainData rather than from
        ///     asset filenames. The filenames cannot be trusted for this: there are 49
        ///     <c>microsplat_layer_*.terrainlayer</c> assets for 32 layers, and two of them claim the same
        ///     trailing index, so a name-derived map would silently pair a layer with the wrong albedo.
        ///     The asset path is printed so offline pixel statistics can be computed from the exact file the
        ///     shader samples (the textures themselves are not CPU-readable: isReadable = 0).
        /// </summary>
        private static void AppendTextureMapping(StringBuilder builder, string[] names, int layers)
        {
            builder.AppendLine("=== layer -> diffuse texture (from live TerrainData.terrainLayers) ===");
            var terrainLayers = ResolveLiveTerrainLayers();
            if (terrainLayers == null)
            {
                builder.AppendLine("no live TerrainData; cannot report the authoritative mapping.");
                return;
            }

            for (var layer = 0; layer < layers; layer++)
            {
                var semantic = LayerName(names, layer);
                if (layer >= terrainLayers.Length || terrainLayers[layer] == null)
                {
                    builder.AppendLine("  " + Pad(layer + ":" + semantic, 26) + " <no terrain layer at this index>");
                    continue;
                }

                var diffuse = terrainLayers[layer].diffuseTexture;
                if (diffuse == null)
                {
                    builder.AppendLine("  " + Pad(layer + ":" + semantic, 26) + " " +
                                       terrainLayers[layer].name + " -> <no diffuse texture>");
                    continue;
                }

                var path = AssetDatabase.GetAssetPath(diffuse);
                builder.AppendLine("  " + Pad(layer + ":" + semantic, 26) + " " + diffuse.name + "  " +
                                   path + "  " + diffuse.width + "x" + diffuse.height);
            }
        }

        private static TerrainLayer[] ResolveLiveTerrainLayers()
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null)
                return null;
            for (var i = 0; i < terrains.Length; i++)
            {
                if (terrains[i] != null && terrains[i].terrainData != null &&
                    terrains[i].terrainData.terrainLayers != null &&
                    terrains[i].terrainData.terrainLayers.Length > 0)
                    return terrains[i].terrainData.terrainLayers;
            }

            return null;
        }

        /// <summary>
        ///     Prefers the LIVE binding: a terrain's MicroSplatTerrain holds the propData and the material
        ///     instance the shader is actually sampling. The asset paths are only a fallback, because a path
        ///     that loads is not proof it is the one in use.
        /// </summary>
        private static bool TryResolvePropData(
            WorldSurfacePalette palette,
            out MicroSplatPropData propData,
            out string source,
            out Material material,
            out string terrainName)
        {
            propData = null;
            source = null;
            material = null;
            terrainName = "none loaded";

            var terrains = Terrain.activeTerrains;
            if (terrains != null)
            {
                for (var i = 0; i < terrains.Length; i++)
                {
                    var terrain = terrains[i];
                    if (terrain == null || terrain.terrainData == null)
                        continue;
                    var micro = terrain.GetComponent<MicroSplatTerrain>();
                    // propData is serialized as a bare UnityEngine.Object reference, so the cast is required
                    // rather than implied - and a wrong asset type here is exactly what a path lookup hides.
                    var resolved = micro != null ? micro.propData as MicroSplatPropData : null;
                    if (resolved == null)
                        continue;
                    propData = resolved;
                    material = terrain.materialTemplate != null ? terrain.materialTemplate : micro.templateMaterial;
                    terrainName = terrain.name;
                    source = "live terrain MicroSplatTerrain component";
                    return true;
                }
            }

            var fromPalette = palette != null ? palette.MicroSplatPropData as MicroSplatPropData : null;
            if (fromPalette != null)
            {
                propData = fromPalette;
                source = "WorldSurfacePalette.MicroSplatPropData (no live terrain)";
                return true;
            }

            return false;
        }

        private static void AppendMaterialContext(StringBuilder builder, Material material)
        {
            if (material == null)
            {
                builder.AppendLine("material: none (globals unknown - read them from a live terrain tile)");
                return;
            }

            builder.AppendLine("material=" + material.name);
            builder.AppendLine("== blend-relevant MATERIAL globals, and whether they are settable at all ==");
            builder.AppendLine("   a property absent from the compiled shader cannot be written: it is a leftover in");
            builder.AppendLine("   MicroSplat.mat, and the FEATURE must be enabled (keyword + regenerate) first.");
            AppendProperty(builder, material, "_Contrast", scalar: true);
            AppendProperty(builder, material, "_NoiseUVParams", scalar: false);
            AppendProperty(builder, material, "_TriplanarUVScale", scalar: false);
            AppendProperty(builder, material, "_HybridHeightBlendDistance", scalar: true);
            AppendProperty(builder, material, "_SplatFade", scalar: false);
            builder.AppendLine("=> per-tex interpolation contrast is ADDED to _Contrast and clamped to 0.0001..1 in");
            builder.AppendLine("   MicroSplat.shader's ComputeWeights call site.");
        }

        /// <summary>
        ///     <paramref name="scalar"/> must match the shader's declared type: <c>GetVector</c> on a
        ///     Float property returns all zeros, so reading <c>_Contrast</c> that way reports a confident
        ///     false 0 for a value that is actually 0.4.
        /// </summary>
        private static void AppendProperty(StringBuilder builder, Material material, string property, bool scalar)
        {
            if (!material.HasProperty(property))
            {
                builder.AppendLine("  " + Pad(property, 28) + " NOT DECLARED in the compiled shader");
                return;
            }

            if (scalar)
            {
                builder.AppendLine("  " + Pad(property, 28) + " = " +
                                   material.GetFloat(property).ToString("F3", CultureInfo.InvariantCulture));
                return;
            }

            var value = material.GetVector(property);
            builder.AppendLine("  " + Pad(property, 28) + " = (" +
                               value.x.ToString("F3", CultureInfo.InvariantCulture) + "," +
                               value.y.ToString("F3", CultureInfo.InvariantCulture) + "," +
                               value.z.ToString("F3", CultureInfo.InvariantCulture) + "," +
                               value.w.ToString("F3", CultureInfo.InvariantCulture) + ")");
        }

        /// <summary>
        ///     The compact table: one line per layer with only the knobs that decide blend character.
        ///     Deliberately not all 31 rows - a wall of numbers hides the handful that matter.
        /// </summary>
        private static void AppendLayerTable(
            StringBuilder builder, MicroSplatPropData propData, string[] names, int layers)
        {
            builder.AppendLine("layer | interpContrast(a of row1) | enumAccessor | tint(rgb) | " +
                               "bright/contrast/porosity/foam | saturation | heightOff/heightContrast");
            builder.AppendLine("NOTE: the two interpContrast columns deliberately disagree. MicroSplat's own row");
            builder.AppendLine("comment puts interpolation contrast in the ALPHA of row 1 and the shader reads");
            builder.AppendLine("ptContrasts0.a, while PerTexFloat.InterpolationContrast resolves to channel 1 of");
            builder.AppendLine("row 1. The .a column is the one that changes what renders; the enum column is what");
            builder.AppendLine("a SetValue call through the enum would write. Do not add them together.");
            for (var layer = 0; layer < layers; layer++)
            {
                var row1 = propData.GetValue(layer, 1);
                var row3 = propData.GetValue(layer, 3);
                var row9 = propData.GetValue(layer, 9);
                var row10 = propData.GetValue(layer, 10);
                builder.AppendLine(
                    Pad(layer + ":" + LayerName(names, layer), 26) + " " +
                    Pad(row1.a.ToString("F3", CultureInfo.InvariantCulture), 6) + " " +
                    Pad(InterpAccessor(propData, layer), 6) + " " +
                    Pad("(" + row1.r.ToString("F2", CultureInfo.InvariantCulture) + "," +
                        row1.g.ToString("F2", CultureInfo.InvariantCulture) + "," +
                        row1.b.ToString("F2", CultureInfo.InvariantCulture) + ")", 14) + " " +
                    Pad(row3.r.ToString("F2", CultureInfo.InvariantCulture) + "/" +
                        row3.g.ToString("F2", CultureInfo.InvariantCulture) + "/" +
                        row3.b.ToString("F2", CultureInfo.InvariantCulture) + "/" +
                        row3.a.ToString("F2", CultureInfo.InvariantCulture), 18) + " " +
                    Pad(row9.a.ToString("F2", CultureInfo.InvariantCulture), 6) + " " +
                    row10.b.ToString("F2", CultureInfo.InvariantCulture) + "/" +
                    row10.a.ToString("F2", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        ///     What the package's own accessor returns for the same knob. Printed next to the raw channel
        ///     because the two disagree on row 1, and a silent disagreement here would misdirect every
        ///     later tuning pass.
        /// </summary>
        private static string InterpAccessor(MicroSplatPropData propData, int layer)
        {
            var packed = (float)MicroSplatPropData.PerTexFloat.InterpolationContrast;
            var row = (int)(packed / 4f);
            var channel = Mathf.RoundToInt((packed / 4f - row) * 4f);
            var c = propData.GetValue(layer, row);
            return c[channel].ToString("F3", CultureInfo.InvariantCulture) + C(row, channel);
        }

        private static string C(int row, int channel) => "(r" + row + "c" + channel + ")";

        private static string LayerName(string[] names, int layer) =>
            names != null && layer < names.Length && !string.IsNullOrEmpty(names[layer])
                ? names[layer]
                : "layer" + layer;

        private static string Pad(string value, int width) =>
            value.Length >= width ? value : value.PadRight(width);

        /// <summary>
        ///     Every channel in the audited rows that is not exactly 0 or 1. Those two are the neutral
        ///     values MicroSplat ships for strengths and amounts, so anything between them is a deliberate
        ///     tuning choice - including 0.5, which is the shader's own neutral for interpolation contrast.
        /// </summary>
        private static void AppendTunedValues(
            StringBuilder builder, MicroSplatPropData propData, string[] names, int layers)
        {
            builder.AppendLine("=== tuned values (channels not exactly 0 or 1) ===");
            var tuned = 0;
            for (var layer = 0; layer < layers; layer++)
            {
                for (var r = 0; r < AuditRows.Length; r++)
                {
                    var row = AuditRows[r];
                    var c = propData.GetValue(layer, row);
                    var text = TunedChannels(c);
                    if (text == null)
                        continue;
                    tuned++;
                    builder.AppendLine("  " + Pad(layer + ":" + LayerName(names, layer), 26) +
                                       " row " + AuditRowLabels[r] + " => " + text);
                }
            }

            if (tuned == 0)
                builder.AppendLine("  (none - every audited channel is exactly 0 or 1, so no per-texture tuning)");
            else
                builder.AppendLine("total rows with tuning: " + tuned);
        }

        private static string TunedChannels(Color c)
        {
            const float Tolerance = 1e-3f;
            var builder = new StringBuilder();
            AppendChannel(builder, "r", c.r, Tolerance);
            AppendChannel(builder, "g", c.g, Tolerance);
            AppendChannel(builder, "b", c.b, Tolerance);
            AppendChannel(builder, "a", c.a, Tolerance);
            return builder.Length == 0 ? null : builder.ToString();
        }

        private static void AppendChannel(StringBuilder builder, string channel, float value, float tolerance)
        {
            if (value < tolerance || Mathf.Abs(value - 1f) < tolerance)
                return;
            if (builder.Length > 0)
                builder.Append(' ');
            builder.Append(channel + "=" + value.ToString("F3", CultureInfo.InvariantCulture));
        }

        /// <summary>
        ///     The summary that a later pass actually keys off: is the interpolation contrast uniform (so
        ///     every layer blends exactly as sharply as every other, which cannot express "soft natural,
        ///     crisp hardscape"), and are the colour knobs doing anything at all?
        /// </summary>
        private static void AppendSummary(
            StringBuilder builder, MicroSplatPropData propData, string[] names, int layers)
        {
            builder.AppendLine("=== summary ===");
            var contrastValues = new Dictionary<string, int>();
            var contrastTuned = 0;
            var grassSettingsIdentical = true;
            var firstGrassSignature = (string)null;
            for (var layer = 0; layer < layers; layer++)
            {
                var row1 = propData.GetValue(layer, 1);
                var key = row1.a.ToString("F3", CultureInfo.InvariantCulture);
                contrastValues.TryGetValue(key, out var existing);
                contrastValues[key] = existing + 1;
                if (Mathf.Abs(row1.a) > 1e-3f)
                    contrastTuned++;

                // Row 1 rgb is Tint, row 3 is Brightness/Contrast/Porosity/Foam, row 9.a is Saturation.
                // Brightness' neutral is 0 (it is a bias); Contrast and Saturation are MULTIPLIERS at 1.
                var signature = Describe(row1) + Describe(propData.GetValue(layer, 3)) +
                                propData.GetValue(layer, 9).a.ToString("F3", CultureInfo.InvariantCulture);
                if (layer == 0)
                    firstGrassSignature = signature;
                else if (IsGrassName(LayerName(names, layer)) && signature != firstGrassSignature)
                    grassSettingsIdentical = false;
            }

            builder.AppendLine("interpolationContrast (row1.a): " + DescribeCounts(contrastValues) +
                               "  -> tuned on " + contrastTuned + "/" + layers + " layers");
            builder.AppendLine("heightContrast (row10.a) values in use: " + DescribeHeightContrast(propData, layers));
            AppendCurveWeightWarning(builder, propData, layers);
            builder.AppendLine("grass-family layers share ONE set of Tint/colour/contrast values: " +
                               (grassSettingsIdentical ? "YES" : "NO"));
            builder.AppendLine();
            builder.AppendLine("READ: interpolationContrast 0.0 on every layer means the only blend sharpness in");
            builder.AppendLine("play is the material's _Contrast, applied identically to all of them - so 'soft");
            builder.AppendLine("natural ground, crisp hardscape' is AVAILABLE here and currently unused. A single");
            builder.AppendLine("layer with a large negative value clamps to ~0 and blends on a DIFFERENT rule from");
            builder.AppendLine("its neighbours: that is an anomaly, not a style.");
            builder.AppendLine("If the grass family shares identical settings, nothing in this data separates them -");
            builder.AppendLine("their difference is source albedo alone, which is what a 4-layer mix averages.");
        }

        private static string Describe(Color c) =>
            c.r.ToString("F3", CultureInfo.InvariantCulture) + "," +
            c.g.ToString("F3", CultureInfo.InvariantCulture) + "," +
            c.b.ToString("F3", CultureInfo.InvariantCulture) + "," +
            c.a.ToString("F3", CultureInfo.InvariantCulture) + "|";

        private static bool IsGrassName(string name) =>
            name.IndexOf("Grass", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Forest", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Jungle", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Meadow", System.StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        ///     The single highest-severity check in this audit. A curve weight near 0 turns the entire splat
        ///     into a per-pixel threshold at 0.5, which makes the paint irrelevant and produces hard,
        ///     mottled region boundaries that survive every paint-side and blend-mode fix - because they
        ///     discard the very information those fixes act on.
        /// </summary>
        private static void AppendCurveWeightWarning(StringBuilder builder, MicroSplatPropData propData, int layers)
        {
            var offending = 0;
            var min = 1f;
            for (var layer = 0; layer < layers; layer++)
            {
                var r = propData.GetValue(layer, 19).r;
                if (r < min) min = r;
                if (Mathf.Abs(r - NeutralCurveWeight) > 0.01f) offending++;
            }

            builder.AppendLine("ptCurveWeight (row19.r): min=" + min.ToString("F4", CultureInfo.InvariantCulture) +
                               " layersOffDefault=" + offending + "/" + layers);
            if (offending == 0)
            {
                builder.AppendLine("OK: every layer is at the neutral 0.500, so the splat weight passes through");
                builder.AppendLine("the curve stage unchanged.");
                return;
            }

            builder.AppendLine("*** WARNING: the splat weight CURVE is NOT neutral. ***");
            builder.AppendLine("At r~0 the shader computes smoothstep(0.5-r, 0.5+r, w) with a lerp factor of ~0,");
            builder.AppendLine("i.e. a BINARY THRESHOLD on every weight, per pixel. A smooth alpha is then discarded");
            builder.AppendLine("and a ~5% alpha variation flips the surface - producing hard, mottled, grid-quantised");
            builder.AppendLine("region boundaries that NO paint-side or blend-mode change can fix. Set row19.r = 0.5.");
        }

        private static string DescribeHeightContrast(MicroSplatPropData propData, int layers)
        {
            var counts = new Dictionary<string, int>();
            for (var layer = 0; layer < layers; layer++)
            {
                var key = propData.GetValue(layer, 10).a.ToString("F3", CultureInfo.InvariantCulture);
                counts.TryGetValue(key, out var existing);
                counts[key] = existing + 1;
            }

            return DescribeCounts(counts);
        }

        private static string DescribeCounts(Dictionary<string, int> counts)
        {
            if (counts.Count == 0)
                return "none";
            var sorted = new List<KeyValuePair<string, int>>(counts);
            sorted.Sort(static (a, b) => b.Value.CompareTo(a.Value));
            var builder = new StringBuilder();
            for (var i = 0; i < sorted.Count && i < 8; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(sorted[i].Key + " x" + sorted[i].Value);
            }

            return builder.ToString();
        }
    }
}
#endif
