using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Generates a SHORT list of buildings with the current code, so they can be inspected by
///     <c>ProbePrefabReport</c> without that inspector having to generate anything itself.
/// </summary>
/// <remarks>
///     Kept to three footprints on purpose. The pipeline server abandons a run_script whose main-thread work
///     exceeds 30 seconds, and a full sweep of twelve footprints did not fit — which is why measurement was
///     split out into a reader that needs no generation at all. Generation here is only ever used to REFRESH
///     an artifact; all the questions are answered by reading it afterwards.
/// </remarks>
public static class ProbeGenerateBuildings
{
    private static readonly (int w, int d)[] Sizes =
    {
        (5, 6),   // the reported defect: a kit doorway standing inside an arch span
        (6, 6),   // the other footprint reported in the same session
        (4, 4),   // small, all-private-boundary case
        (6, 5),   // the footprint whose hand-corrected arch layout pinned the 2-tile pattern
        (5, 3),   // the footprint whose corrected copy named a wall the generator had dropped
    };

    public static void Run()
    {
        var sb = new StringBuilder();

        // Refresh FIRST and synchronously. Prefabs deleted from the filesystem outside Unity are still in
        // the AssetDatabase until this runs, and ResolveUniqueTemplateFileName then believes a file that no
        // longer exists is taken — which is how repeated runs produced _2 and _3 copies of every building.
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        foreach (var (w, d) in Sizes)
        {
            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
            sb.AppendLine(w + "x" + d + " -> " + (string.IsNullOrEmpty(path) ? "NULL" : path));
        }

        AssetDatabase.Refresh();
        File.WriteAllText("artifacts/generate-buildings.txt", sb.ToString());
        Debug.Log("ProbeGenerateBuildings wrote artifacts/generate-buildings.txt");
    }

    private static BuildingArchetypeLibrary Library() =>
        AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");

    private static int OneBedroomIndex()
    {
        var lib = Library();
        if (lib == null) return 0;
        var templates = lib.GetTemplatesForLotType(CityDistrictType.Residential);
        for (var i = 0; i < templates.Length; i++)
            if (templates[i] != null && templates[i].name == "Residential_1BR") return i;
        return 0;
    }

    private static GeneratorSettings MakeSettings(int w, int d) => new()
    {
        BuildingCategoryOverride = CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = w,
        FixedDepthCells = d,
        MinRoomsPerFloor = 4,
        MaxRoomsPerFloor = 4,
        WindowChance = 0.5f,
        UseFixedRandomSeed = true,
        RandomSeed = 20260518,
        // No roof, no ceilings, no props while iterating on layout and walls: they occlude the interior in
        // the Scene view and are irrelevant to room shape, wall and arch questions. This matches the
        // generator's own default now that SkipRoofAndCeiling starts ON.
        SkipRoofAndCeiling = true,
        HideInteriorRoofAndCeilingGroups = true,
        HideInteriorProps = true,
        ArchetypeLibrary = Library(),
        SelectedTemplateIndex = OneBedroomIndex(),
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
