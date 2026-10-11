using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// Checks the "walls on the same seam butt, never overlap" rule on a generated building.
//
// For every pair of non-door interior pieces sharing a thickness line, it reports the overlap or gap on
// the run axis. Walls are fixed-length prefabs, so two pieces on one seam must meet end to end: an
// overlap reads as a bump of double thickness, a gap as a hole.
public static class ProbeButt
{
    public static string Run()
    {
        var sb = new StringBuilder();

        var settings = new GeneratorSettings
        {
            BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
            UseManualGeneration = true,
            FloorCount = 1,
            GroundDoorCount = 1,
            FixedWidthCells = 6,
            FixedDepthCells = 5,
            MinRoomsPerFloor = 5,
            MaxRoomsPerFloor = 5,
            WindowChance = 0.5f,
            UseFixedRandomSeed = true,
            RandomSeed = 7,
            SkipRoofAndCeiling = true,
            GenerateProxyPrefab = false,
            KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };

        var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        sb.Append("generated=").Append(path ?? "(FAILED)").Append('\n');
        if (string.IsNullOrEmpty(path)) return Finish(sb);

        AssetDatabase.Refresh();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) return Finish(sb.Append("RELOAD FAILED\n"));

        var pieces = new List<(string name, bool alongZ, float line, float lo, float hi)>();

        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall", StringComparison.Ordinal)) continue;
            // Door frames and leaves are end bits; they sit on a wall by design.
            if (t.name.EndsWith("_DoorFrame", StringComparison.Ordinal)) continue;
            if (t.name.StartsWith("IntWall_Door_", StringComparison.Ordinal)) continue;

            var mf = t.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            var size = mf.sharedMesh.bounds.size;
            var world = t.rotation * size;
            var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);
            var halfLong = Mathf.Max(size.x, size.z) * 0.5f;

            var line = alongZ ? t.localPosition.x : t.localPosition.z;
            var centre = alongZ ? t.localPosition.z : t.localPosition.x;

            pieces.Add((t.name, alongZ, line, centre - halfLong, centre + halfLong));
        }

        sb.Append("plain wall pieces=").Append(pieces.Count).Append('\n');
        sb.Append("\npieces (name, axis, thickness line, run span):\n");
        foreach (var p in pieces)
            sb.Append("  ").Append(p.name.PadRight(26))
              .Append(p.alongZ ? "alongZ " : "alongX ")
              .Append("line=").Append(p.line.ToString("F3").PadLeft(8))
              .Append("  run ").Append(p.lo.ToString("F3")).Append("..").Append(p.hi.ToString("F3"))
              .Append('\n');

        sb.Append("\nsame-seam pairs:\n");
        var overlaps = 0;
        var gaps = 0;
        var butted = 0;

        for (var i = 0; i < pieces.Count; i++)
        for (var j = i + 1; j < pieces.Count; j++)
        {
            var a = pieces[i];
            var b = pieces[j];
            if (a.alongZ != b.alongZ) continue;
            if (Mathf.Abs(a.line - b.line) > 0.001f) continue;

            var overlap = Mathf.Min(a.hi, b.hi) - Mathf.Max(a.lo, b.lo);
            var gap = Mathf.Max(a.lo, b.lo) - Mathf.Min(a.hi, b.hi);

            string verdict;
            if (overlap > 0.0005f)
            {
                overlaps++;
                verdict = "*** OVERLAP " + overlap.ToString("F3") + " ***";
            }
            else if (gap > 0.0005f)
            {
                gaps++;
                verdict = "gap " + gap.ToString("F3");
            }
            else
            {
                butted++;
                verdict = "butted";
            }

            sb.Append("  ").Append(a.name.PadRight(24)).Append(" + ").Append(b.name.PadRight(24))
              .Append(verdict).Append('\n');
        }

        sb.Append("\nbutted=").Append(butted).Append(" overlap=").Append(overlaps)
          .Append(" gap=").Append(gaps).Append('\n');
        sb.Append(overlaps == 0
            ? "VERDICT: no two same-seam walls overlap.\n"
            : "VERDICT: same-seam walls still overlap.\n");

        AssetDatabase.DeleteAsset(path);
        return Finish(sb);
    }

    private static string Finish(StringBuilder sb)
    {
        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-butt.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeButt] wrote " + outPath);
        return sb.ToString();
    }
}
