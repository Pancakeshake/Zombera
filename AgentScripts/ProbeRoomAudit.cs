using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Generates buildings and audits the room map: intended rectangles (RoomVis) against the cells each
///     room actually owns (read from the per-cell ceiling names).
/// </summary>
/// <remarks>
///     Success would be: rectangles and cells agree, no unowned cells, and no degenerate 1-cell room.
///     A 1-cell room that was ALSO planned as 1x1 is a region-creation problem, not an overlap one, and
///     this audit separates the two by reporting intended and actual side by side.
/// </remarks>
public static class ProbeRoomAudit
{
    private const float Cell = 3f;
    private const int TimeBudgetMs = 20000;
    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        Captured.Clear();
        Application.logMessageReceived += OnLog;
        try
        {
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

            Sb.AppendLine("=== generator diagnostics ===");
            foreach (var c in Captured) Sb.AppendLine("    " + c);
        }
        finally
        {
            Application.logMessageReceived -= OnLog;
        }

        File.WriteAllText("artifacts/probe-roomaudit.txt", Sb.ToString());
        Debug.Log("ProbeRoomAudit wrote artifacts/probe-roomaudit.txt");
    }

    private static readonly List<string> Captured = new List<string>();

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (message != null && message.Contains("[HouseGenerator]"))
            Captured.Add(type + ": " + message);
    }

    private static void Report(GameObject go, int w, int d)
    {
        var size = new Dictionary<string, int>();
        var cells = 0;
        var walls = 0;
        var doorFrames = 0;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("IntWall", System.StringComparison.Ordinal))
            {
                if (t.name.StartsWith("IntWall_DoorFrame", System.StringComparison.Ordinal)) doorFrames++;
                else walls++;
                continue;
            }

            var parts = t.name.Split('_');
            if (parts.Length != 5 || parts[0] != "Ceiling" || parts[2] != "L0") continue;
            if (!int.TryParse(parts[3], out _)) continue;
            if (!int.TryParse(parts[4], out _)) continue;
            if (!size.ContainsKey(parts[1])) size[parts[1]] = 0;
            size[parts[1]]++;
            cells++;
        }

        Sb.AppendLine("---- " + w + "x" + d + "  floor=" + (w * d) + " cells  owned=" + cells +
                      "  unowned=" + (w * d - cells) + "  walls=" + walls +
                      "  doorFrames=" + doorFrames + " ----");

        // Template limits for the 1-bedroom house, for comparison:
        //   LivingRoom 10-40%   Kitchen 10-20%   Bedroom 10-25%   Bathroom 5-10%   Hallway 5-10%
        foreach (var kv in size)
        {
            var pct = Mathf.RoundToInt(100f * kv.Value / Mathf.Max(1, w * d));
            Sb.AppendLine("    " + kv.Key.PadRight(12) + " cells=" + kv.Value.ToString().PadLeft(2) +
                          "   " + pct.ToString().PadLeft(3) + "% of floor");
        }

        var intendedTotal = 0;
        var mismatches = 0;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("RoomVis_", System.StringComparison.Ordinal)) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            var x0 = Mathf.RoundToInt((c.x - e.x + 1.5f) / Cell);
            var x1 = Mathf.RoundToInt((c.x + e.x + 1.5f) / Cell) - 1;
            var z0 = Mathf.RoundToInt((c.z - e.z + 1.5f) / Cell);
            var z1 = Mathf.RoundToInt((c.z + e.z + 1.5f) / Cell) - 1;
            var name = t.name.Replace("RoomVis_", "").Replace("_L0", "");
            var intended = Mathf.Max(0, x1 - x0 + 1) * Mathf.Max(0, z1 - z0 + 1);
            var actual = size.ContainsKey(name) ? size[name] : 0;
            intendedTotal += intended;
            if (intended != actual) mismatches++;

            Sb.AppendLine("    " + name.PadRight(12) + " ix" + x0 + ".." + x1 + " iz" + z0 + ".." + z1 +
                          "  intended=" + intended + " actual=" + actual +
                          (intended != actual ? "  MISMATCH" : "") +
                          (actual <= 1 ? "  DEGENERATE" : ""));
        }

        Sb.AppendLine("    intendedTotal=" + intendedTotal + "  overlap=" +
                      Mathf.Max(0, intendedTotal - cells) + "  mismatches=" + mismatches);
        Sb.AppendLine();
    }

    /// <summary>The 1-bedroom template, so the measurement runs the SAME path as the user's buildings.</summary>
    /// <remarks>
    ///     Without this the generator takes the legacy path (Lounge / Kitchen / Bathroom / Bedroom, no
    ///     Hallway), which is a different room planner — measuring it says nothing about a templated
    ///     building like Residential_1_Bedroom_5x3.
    /// </remarks>
    private static BuildingArchetypeLibrary Library() =>
        AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");

    private static int OneBedroomIndex()
    {
        var lib = Library();
        if (lib == null) return 0;
        var templates = lib.GetTemplatesForLotType(Zombera.World.City.CityDistrictType.Residential);
        for (var i = 0; i < templates.Length; i++)
            if (templates[i] != null && templates[i].name == "Residential_1BR") return i;
        return 0;
    }

    private static GeneratorSettings MakeSettings(int w, int d) => new()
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
