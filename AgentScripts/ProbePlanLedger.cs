using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Generates each measured footprint and keeps the plan ledger it produced.
/// </summary>
/// <remarks>
///     <c>artifacts/house-plan-ledger.txt</c> is rewritten by every generation, so one run over four
///     footprints would leave only the LAST one to read. The ledger is copied aside per footprint instead,
///     which is also what makes a before/after diff of a single footprint possible.
/// </remarks>
public static class ProbePlanLedger
{
    private const string Ledger = "artifacts/house-plan-ledger.txt";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var specs = new[] { (5, 3), (4, 5), (4, 6), (6, 5) };

        foreach (var (w, d) in specs)
        {
            if (File.Exists(Ledger)) File.Delete(Ledger);

            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
            if (string.IsNullOrEmpty(path))
            {
                Sb.AppendLine(w + "x" + d + " GENERATE FAILED");
                continue;
            }

            AssetDatabase.Refresh();

            var copy = "artifacts/plan-ledger-" + w + "x" + d + ".txt";
            if (File.Exists(Ledger))
            {
                File.Copy(Ledger, copy, overwrite: true);
                Sb.AppendLine(w + "x" + d + " -> " + copy + "  (" + new FileInfo(Ledger).Length + " bytes)");
            }
            else
            {
                Sb.AppendLine(w + "x" + d + " -> NO LEDGER WRITTEN");
            }

            AssetDatabase.DeleteAsset(path);
        }

        File.WriteAllText("artifacts/probe-planledger.txt", Sb.ToString());
        Debug.Log("ProbePlanLedger wrote artifacts/probe-planledger.txt");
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
        SkipRoofAndCeiling = false,
        ArchetypeLibrary = Library(),
        SelectedTemplateIndex = OneBedroomIndex(),
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
