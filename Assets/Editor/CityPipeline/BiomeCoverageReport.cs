// BiomeCoverageReport.cs
// Durable per-biome coverage report for the classified world. Dumps JSON + markdown to
// <projectRoot>/artifacts/biome-coverage/<label>/ so the result survives the domain reload that
// clears WorldBuilderService's in-memory artifacts.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static class BiomeCoverageReport
    {
        private const string HydrologyProfilePath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/HydrologyProfile.asset";

        internal static string RootDir => Path.Combine(ProjectRoot, "artifacts", "biome-coverage");

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        /// <summary>Analyses the live biome field and writes the report. Returns a status line.</summary>
        public static string Run(string label = null, float minVisiblePatchKm2 = BiomeCoverageAnalyzer.DefaultMinVisiblePatchKm2)
        {
            var biomes = TryGetLiveBiomes(out var landforms, out var seaLevel, out var reason);
            if (biomes == null)
                return "biome coverage unavailable: " + reason;

            var resolved = string.IsNullOrWhiteSpace(label) ? DefaultLabel() : label;
            var data = BiomeCoverageAnalyzer.Analyze(
                biomes, landforms, seaLevel, resolved, SceneManager.GetActiveScene().path, minVisiblePatchKm2);

            var dir = Write(data);
            return $"biome coverage label={resolved} biomes={data.biomeCount} missing={data.missingBiomes.Count} " +
                   $"fragmented={data.fragmentedBiomes.Count} report={Path.Combine(dir, "coverage.md")}";
        }

        public static string Write(BiomeCoverageData data)
        {
            var dir = Path.Combine(RootDir, data.label);
            Directory.CreateDirectory(dir);
            var encoding = new UTF8Encoding(false);
            File.WriteAllText(Path.Combine(dir, "coverage.json"), JsonUtility.ToJson(data, true), encoding);
            File.WriteAllText(Path.Combine(dir, "coverage.md"), RenderMarkdown(data), encoding);
            return dir;
        }

        // ---------------------------------------------------------------- live field lookup

        /// <summary>
        /// Live classified field for the open scene, plus the planning grid it belongs to. Shared with
        /// the coastline segmentation so both reports read the same field.
        /// </summary>
        internal static BiomeField TryGetLiveBiomes(out LandformField landforms, out float seaLevel, out string reason)
        {
            landforms = null;
            seaLevel = ResolveSeaLevel();
            reason = null;

            var services = UnityEngine.Object.FindObjectsByType<WorldBuilderService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (services == null || services.Length == 0)
            {
                reason = "no WorldBuilderService in the active scene";
                return null;
            }

            var artifacts = services[0].Artifacts;
            if (artifacts == null)
            {
                reason = "WorldBuilderService has no artifact bag";
                return null;
            }

            landforms = artifacts.Landforms;
            if (artifacts.Biomes == null)
            {
                reason = "biome field is null — run the WorldBuilder through ClassifyBiomesAndBuildability " +
                         "in this session (any domain reload clears it)";
                return null;
            }

            return artifacts.Biomes;
        }

        private static float ResolveSeaLevel()
        {
            var profile = AssetDatabase.LoadAssetAtPath<HydrologyProfile>(HydrologyProfilePath);
            return profile != null ? profile.SeaLevelWorldY : 0f;
        }

        private static string DefaultLabel() => "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");

        // ---------------------------------------------------------------- markdown

        internal static string RenderMarkdown(BiomeCoverageData data)
        {
            var builder = new StringBuilder();
            builder.AppendLine($"# Biome coverage — `{data.label}`");
            builder.AppendLine();
            builder.AppendLine($"- Scene: `{data.scenePath}`");
            builder.AppendLine($"- Generated (UTC): `{data.generatedUtc}`");
            builder.AppendLine($"- Grid: {data.gridWidth} x {data.gridHeight} cells @ {data.cellSizeMeters:0.##} m   " +
                               $"map {data.mapAreaKm2:0.0} km²");
            builder.AppendLine($"- Land: {data.landAreaKm2:0.0} km² ({data.landCells:N0} cells)   " +
                               $"Ocean: {data.oceanCells:N0}   Shore: {data.shoreCells:N0}");
            builder.AppendLine($"- Visible-patch floor: {data.minVisiblePatchKm2:0.###} km²");
            builder.AppendLine();
            AppendVerdict(builder, data);
            AppendTable(builder, data);
            AppendMap(builder, data);
            AppendWarnings(builder, data);
            return builder.ToString();
        }

        private static void AppendVerdict(StringBuilder builder, BiomeCoverageData data)
        {
            var present = data.biomeCount - data.missingBiomes.Count;
            builder.AppendLine($"## {present} / {data.biomeCount} biomes present");
            builder.AppendLine();
            if (data.missingBiomes.Count == 0)
                builder.AppendLine("Every biome in the field wins at least one cell.");
            else
                builder.AppendLine($"**Never dominant:** {string.Join(", ", data.missingBiomes)}");
            builder.AppendLine();
            if (data.fragmentedBiomes.Count > 0)
            {
                builder.AppendLine(
                    $"**Present but below the visible-patch floor:** {string.Join(", ", data.fragmentedBiomes)}");
                builder.AppendLine();
            }
        }

        private static void AppendTable(StringBuilder builder, BiomeCoverageData data)
        {
            builder.AppendLine("| Biome | Cells | km² | % map | Largest patch km² | Patch centre (X,Z) | T | Moisture | ElevNorm | Slope° | Status |");
            builder.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var entry in data.entries)
            {
                var centreX = (entry.patchMinWorldX + entry.patchMaxWorldX) * 0.5f;
                var centreZ = (entry.patchMinWorldZ + entry.patchMaxWorldZ) * 0.5f;
                builder.AppendLine(
                    $"| {entry.stableId} | {entry.dominantCells:N0} | {entry.dominantKm2:0.00} | {entry.mapShare * 100f:0.0}% " +
                    $"| {entry.largestPatchKm2:0.00} | {N(centreX)}, {N(centreZ)} " +
                    $"| {entry.tempMin:0.00}–{entry.tempMax:0.00} | {entry.moistureMin:0.00}–{entry.moistureMax:0.00} " +
                    $"| {entry.elevNormMin:0.00}–{entry.elevNormMax:0.00} | {entry.slopeMin:0.0}–{entry.slopeMax:0.0} " +
                    $"| {Status(entry)} |");
            }
            builder.AppendLine();
        }

        private static string Status(BiomeCoverageEntry entry)
        {
            if (entry.missing)
                return "**MISSING**";
            if (entry.fragmented)
                return "fragmented";
            return "ok";
        }

        private static void AppendMap(StringBuilder builder, BiomeCoverageData data)
        {
            if (string.IsNullOrEmpty(data.asciiMap))
                return;

            builder.AppendLine("## Dominant biome map");
            builder.AppendLine();
            builder.AppendLine("North (+Z) at the top. Rows are sampled at twice the column step to offset character aspect.");
            builder.AppendLine();
            builder.AppendLine("```");
            builder.AppendLine(data.asciiMap);
            builder.AppendLine("```");
            builder.AppendLine();
            builder.AppendLine("Legend: " + BuildLegend(data));
            builder.AppendLine();
        }

        private static string BuildLegend(BiomeCoverageData data)
        {
            var parts = new List<string>();
            foreach (var entry in data.entries)
                parts.Add($"{Glyph(entry.index)}={entry.stableId}");
            return string.Join("  ", parts);
        }

        private static string Glyph(int index) =>
            index >= 0 && index < BiomeCoverageAnalyzer.Glyphs.Length ? BiomeCoverageAnalyzer.Glyphs[index] : ".";

        private static void AppendWarnings(StringBuilder builder, BiomeCoverageData data)
        {
            if (data.warnings.Count == 0)
                return;
            builder.AppendLine("## Warnings");
            builder.AppendLine();
            foreach (var warning in data.warnings)
                builder.AppendLine($"- {warning}");
            builder.AppendLine();
        }

        private static string N(float value) => value.ToString("0", CultureInfo.InvariantCulture);
    }
}
