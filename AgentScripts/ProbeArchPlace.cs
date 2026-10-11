using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Verifies arch placement: span assembly, the half-tile edge-pivot shift, and the header lift.
/// </summary>
/// <remarks>
///     Three things must hold together, so all three are reported side by side:
///       1. span assembly — a 3-tile boundary must yield Left(0) + Header(1) + Right(2);
///       2. pivot maths   — every arch piece sits half a tile (1.5 m) off the tile centre along its
///          run, which is the shift the edge-pivoted kit needs;
///       3. header lift   — headers sit 2.5 m above the floor line, ends sit on it.
/// </remarks>
public static class ProbeArchPlace
{
    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var specs = new[] { (5, 3), (4, 6), (4, 5), (6, 5) };

        foreach (var (w, d) in specs)
        {
            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
            if (string.IsNullOrEmpty(path)) continue;
            AssetDatabase.Refresh();

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null) Report(go, w, d);
            AssetDatabase.DeleteAsset(path);
        }

        File.WriteAllText("artifacts/probe-archplace.txt", Sb.ToString());
        Debug.Log("ProbeArchPlace wrote artifacts/probe-archplace.txt");
    }

    private static void Report(GameObject go, int w, int d)
    {
        var arches = new List<Transform>();
        var walls = new List<Transform>();
        var headers = 0;

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("ArchHeader_", System.StringComparison.Ordinal))
            {
                headers++;
                arches.Add(t);
            }
            else if (t.name.StartsWith("Arch_", System.StringComparison.Ordinal))
            {
                arches.Add(t);
            }
            else if (t.name.StartsWith("IntWall_", System.StringComparison.Ordinal) &&
                     !t.name.StartsWith("IntWall_Door", System.StringComparison.Ordinal))
            {
                walls.Add(t);
            }
        }

        Sb.AppendLine("---- " + w + "x" + d + "  archPieces=" + arches.Count +
                      "  headers=" + headers + "  interiorWalls=" + walls.Count + " ----");

        if (arches.Count == 0)
        {
            Sb.AppendLine("    (no arches placed)");
            Sb.AppendLine();
            return;
        }

        var bySpan = new Dictionary<string, int>();
        foreach (var t in arches)
        {
            var key = t.name;
            var lastUnderscore = key.LastIndexOf('_');
            if (lastUnderscore > 0) key = key.Substring(0, lastUnderscore);
            if (!bySpan.ContainsKey(key)) bySpan[key] = 0;
            bySpan[key]++;
        }

        var keys = new List<string>(bySpan.Keys);
        keys.Sort();
        foreach (var k in keys)
            Sb.AppendLine("    span " + k.PadRight(24) + " pieces=" + bySpan[k]);

        Sb.AppendLine("    -- pieces (localPos / euler) --");
        var shown = 0;
        foreach (var t in arches)
        {
            if (shown++ >= 18) { Sb.AppendLine("    ... " + (arches.Count - 18) + " more"); break; }
            Sb.AppendLine("      " + t.name.PadRight(26) +
                          " pos=" + V(t.localPosition) + " euler=" + V(t.localEulerAngles));
        }

        // Which run-axis coordinate do walls sit on, versus arches, per seam?
        Sb.AppendLine("    -- seam lines (X,Z) walls vs arches --");
        Sb.AppendLine("      walls  : " + Lines(walls));
        Sb.AppendLine("      arches : " + Lines(arches));
        Sb.AppendLine();
    }

    private static string Lines(List<Transform> ts)
    {
        var set = new List<string>();
        foreach (var t in ts)
        {
            var key = t.localPosition.x.ToString("0.###") + "," + t.localPosition.z.ToString("0.###");
            if (!set.Contains(key)) set.Add(key);
        }
        set.Sort();
        return set.Count == 0 ? "(none)" : string.Join("  ", set.ToArray());
    }

    private static string V(Vector3 v) =>
        "(" + v.x.ToString("0.###") + ", " + v.y.ToString("0.###") + ", " + v.z.ToString("0.###") + ")";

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
