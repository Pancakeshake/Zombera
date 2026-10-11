using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Generates one building per toggle combination and reports whether the Roof, Ceilings and
///     InteriorProps groups came out active — so the two switches are shown to be independent.
/// </summary>
public static class ProbeToggleVerify
{
    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        Check("both OFF      ", false, false);
        Check("props ONLY    ", false, true);
        Check("roof ONLY     ", true, false);
        Check("both ON       ", true, true);

        File.WriteAllText("artifacts/probe-toggle.txt", Sb.ToString());
        Debug.Log("ProbeToggleVerify wrote artifacts/probe-toggle.txt");
    }

    private static void Check(string label, bool hideRoof, bool hideProps)
    {
        var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(hideRoof, hideProps));
        if (string.IsNullOrEmpty(path))
        {
            Sb.AppendLine(label + " GENERATE FAILED");
            return;
        }

        AssetDatabase.Refresh();
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null)
        {
            Sb.AppendLine(label + " LOAD FAILED");
            return;
        }

        Sb.AppendLine(label + "  roof=" + State(go, "Roof") + "  ceilings=" + State(go, "Ceilings") +
                      "  props=" + State(go, "InteriorProps"));
        AssetDatabase.DeleteAsset(path);
    }

    private static string State(GameObject go, string name)
    {
        var t = go.transform.Find(name);
        if (t == null) return "absent";
        return t.gameObject.activeSelf ? "ACTIVE" : "hidden";
    }

    private static GeneratorSettings MakeSettings(bool hideRoof, bool hideProps) => new()
    {
        BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = 6,
        FixedDepthCells = 5,
        MinRoomsPerFloor = 4,
        MaxRoomsPerFloor = 4,
        WindowChance = 0.5f,
        UseFixedRandomSeed = false,
        SkipRoofAndCeiling = false,
        HideInteriorRoofAndCeilingGroups = hideRoof,
        HideInteriorProps = hideProps,
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
