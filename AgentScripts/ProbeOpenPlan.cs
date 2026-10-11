using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Controlled A/B for open plan. Same footprint, same fixed seed, only PreferOpenPlan differs.
/// </summary>
/// <remarks>
///     Success is BOTH of these, together:
///       1. openplan=on still lists Kitchen and Dining as real rooms (the old slot-merge deleted them);
///       2. openplan=on reports FEWER interior walls than openplan=off on the same footprint and seed,
///          which is the open space actually being opened.
///     A run that satisfies only one of them is a failure, not a partial win.
/// </remarks>
public static class ProbeOpenPlan
{
    private const int TimeBudgetMs = 22000;
    private const string LedgerPath = "artifacts/house-plan-ledger.txt";
    private static readonly StringBuilder Sb = new StringBuilder();

    private const string TemplatePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Templates/Residential/Residential_1BR.asset";

    public static void Run()
    {
        Sb.Clear();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var specs = new[] { (5, 3), (4, 6), (6, 5) };

        var template = AssetDatabase.LoadAssetAtPath<ResidentialHouseTemplate>(TemplatePath);
        if (template == null)
        {
            File.WriteAllText("artifacts/probe-openplan.txt", "TEMPLATE NOT FOUND: " + TemplatePath);
            Debug.LogError("ProbeOpenPlan: template not found");
            return;
        }

        var wasOpenPlan = template.PreferOpenPlan;

        foreach (var (w, d) in specs)
        {
            if (clock.ElapsedMilliseconds > TimeBudgetMs)
            {
                Sb.AppendLine("STOPPED before " + w + "x" + d);
                break;
            }

            foreach (var flag in new[] { false, true })
            {
                template.PreferOpenPlan = flag;
                EditorUtility.SetDirty(template);
                AssetDatabase.SaveAssets();

                var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
                if (string.IsNullOrEmpty(path))
                {
                    Sb.AppendLine("---- " + w + "x" + d + " openplan=" + (flag ? "ON" : "off") + "  GENERATE FAILED ----");
                    continue;
                }

                AssetDatabase.Refresh();
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go != null) Report(go, w, d, flag);

                // The plan ledger describes the plan itself rather than the placed pieces, so the two
                // halves of this A/B can be compared boundary by boundary.
                if (File.Exists(LedgerPath))
                {
                    var copy = "artifacts/plan-ledger-" + w + "x" + d + "-openplan-" + (flag ? "on" : "off") + ".txt";
                    File.Copy(LedgerPath, copy, overwrite: true);
                    Sb.AppendLine("    ledger -> " + copy);
                    Sb.AppendLine();
                }

                AssetDatabase.DeleteAsset(path);
            }
        }

        // Leave the asset exactly as we found it.
        template.PreferOpenPlan = wasOpenPlan;
        EditorUtility.SetDirty(template);
        AssetDatabase.SaveAssets();

        File.WriteAllText("artifacts/probe-openplan.txt", Sb.ToString());
        Debug.Log("ProbeOpenPlan wrote artifacts/probe-openplan.txt (restored PreferOpenPlan=" + wasOpenPlan + ")");
    }

    private static void Report(GameObject go, int w, int d, bool flag)
    {
        var size = new Dictionary<string, int>();
        var owned = 0;
        var walls = 0;
        var doorFrames = 0;

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;

            if (n.StartsWith("Ceiling_", System.StringComparison.Ordinal))
            {
                var parts = n.Split('_');
                if (parts.Length == 5 && parts[2] == "L0")
                {
                    if (!size.ContainsKey(parts[1])) size[parts[1]] = 0;
                    size[parts[1]]++;
                    owned++;
                }
                continue;
            }

            if (!n.StartsWith("IntWall", System.StringComparison.Ordinal)) continue;
            if (n.StartsWith("IntWall_DoorFrame", System.StringComparison.Ordinal)) doorFrames++;
            else walls++;
        }

        Sb.AppendLine("---- " + w + "x" + d + "  openplan=" + (flag ? "ON " : "off") +
                      "  owned=" + owned + "/" + (w * d) + "  walls=" + walls +
                      "  doorFrames=" + doorFrames + " ----");

        var names = new List<string>(size.Keys);
        names.Sort();
        foreach (var k in names)
            Sb.AppendLine("    " + k.PadRight(12) + " cells=" + size[k]);

        Sb.AppendLine();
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

    /// <summary>Fixed seed so the two runs of a pair differ ONLY by PreferOpenPlan.</summary>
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
