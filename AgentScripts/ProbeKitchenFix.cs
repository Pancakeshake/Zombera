using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Turns OFF PreferOpenPlan on the 1-bedroom template and regenerates, to confirm the Kitchen
///     survives as its own room.
/// </summary>
/// <remarks>
///     The template already requires a Kitchen (RequiredRooms: Kitchen, MinCount=1, MaxCount=1), yet
///     templated builds came out as Bathroom / Hallway / Bedroom / LivingRoom. The open-plan merge folds
///     LivingRoom + Kitchen + Dining into a single LivingRoom slot, which is why LivingRoom measured
///     50-53% - about LivingRoom's 10-40 band plus Kitchen's 10-20.
/// </remarks>
public static class ProbeKitchenFix
{
    private const string Template =
        "Assets/02_Shared/ScriptableObjects/Buildings/Templates/Residential/Residential_1BR.asset";

    public static void Run()
    {
        var sb = new StringBuilder();
        var so = AssetDatabase.LoadAssetAtPath<ResidentialHouseTemplate>(Template);
        if (so == null)
        {
            File.WriteAllText("artifacts/probe-kitchen.txt", "MISSING " + Template);
            return;
        }

        sb.AppendLine("PreferOpenPlan before = " + so.PreferOpenPlan);
        so.PreferOpenPlan = false;
        EditorUtility.SetDirty(so);
        AssetDatabase.SaveAssets();
        sb.AppendLine("PreferOpenPlan after  = " + so.PreferOpenPlan);
        sb.AppendLine();

        foreach (var (w, d) in new[] { (5, 3), (4, 6), (4, 5) })
        {
            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
            if (string.IsNullOrEmpty(path))
            {
                sb.AppendLine(w + "x" + d + " GENERATE FAILED");
                continue;
            }

            AssetDatabase.Refresh();
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null)
            {
                var counts = new Dictionary<string, int>();
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                {
                    var parts = t.name.Split('_');
                    if (parts.Length != 5 || parts[0] != "Ceiling" || parts[2] != "L0") continue;
                    if (!counts.ContainsKey(parts[1])) counts[parts[1]] = 0;
                    counts[parts[1]]++;
                }

                sb.Append(w + "x" + d + "  rooms=" + counts.Count + "  ");
                foreach (var kv in counts) sb.Append(kv.Key + "=" + kv.Value + "  ");
                sb.AppendLine(counts.ContainsKey("Kitchen") ? "HAS KITCHEN" : "*** NO KITCHEN ***");
            }

            AssetDatabase.DeleteAsset(path);
        }

        File.WriteAllText("artifacts/probe-kitchen.txt", sb.ToString());
        Debug.Log("ProbeKitchenFix wrote artifacts/probe-kitchen.txt");
    }

    private static GeneratorSettings MakeSettings(int w, int d)
    {
        var lib = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");
        var idx = 0;
        if (lib != null)
        {
            var templates = lib.GetTemplatesForLotType(Zombera.World.City.CityDistrictType.Residential);
            for (var i = 0; i < templates.Length; i++)
                if (templates[i] != null && templates[i].name == "Residential_1BR") idx = i;
        }

        return new GeneratorSettings
        {
            BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
            UseManualGeneration = true,
            FloorCount = 1,
            GroundDoorCount = 1,
            FixedWidthCells = w,
            FixedDepthCells = d,
            MinRoomsPerFloor = 4,
            MaxRoomsPerFloor = 4,
            WindowChance = 0.5f,
            UseFixedRandomSeed = false,
            SkipRoofAndCeiling = false,
            ArchetypeLibrary = lib,
            SelectedTemplateIndex = idx,
            GenerateProxyPrefab = false,
            KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };
    }
}
