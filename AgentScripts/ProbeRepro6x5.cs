using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Regenerates 6x5 across room counts and seeds, looking for the signature found in the labelled
///     wrong file: two interior pieces on the SAME wall line, at DIFFERENT offsets off that line.
/// </summary>
/// <remarks>
///     The wrong file has six pieces at 4.55 and one at 4.45 on the run at z=4.5 — a full wall
///     thickness of step in a straight wall. TowardCentre cannot produce that from one plan, so if the
///     current generator reproduces it, the cause is elsewhere in the placement path; if it never does,
///     that file was written by different code.
/// </remarks>
public static class ProbeRepro6x5
{
    private const float Cell = 3f;
    private static readonly StringBuilder Sb = new StringBuilder();

    // The pipeline server aborts a main-thread operation at 30 s, and 18 generations blows past that.
    // Each run does a bounded window; advance WindowStart to cover more combinations.
    private const int WindowStart = 0;
    private const int WindowSize = 12;
    private const int TimeBudgetMs = 22000;

    private static int _generated;
    private static int _flagged;
    private static int _failed;
    private static int _reached;

    public static void Run()
    {
        Sb.Clear();
        _generated = _flagged = _failed = _reached = 0;

        var combos = new List<(int rooms, int seed)>();
        foreach (var rooms in new[] { 4, 5, 6 })
        for (var seed = 1; seed <= 6; seed++)
            combos.Add((rooms, seed));

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = Mathf.Min(WindowStart + WindowSize, combos.Count);
        for (var i = WindowStart; i < last; i++)
        {
            if (clock.ElapsedMilliseconds > TimeBudgetMs)
            {
                Sb.AppendLine("STOPPED at combo " + i + " after " + clock.ElapsedMilliseconds + " ms");
                break;
            }

            One(combos[i].rooms, combos[i].seed);
            _reached = i + 1;
        }

        Sb.AppendLine();
        Sb.AppendLine("WINDOW " + WindowStart + ".." + last + "  reached=" + _reached +
                      "  generated=" + _generated + " flagged=" + _flagged + " failed=" + _failed +
                      "  elapsedMs=" + clock.ElapsedMilliseconds);
        File.WriteAllText("artifacts/probe-repro6x5.txt", Sb.ToString());
        Debug.Log("ProbeRepro6x5 generated=" + _generated + " flagged=" + _flagged);
    }

    private static void One(int rooms, int seed)
    {
        var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(6, 5, rooms, seed));
        if (string.IsNullOrEmpty(path))
        {
            _failed++;
            Sb.AppendLine("GENERATE-FAILED rooms=" + rooms + " seed=" + seed);
            return;
        }

        AssetDatabase.Refresh();
        _generated++;

        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go != null) Check(go, rooms, seed);
        AssetDatabase.DeleteAsset(path);
    }

    private static void Check(GameObject go, int rooms, int seed)
    {
        var distinct = new Dictionary<string, HashSet<int>>();
        var members = new Dictionary<string, List<string>>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var pos = go.transform.InverseTransformPoint(t.position);
            var runsX = r.bounds.size.x >= r.bounds.size.z;
            var across = runsX ? pos.z : pos.x;
            var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;
            var key = (runsX ? "X@" : "Z@") + Mathf.RoundToInt(seam * 100f).ToString(CultureInfo.InvariantCulture);

            if (!distinct.TryGetValue(key, out var set))
            {
                distinct[key] = set = new HashSet<int>();
                members[key] = new List<string>();
            }

            set.Add(Mathf.RoundToInt(across * 1000f));
            members[key].Add(t.name + "@" + across.ToString("0.####", CultureInfo.InvariantCulture));
        }

        foreach (var kv in distinct)
        {
            if (kv.Value.Count < 2) continue;

            _flagged++;
            Sb.AppendLine("DISAGREE rooms=" + rooms + " seed=" + seed + "  line=" + kv.Key +
                          "  distinctOffsets=" + kv.Value.Count);
            foreach (var m in members[kv.Key]) Sb.AppendLine("      " + m);
            return;
        }
    }

    private static GeneratorSettings MakeSettings(int w, int d, int rooms, int seed) => new()
    {
        BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = w,
        FixedDepthCells = d,
        MinRoomsPerFloor = rooms,
        MaxRoomsPerFloor = rooms,
        WindowChance = 0.5f,
        // The batch generator runs with RANDOM seeds — the layout is documented as non-reproducible —
        // so a fixed-seed sweep can miss a fault that only shows on some layouts.
        UseFixedRandomSeed = false,
        SkipRoofAndCeiling = true,
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
