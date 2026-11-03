// Seed record half of the modular house generator. Capture/restore lives here, away from Regenerate.cs, so the
// seed decision itself stays a pure static that the EditMode tests can exercise without generating a house.

using UnityEditor;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.City.Interiors;

namespace Zombera.Editor
{
    /// <summary>What a regeneration was asked to do with an existing record.</summary>
    internal enum HouseSeedMode
    {
        /// <summary>Reuse the recorded seed when there is one; leave the caller's settings alone when there is not.</summary>
        ReuseRecorded,

        /// <summary>Explicitly ask for a new layout: ignore the record and let the generator roll a time seed.</summary>
        NewLayout,
    }

    /// <summary>What the settings should do before <c>Generate</c> resolves its seed.</summary>
    internal enum HouseSeedAction
    {
        /// <summary>Force <c>UseFixedRandomSeed</c> with the recorded seed.</summary>
        ApplyRecorded,

        /// <summary>HEAD behaviour: do not touch the caller's seed settings.</summary>
        KeepCallerSettings,

        /// <summary>Clear <c>UseFixedRandomSeed</c> so the generator rolls a fresh time seed.</summary>
        ForceTimeSeed,
    }

    /// <summary>What the settings should do before <c>Generate</c> resolves its seed, and which seed to pin.</summary>
    internal readonly struct HouseSeedDecision
    {
        internal readonly HouseSeedAction Action;
        internal readonly int Seed;

        internal HouseSeedDecision(HouseSeedAction action, int seed)
        {
            Action = action;
            Seed = seed;
        }
    }

    /// <summary>Pure seed policy shared by regeneration and its tests.</summary>
    internal static class HouseSeedPolicy
    {
        internal static HouseSeedDecision Decide(bool hasRecord, int recordedSeed, HouseSeedMode mode)
        {
            if (mode == HouseSeedMode.NewLayout)
                return new HouseSeedDecision(HouseSeedAction.ForceTimeSeed, 0);

            return hasRecord
                ? new HouseSeedDecision(HouseSeedAction.ApplyRecorded, recordedSeed)
                : new HouseSeedDecision(HouseSeedAction.KeepCallerSettings, 0);
        }
    }

    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool s_NoSeedRecordLogged;

        /// <summary>Writes the actual seed and the settings that fed the plan onto the new prefab root.</summary>
        private static void StampGenerationRecord(GameObject root, GenerationContext context)
        {
            if (root == null || context == null)
                return;

            var marker = root.GetComponent<HouseGenerationRecordMarker>();
            if (marker == null)
                marker = root.AddComponent<HouseGenerationRecordMarker>();

            marker.Store(CaptureGenerationRecord(context));
        }

        /// <summary>Builds the record from the same normalized settings and resolved plan the build is using.</summary>
        private static HouseGenerationRecordMarker.Record CaptureGenerationRecord(GenerationContext context)
        {
            var settings = context.Settings;
            return new HouseGenerationRecordMarker.Record
            {
                GeneratorVersion = HouseGenerationRecordMarker.CurrentGeneratorVersion,
                Seed = context.RandomSeed,
                SeedWasFixed = settings.UseFixedRandomSeed,
                Category = (int)context.BuildingCategory,
                TemplateIndex = settings.SelectedTemplateIndex,
                TemplateName = context.ActiveTemplate != null ? context.ActiveTemplate.DisplayName : string.Empty,
                FootprintWidth = context.Plan.Width,
                FootprintDepth = context.Plan.Depth,
                FloorCount = context.Plan.FloorCount,
                UseManualGeneration = settings.UseManualGeneration,
                GroundDoorCount = settings.GroundDoorCount,
                RoomCount = settings.RoomCount,
                MinRoomsPerFloor = settings.MinRoomsPerFloor,
                MaxRoomsPerFloor = settings.MaxRoomsPerFloor,
                MinCells = settings.MinCells,
                MaxCells = settings.MaxCells,
                FixedWidthCells = settings.FixedWidthCells,
                FixedDepthCells = settings.FixedDepthCells,
                WindowChance = settings.WindowChance,
                SkyscraperMode = settings.SkyscraperMode,
                SkyscraperShrinkStartFloor = settings.SkyscraperShrinkStartFloor,
                SkyscraperShrinkStep = settings.SkyscraperShrinkStep,
                SkipRoofAndCeiling = settings.SkipRoofAndCeiling,
                CreateRoomFloorVisuals = settings.CreateRoomFloorVisuals,
                HideInteriorRoofAndCeilingGroups = settings.HideInteriorRoofAndCeilingGroups,
                HideInteriorProps = settings.HideInteriorProps,
                DoorScale = settings.DoorScale,
                KitConfigPath = AssetPathOrEmpty(settings.KitConfig),
                RoomSettingsPath = AssetPathOrEmpty(settings.RoomSettings),
                ArchetypeLibraryPath = AssetPathOrEmpty(settings.ArchetypeLibrary),
                SkinTablePath = AssetPathOrEmpty(settings.SkinTable),
                StairPrefabFileName = settings.StairPrefabFileName ?? string.Empty,
                UpperFloorPrefabFileName = settings.UpperFloorPrefabFileName ?? string.Empty,
                RoofPrefabPath = settings.RoofPrefabPath ?? string.Empty,
                ExteriorStairsPrefabPath = settings.ExteriorStairsPrefabPath ?? string.Empty,
                ExteriorDoorSourcePath = settings.ExteriorDoorSourcePath ?? string.Empty,
                InteriorDoorSourcePath = settings.InteriorDoorSourcePath ?? string.Empty,
            };
        }

        private static string AssetPathOrEmpty(Object asset) =>
            asset == null ? string.Empty : AssetDatabase.GetAssetPath(asset) ?? string.Empty;

        /// <summary>Reads the marker from the prefab being regenerated; false on every house built before it.</summary>
        private static bool TryReadGenerationRecord(GameObject prefab, out HouseGenerationRecordMarker.Record record)
        {
            record = null;
            if (prefab == null)
                return false;

            var marker = prefab.GetComponent<HouseGenerationRecordMarker>();
            if (marker == null || marker.Data == null)
                return false;

            record = marker.Data;
            return true;
        }

        /// <summary>
        ///     Replays the non-path settings. Category, template, floors and footprint stay derived from the
        ///     prefab path, exactly as they were before this record existed.
        /// </summary>
        private static void ApplyRecordedSettings(GeneratorSettings settings, HouseGenerationRecordMarker.Record record)
        {
            settings.GroundDoorCount = record.GroundDoorCount;
            settings.RoomCount = record.RoomCount;
            settings.MinRoomsPerFloor = record.MinRoomsPerFloor;
            settings.MaxRoomsPerFloor = record.MaxRoomsPerFloor;
            settings.MinCells = record.MinCells;
            settings.MaxCells = record.MaxCells;
            settings.WindowChance = record.WindowChance;
            settings.SkyscraperMode = record.SkyscraperMode;
            settings.SkyscraperShrinkStartFloor = record.SkyscraperShrinkStartFloor;
            settings.SkyscraperShrinkStep = record.SkyscraperShrinkStep;
            settings.SkipRoofAndCeiling = record.SkipRoofAndCeiling;
            settings.CreateRoomFloorVisuals = record.CreateRoomFloorVisuals;
            settings.HideInteriorRoofAndCeilingGroups = record.HideInteriorRoofAndCeilingGroups;
            settings.HideInteriorProps = record.HideInteriorProps;
            settings.DoorScale = record.DoorScale;
            settings.StairPrefabFileName = record.StairPrefabFileName;
            settings.UpperFloorPrefabFileName = record.UpperFloorPrefabFileName;
            settings.RoofPrefabPath = record.RoofPrefabPath;
            settings.ExteriorStairsPrefabPath = record.ExteriorStairsPrefabPath;
            settings.ExteriorDoorSourcePath = record.ExteriorDoorSourcePath;
            settings.InteriorDoorSourcePath = record.InteriorDoorSourcePath;
        }

        /// <summary>Applies the pure decision; a missing record leaves the caller's settings exactly as HEAD did.</summary>
        private static void ApplySeedDecision(
            GeneratorSettings settings, bool hasRecord, HouseGenerationRecordMarker.Record record,
            HouseSeedMode mode, string prefabPath)
        {
            var decision = HouseSeedPolicy.Decide(
                hasRecord, record != null ? record.Seed : 0, mode);
            if (decision.Action == HouseSeedAction.ApplyRecorded)
            {
                settings.UseFixedRandomSeed = true;
                settings.RandomSeed = decision.Seed;
                if (record.GeneratorVersion != HouseGenerationRecordMarker.CurrentGeneratorVersion)
                {
                    Debug.LogWarning(
                        "[Modular Building] generation record for '" + prefabPath + "' is version " +
                        record.GeneratorVersion + " (current " + HouseGenerationRecordMarker.CurrentGeneratorVersion +
                        "); reusing its seed " + record.Seed + " anyway.");
                }
                return;
            }

            if (decision.Action == HouseSeedAction.ForceTimeSeed)
            {
                settings.UseFixedRandomSeed = false;
                return;
            }

            if (!s_NoSeedRecordLogged)
            {
                s_NoSeedRecordLogged = true;
                Debug.Log(
                    "[Modular Building] no generation seed recorded for '" + prefabPath +
                    "'; keeping the caller's seed settings (a time seed unless a fixed seed was supplied).");
            }
        }
    }
}
