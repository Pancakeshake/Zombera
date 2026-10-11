using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Decides whether the room floor visuals actually overlap, by reading each RoomVis mesh's
///     PER-CELL QUADS rather than its Renderer.bounds.
/// </summary>
/// <remarks>
///     This exists because measuring Renderer.bounds and calling it the room's rectangle is wrong:
///     CreatePerCellRoomVisuals emits one quad per owned cell in ONE mesh, so bounds is the bounding
///     box of an L-shape and over-reports. That mistake produced a "31 cells claimed on a 24-cell
///     floor" finding that attributed a defect to MakeRegionsSquare.
///
///     Cells come out of the mesh vertices here, so overlap is measured exactly:
///       distinctCells == floorCells, duplicateCells == 0, unclaimed == 0  =>  visuals tile exactly.
/// </remarks>
public static class ProbeVisOverlap
{
    private const float Cell = 3f;
    private const int TimeBudgetMs = 22000;
    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var specs = new[] { (5, 3), (4, 6), (4, 5), (6, 5) };

        foreach (var (w, d) in specs)
        {
            if (clock.ElapsedMilliseconds > TimeBudgetMs)
            {
                Sb.AppendLine("STOPPED before " + w + "x" + d);
                break;
            }

            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
            if (string.IsNullOrEmpty(path)) continue;
            AssetDatabase.Refresh();

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null) Report(go, w, d);
            AssetDatabase.DeleteAsset(path);
        }

        File.WriteAllText("artifacts/probe-visoverlap.txt", Sb.ToString());
        Debug.Log("ProbeVisOverlap wrote artifacts/probe-visoverlap.txt");
    }

    private static void Report(GameObject go, int w, int d)
    {
        var owners = new Dictionary<(int, int), List<string>>();
        var perRoom = new Dictionary<string, int>();
        var quads = 0;
        var visFound = 0;

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("RoomVis_", System.StringComparison.Ordinal)) continue;
            var mf = t.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            visFound++;
            var room = t.name.Substring("RoomVis_".Length);
            var lIdx = room.LastIndexOf("_L", System.StringComparison.Ordinal);
            if (lIdx > 0) room = room.Substring(0, lIdx);

            var verts = mf.sharedMesh.vertices;
            for (var q = 0; q + 3 < verts.Length; q += 4)
            {
                var c = (verts[q] + verts[q + 2]) * 0.5f;
                var key = (Mathf.RoundToInt(c.x / Cell), Mathf.RoundToInt(c.z / Cell));
                if (!owners.TryGetValue(key, out var list))
                {
                    list = new List<string>();
                    owners[key] = list;
                }
                list.Add(room);
                quads++;
                if (!perRoom.ContainsKey(room)) perRoom[room] = 0;
                perRoom[room]++;
            }
        }

        Sb.AppendLine("---- " + w + "x" + d + "  floor=" + (w * d) + " cells  visObjects=" + visFound +
                      "  quads=" + quads + "  distinctCells=" + owners.Count + " ----");

        var dupes = 0;
        var examples = new List<string>();
        foreach (var kv in owners)
            if (kv.Value.Count > 1)
            {
                dupes++;
                if (examples.Count < 4)
                    examples.Add("(" + kv.Key.Item1 + "," + kv.Key.Item2 + ")=" + string.Join("+", kv.Value));
            }

        var floor = w * d;
        Sb.AppendLine("    duplicateCells=" + dupes + "  unclaimed=" + (floor - owners.Count) +
                      "  quadsOverDistinct=" + (quads - owners.Count));
        foreach (var e in examples) Sb.AppendLine("      OVERLAP " + e);

        var names = new List<string>(perRoom.Keys);
        names.Sort();
        Sb.AppendLine("    per-room quads: " + string.Join(", ", names.ConvertAll(k => k + "=" + perRoom[k])));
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
        CreateRoomFloorVisuals = true,
        ArchetypeLibrary = Library(),
        SelectedTemplateIndex = OneBedroomIndex(),
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
