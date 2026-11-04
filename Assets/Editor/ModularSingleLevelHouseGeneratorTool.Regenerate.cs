// Regeneration-in-place half of the modular building generator: rebuild each existing prefab at its own path
// so the .meta/GUID survives, then bake plans/chunks and refresh proxies once at the end. The pure name/path
// rules live in HouseRegenerateNaming (HouseRegenerateNaming.cs) so the offline house tests can link them without UnityEditor.

using System;

#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Interiors;
using Zombera.World.City;
using Zombera.World.City.Editor.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private const string RegenerateReportRelativePath = "artifacts/house-interior/regen/regenerate-report.txt";
        private const int MaxRegeneratePrefabs = 64;
        private const string DefaultRoomSettingsPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";
        private const string DefaultArchetypeLibraryPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset";
        private const string DefaultSkinTablePath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Skins/BuildingSkinTable.asset";
        private const string DefaultKitConfigPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset";
        private const string DefaultPropConfigPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/InteriorPropConfig.asset";

        /// <summary>True while a batch regenerates; per-house freshness would be one redundant pass per house.</summary>
        private static bool s_SuppressPostGenerateFreshness;

        private enum RegenerateOutcome { Ok, Failed, Unmatched }

        /// <summary>Plan/chunks first, then the proxy built from that plan (in place when it exists).</summary>
        internal static void RunPostGenerateFreshness(GeneratorSettings settings)
        {
            if (s_SuppressPostGenerateFreshness)
                return;

            Debug.Log("[Modular Building] " + HousePlanBaker.EnsureFresh());
            if (settings != null && settings.GenerateProxyPrefab)
                Debug.Log("[Modular Building] " + BuildingProxyBaker.EnsureProxiesFresh());
        }

        /// <summary>Pins generation to the caller's existing path, refusing a mismatched category/WxD folder.</summary>
        private static bool TryApplyOverwritePath(
            GenerationContext context, string categoryOutputFolder, out string error)
        {
            var overwrite = NormalizePath(context.Settings.OverwritePrefabPath);
            if (string.IsNullOrWhiteSpace(overwrite) ||
                !overwrite.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                error = "OverwritePrefabPath must be a .prefab path. Received: '" +
                        context.Settings.OverwritePrefabPath + "'";
                return false;
            }

            var lastSlash = overwrite.LastIndexOf('/');
            var actualFolder = lastSlash > 0
                ? overwrite.Substring(0, lastSlash).TrimEnd('/')
                : string.Empty;
            var expectedFolder = NormalizePath(categoryOutputFolder).TrimEnd('/');
            if (!string.Equals(actualFolder, expectedFolder, StringComparison.OrdinalIgnoreCase))
            {
                error = "OverwritePrefabPath folder '" + actualFolder + "' does not match resolved '" +
                        expectedFolder + "'.";
                return false;
            }

            context.AssetFileName = Path.GetFileNameWithoutExtension(overwrite);
            context.AssetPath = overwrite;
            error = null;
            return true;
        }

        /// <summary>Rebuilds one existing prefab at its own path. Returns a one-line result or an unmatched reason.</summary>
        public static string RegenerateInPlace(string existingPrefabPath, GeneratorSettings baseSettings) =>
            RegenerateInPlaceCore(existingPrefabPath, baseSettings, false);

        /// <summary>
        ///     Explicit "new layout" path: rebuilds the prefab but ignores its recorded seed and rolls a fresh
        ///     time seed. The recorded non-seed settings are still replayed, so only the layout changes.
        /// </summary>
        public static string RegenerateInPlaceNewLayout(string existingPrefabPath, GeneratorSettings baseSettings) =>
            RegenerateInPlaceCore(existingPrefabPath, baseSettings, true);

        private static string RegenerateInPlaceCore(
            string existingPrefabPath, GeneratorSettings baseSettings, bool newLayout)
        {
            if (string.IsNullOrWhiteSpace(existingPrefabPath))
                return "unmatched: empty prefab path";

            var houseName = Path.GetFileNameWithoutExtension(existingPrefabPath);
            if (!TryRequirePinTable(out var pins, out var pinError))
                return "REFUSED: " + pinError;
            if (!pins.TryGet(houseName, out _))
                return "REFUSED: pin table lacks " + houseName;

            if (baseSettings == null)
                baseSettings = CreateRegenerationSettings(false);
            if (!TryResolveExistingHouse(existingPrefabPath, baseSettings, out var house, out var reason))
                return "unmatched: " + reason;

            var normalizedPath = NormalizePath(existingPrefabPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(normalizedPath);
            TryReadGenerationRecord(prefab, out var record);

            var seed = ApplyRegenerationSettings(baseSettings, existingPrefabPath, house);
            if (record != null)
                ApplyRecordedSettings(baseSettings, record);
            ApplySeedDecision(baseSettings, record != null, record,
                newLayout ? HouseSeedMode.NewLayout : HouseSeedMode.ReuseRecorded, normalizedPath);

            if (Generate(baseSettings) == null)
                return "failed: generation returned null for " + normalizedPath;

            return "regenerated " + normalizedPath
                   + " template=" + house.Template.DisplayName
                   + " floors=" + house.Floors + " (" + house.FloorSource + ") seed=" + seed;
        }

        /// <summary>Rebuilds every prefab under <see cref="DefaultOutputFolder" />, then runs freshness once.</summary>
        public static string RegenerateAllInPlace() => RunRegeneration(false);

        /// <summary>Resolves every house without generating or saving; writes the same report with result=dry-run.</summary>
        public static string DryRunRegenerateAllInPlace() => RunRegeneration(true);

        /// <summary>Queues <see cref="RegenerateAllInPlace" />; the job fails when any line failed or was unmatched.</summary>
        public static string QueueRegenerateAllInPlace() =>
            EditorJobQueue.TryBegin("house regenerate in place", RunQueuedRegenerate, out var error)
                ? "QUEUED -> " + RegenerateReportRelativePath
                : "REFUSED: " + error;

        private static EditorJobResult RunQueuedRegenerate()
        {
            var summary = RegenerateAllInPlace();
            if (summary.StartsWith("REFUSED", StringComparison.Ordinal))
                return EditorJobResult.Failure(summary, summary);
            // R1: the job verdict names the exact house whose failure stopped the batch.
            if (TryReadMarker(summary, "stopped=", out var stoppedAt))
                return EditorJobResult.Failure("STOPPED at " + stoppedAt, summary);
            if (!TryReadCount(summary, "failed=", out var failed) ||
                !TryReadCount(summary, "unmatched=", out var unmatched))
                return EditorJobResult.Failure("house regenerate in place: " + summary, summary);
            if (failed > 0 || unmatched > 0)
                return EditorJobResult.Failure(
                    "house regenerate in place: failed=" + failed + " unmatched=" + unmatched, summary);
            return EditorJobResult.Success(summary);
        }

        private static string RunRegeneration(bool dryRun)
        {
            BeginPropBlockerBatch();
            var paths = BuildingProxyBaker.CollectSourcePrefabPaths(DefaultOutputFolder);
            if (paths.Count > MaxRegeneratePrefabs)
                return "REFUSED: " + paths.Count + " prefabs exceed the budget of " + MaxRegeneratePrefabs + ".";

            // P4 hard gate: a missing or partial table means regenerate cannot promise the door side
            // or footprint a saved home was placed against, so it must refuse before touching a prefab.
            if (!TryRequirePinTable(out var pins, out var pinError))
                return "REFUSED: " + pinError;
            var expectedNames = new List<string>(paths.Count);
            for (var i = 0; i < paths.Count; i++)
                expectedNames.Add(Path.GetFileNameWithoutExtension(paths[i]));
            if (!HousePlacementPinTable.TryValidateForRegenerate(pins, expectedNames, out var gateError))
                return "REFUSED: " + gateError;

            var settings = CreateRegenerationSettings(!dryRun);
            var report = new StringBuilder(2048);
            int ok = 0, failed = 0, unmatched = 0;
            var overwritten = new List<string>();
            string stoppedAt = null;

            if (!dryRun)
                s_SuppressPostGenerateFreshness = true;
            try
            {
                for (var i = 0; i < paths.Count; i++)
                {
                    var normalized = NormalizePath(paths[i]);
                    var line = ProcessOneHouse(paths[i], settings, dryRun, out var outcome);
                    report.AppendLine(line);
                    if (outcome == RegenerateOutcome.Ok)
                    {
                        ok++;
                        if (!dryRun) overwritten.Add(normalized);
                    }
                    else
                    {
                        if (outcome == RegenerateOutcome.Unmatched) unmatched++;
                        else failed++;
                        // A failed house was written by Generate before its checks ran; an unmatched one
                        // never reached Generate. Both are listed when the batch stops here.
                        if (!dryRun) overwritten.Add(normalized);
                    }

                    if (HouseRegenerationPolicy.ShouldStopBatch(dryRun, outcome == RegenerateOutcome.Ok))
                    {
                        stoppedAt = normalized;
                        break;
                    }
                }
            }
            finally
            {
                s_SuppressPostGenerateFreshness = false;
            }

            if (!dryRun)
            {
                // R1: a stopped batch must not run freshness over the mixed set it left behind.
                if (stoppedAt == null)
                {
                    report.AppendLine(RefreshFreshnessOnce());
                }
                else
                {
                    report.AppendLine("overwritten=" + (overwritten.Count == 0
                        ? "(none)"
                        : string.Join(",", overwritten)));
                    report.AppendLine("STOPPED at " + stoppedAt);
                }
            }

            report.AppendLine(FormatRegenerateTotals(paths.Count, ok, failed, unmatched));

            var wrote = TryWriteRegenerateReport(report);
            var summary = FormatRegenerateSummary(dryRun, paths.Count, ok, failed, unmatched, wrote);
            return stoppedAt == null ? summary : summary + " stopped=" + stoppedAt;
        }

        private static string ProcessOneHouse(
            string path, GeneratorSettings settings, bool dryRun, out RegenerateOutcome outcome)
        {
            var normalized = NormalizePath(path);
            var guidBefore = AssetDatabase.AssetPathToGUID(normalized);
            var seed = HouseRegenerationPolicy.SeedFor(normalized);

            if (!TryResolveExistingHouse(normalized, settings, out var house, out var reason))
            {
                outcome = RegenerateOutcome.Unmatched;
                return FormatReportLine(normalized, guidBefore, guidBefore, "-", 0, seed,
                    "unmatched: " + reason);
            }

            if (dryRun)
            {
                outcome = RegenerateOutcome.Ok;
                return FormatReportLine(normalized, guidBefore, guidBefore,
                    house.Template.DisplayName, house.Floors, seed, "dry-run");
            }

            seed = ApplyRegenerationSettings(settings, normalized, house);
            var generated = Generate(settings);
            var guidAfter = AssetDatabase.AssetPathToGUID(normalized);
            return ClassifyGenerated(normalized, guidBefore, guidAfter, house, generated, seed, out outcome);
        }

        private static string RefreshFreshnessOnce()
        {
            var plans = HousePlanBaker.EnsureFresh();
            var proxies = BuildingProxyBaker.EnsureProxiesFresh();
            Debug.Log("[Modular Building] " + plans);
            Debug.Log("[Modular Building] " + proxies);
            return "freshness plans=\"" + plans + "\" proxies=\"" + proxies + "\"";
        }

        /// <summary>Applies one house's identity and pins a stable seed; returns the seed written to the report.</summary>
        private static int ApplyRegenerationSettings(
            GeneratorSettings settings, string path, ResolvedHouse house)
        {
            settings.BuildingCategoryOverride = house.Category;
            settings.SelectedTemplateIndex = house.TemplateIndex;
            settings.UseManualGeneration = true;
            settings.FloorCount = house.Floors;
            settings.FixedWidthCells = house.Width;
            settings.FixedDepthCells = house.Depth;
            settings.OverwritePrefabPath = NormalizePath(path);
            settings.SkyscraperMode = ShouldUseSkyscraperMode(house);
            settings.SkipRoofAndCeiling = false;
            settings.UseFixedRandomSeed = true;
            settings.RandomSeed = HouseRegenerationPolicy.SeedFor(settings.OverwritePrefabPath);
            settings.RequiredMainDoorYaw = ResolvePinnedDoorYaw(settings.OverwritePrefabPath);
            return settings.RandomSeed;
        }

        private static bool ShouldUseSkyscraperMode(ResolvedHouse house) =>
            house.Category == CityDistrictType.CityCore
            && (house.Floors >= 12
                || house.Template.DisplayName.IndexOf("skyscraper", StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool TryResolveExistingHouse(
            string existingPrefabPath, GeneratorSettings settings,
            out ResolvedHouse house, out string reason)
        {
            house = default;
            if (!TryParseHouseLocation(existingPrefabPath, out var category, out var width, out var depth,
                    out var fileStem, out reason))
                return false;

            var path = NormalizePath(existingPrefabPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                reason = "prefab not found: " + path;
                return false;
            }

            if (!TryFindTemplate(settings, category, width, depth, fileStem,
                    out var template, out var templateIndex, out reason))
                return false;

            var floors = ResolveExistingFloorCount(prefab, template, out var floorSource);
            if (floors <= 0)
            {
                reason = "no floor count (no HouseIdentity plan, no Floors group, no template floor count)";
                return false;
            }

            house = new ResolvedHouse
            {
                Category = category,
                Template = template,
                TemplateIndex = templateIndex,
                Width = width,
                Depth = depth,
                Floors = Mathf.Clamp(floors, 1, MaxFloors),
                FloorSource = floorSource,
            };
            reason = null;
            return true;
        }

        private static bool TryParseHouseLocation(
            string path, out CityDistrictType category, out int width, out int depth,
            out string fileStem, out string reason)
        {
            category = default;
            width = 0;
            depth = 0;
            fileStem = null;

            var normalized = NormalizePath(path);
            if (!normalized.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                reason = "not a .prefab path: " + normalized;
                return false;
            }

            var fileSlash = normalized.LastIndexOf('/');
            if (fileSlash <= 0)
            {
                reason = "path has no folder: " + normalized;
                return false;
            }

            fileStem = Path.GetFileNameWithoutExtension(normalized);
            var sizeSlash = normalized.LastIndexOf('/', fileSlash - 1);
            if (sizeSlash <= 0)
            {
                reason = "path has no <Category>/<W>x<D> folder: " + normalized;
                return false;
            }

            var sizeFolder = normalized.Substring(sizeSlash + 1, fileSlash - sizeSlash - 1);
            if (!HouseRegenerateNaming.TryParseSizeFolder(sizeFolder, out width, out depth))
            {
                reason = "size folder is not WxD: '" + sizeFolder + "'";
                return false;
            }

            var categorySlash = normalized.LastIndexOf('/', sizeSlash - 1);
            var categoryFolder = categorySlash >= 0
                ? normalized.Substring(categorySlash + 1, sizeSlash - categorySlash - 1)
                : normalized.Substring(0, sizeSlash);
            if (!TryParseCategory(categoryFolder, out category))
            {
                reason = "category folder is not a CityDistrictType: '" + categoryFolder + "'";
                return false;
            }

            reason = null;
            return true;
        }

        private static bool TryParseCategory(string folderName, out CityDistrictType category)
        {
            category = default;
            if (string.IsNullOrWhiteSpace(folderName)) return false;
            if (!Enum.TryParse(folderName, true, out CityDistrictType parsed)) return false;
            if (!Enum.IsDefined(typeof(CityDistrictType), parsed)) return false;
            category = parsed;
            return true;
        }

        private static bool TryFindTemplate(
            GeneratorSettings settings, CityDistrictType category, int width, int depth, string fileStem,
            out ResidentialHouseTemplate template, out int templateIndex, out string reason)
        {
            template = null;
            templateIndex = -1;

            var library = settings != null ? settings.ArchetypeLibrary : null;
            if (library == null)
            {
                reason = "no ArchetypeLibrary assigned to the generator settings";
                return false;
            }

            var templates = library.GetTemplatesForLotType(category);
            if (templates == null || templates.Length == 0)
            {
                reason = "ArchetypeLibrary has no " + category + " templates";
                return false;
            }

            for (var i = 0; i < templates.Length; i++)
            {
                var candidate = templates[i];
                if (candidate == null) continue;

                var baseName = ModularBuildingCategoryResolver.FormatTemplatePrefabBaseName(
                    category, candidate.DisplayName, width, depth);
                if (!HouseRegenerateNaming.TemplateBaseNameMatches(baseName, fileStem)) continue;

                if (template != null)
                {
                    reason = "ambiguous template match for '" + fileStem + "' (" +
                             template.DisplayName + " / " + candidate.DisplayName + ")";
                    template = null;
                    templateIndex = -1;
                    return false;
                }

                template = candidate;
                templateIndex = i;
            }

            if (template == null)
            {
                reason = "no template matches '" + fileStem + "' (" + category + " " + width + "x" + depth + ")";
                return false;
            }

            reason = null;
            return true;
        }

        private static int ResolveExistingFloorCount(
            GameObject prefab, ResidentialHouseTemplate template, out string source)
        {
            var identity = prefab.GetComponent<HouseIdentity>();
            var planAsset = identity != null ? identity.Plan : null;
            if (planAsset != null && planAsset.Plan != null && planAsset.Plan.storeyCount > 0)
            {
                source = "HouseIdentity plan storeyCount";
                return planAsset.Plan.storeyCount;
            }

            var floorsRoot = prefab.transform.Find("Floors");
            if (floorsRoot != null && floorsRoot.childCount > 0)
            {
                source = "Floors group child count";
                return floorsRoot.childCount;
            }

            if (template != null && template.PreferredFloorCount > 0)
            {
                source = "template PreferredFloorCount";
                return template.PreferredFloorCount;
            }

            source = "none";
            return 0;
        }

        private static GeneratorSettings CreateRegenerationSettings(bool allowCreate)
        {
            var settings = new GeneratorSettings
            {
                KitConfig = ModularSingleLevelHouseGeneratorWindow.LoadDefault<BuildingKitConfig>(DefaultKitConfigPath),
                RoomSettings = ModularSingleLevelHouseGeneratorWindow.LoadDefault<RoomSettings>(DefaultRoomSettingsPath),
                ArchetypeLibrary = ModularSingleLevelHouseGeneratorWindow.LoadDefault<BuildingArchetypeLibrary>(
                    DefaultArchetypeLibraryPath),
                SkinTable = ModularSingleLevelHouseGeneratorWindow.LoadDefault<BuildingSkinTable>(DefaultSkinTablePath),
            };

            if (settings.KitConfig == null && allowCreate)
                settings.KitConfig = ModularSingleLevelHouseGeneratorWindow.FindOrCreateKitConfig();

            var propConfig = ModularSingleLevelHouseGeneratorWindow.LoadDefault<InteriorPropConfig>(DefaultPropConfigPath);
            if (propConfig != null && settings.RoomSettings != null && settings.RoomSettings.PropConfig == null)
                settings.RoomSettings.PropConfig = propConfig;

            return settings;
        }

        private static bool TryReadCount(string summary, string marker, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(summary)) return false;
            var start = summary.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) return false;
            start += marker.Length;
            var end = start;
            while (end < summary.Length && char.IsDigit(summary[end])) end++;
            return end > start && int.TryParse(summary.Substring(start, end - start), out value);
        }

        private static bool TryReadMarker(string summary, string marker, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(summary)) return false;
            var start = summary.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) return false;
            start += marker.Length;
            var end = start;
            while (end < summary.Length && !char.IsWhiteSpace(summary[end])) end++;
            if (end <= start) return false;
            value = summary.Substring(start, end - start);
            return true;
        }

        private static bool TryWriteRegenerateReport(StringBuilder report)
        {
            try
            {
                var parent = Directory.GetParent(Application.dataPath);
                var root = parent != null ? parent.FullName : Application.dataPath;
                var path = Path.Combine(root, RegenerateReportRelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, report.ToString(), new UTF8Encoding(false));
                Debug.Log("[Modular Building] regenerate report -> " + RegenerateReportRelativePath);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Modular Building] could not write the regenerate report: " + exception.Message);
                return false;
            }
        }

        private static string NormalizePath(string path) =>
            string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/').Trim();

        private sealed class ResolvedHouse
        {
            internal CityDistrictType Category;
            internal ResidentialHouseTemplate Template;
            internal int TemplateIndex;
            internal int Width;
            internal int Depth;
            internal int Floors;
            internal string FloorSource;
        }
    }
}
#endif
