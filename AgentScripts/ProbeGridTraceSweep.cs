using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Generates N houses in one run so several footprints can be inspected together.
/// </summary>
/// <remarks>
///     DESTRUCTIVE: it writes real prefabs under the Residential output folder. Used as the generation step
///     when several buildings are wanted at once, not as a read-only probe.
/// </remarks>
public static class ProbeGridTraceSweep
{
    private const string RoomSettingsPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";
    private const string LibraryPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset";
    private const string SkinTablePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Skins/BuildingSkinTable.asset";
    private const string KitConfigPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset";

    /// <summary>
    ///     How many houses one run produces. NEVER more than 10 — the user's standing limit.
    /// </summary>
    private const int Runs = 3;

    public static void Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var library = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(LibraryPath);
        if (library == null)
        {
            Debug.LogError("[GridSweep] no library");
            return;
        }

        library.SyncFromProject();

        var templates = library.GetTemplatesForLotType(CityDistrictType.Residential);
        var templateIndex = -1;
        for (var i = 0; i < templates.Length; i++)
        {
            if (templates[i] == null) continue;
            if (templates[i].DisplayName != "1 Bedroom") continue;
            templateIndex = i;
            break;
        }

        if (templateIndex < 0)
        {
            Debug.LogError("[GridSweep] no '1 Bedroom' template");
            return;
        }

        for (var i = 0; i < Runs; i++)
        {
            var settings = BuildSettings(library, templateIndex);
            Debug.Log("[GridSweep] begin run " + (i + 1));
            var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
            Debug.Log("[GridSweep] run " + (i + 1) + " -> "
                      + (string.IsNullOrEmpty(path) ? "NULL" : path));
        }

        AssetDatabase.Refresh();
        Debug.Log("[GridSweep] done — " + Runs + " house(s)");
    }

    private static GeneratorSettings BuildSettings(BuildingArchetypeLibrary library, int templateIndex) => new()
    {
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath),
        ArchetypeLibrary = library,
        SkinTable = AssetDatabase.LoadAssetAtPath<BuildingSkinTable>(SkinTablePath),
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(KitConfigPath),
        BuildingCategoryOverride = CityDistrictType.Residential,
        SelectedTemplateIndex = templateIndex,
        FloorCount = 1,
        GroundDoorCount = 1,
        WindowChance = 0.25f,
        UseManualGeneration = false,
        MinRoomsPerFloor = 0,
        MaxRoomsPerFloor = 0,
        UseFixedRandomSeed = false,
        SkipRoofAndCeiling = true,
        HideInteriorRoofAndCeilingGroups = true,
        HideInteriorProps = true,
        CreateRoomFloorVisuals = true,
        GenerateProxyPrefab = false
    };
}
