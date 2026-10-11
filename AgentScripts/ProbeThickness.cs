using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// Verifies the thickness-axis pull: every interior piece moves 0.05 toward the footprint centre on its
// THICKNESS axis, and its RUN axis is untouched.
//
// The run being untouched is what keeps ends where the planner put them, so a piece cannot slide into a
// perpendicular wall at a junction. Referenced against a corrected 4x4, which put its alongZ pieces at
// x = 1.550 / 4.550 and its alongX pieces at z = 1.550 / 7.450 for a centre at 4.5.
public static class ProbeThickness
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
            FixedWidthCells = 4,
            FixedDepthCells = 4,
            MinRoomsPerFloor = 4,
            MaxRoomsPerFloor = 4,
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

        var minX = float.MaxValue; var maxX = float.MinValue;
        var minZ = float.MaxValue; var maxZ = float.MinValue;
        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Wall_L", StringComparison.Ordinal)) continue;
            minX = Mathf.Min(minX, t.localPosition.x); maxX = Mathf.Max(maxX, t.localPosition.x);
            minZ = Mathf.Min(minZ, t.localPosition.z); maxZ = Mathf.Max(maxZ, t.localPosition.z);
        }
        var centreX = (minX + maxX) * 0.5f;
        var centreZ = (minZ + maxZ) * 0.5f;

        sb.Append("perimeter x ").Append(minX.ToString("F1")).Append("..").Append(maxX.ToString("F1"))
          .Append("  z ").Append(minZ.ToString("F1")).Append("..").Append(maxZ.ToString("F1"))
          .Append("   centre (").Append(centreX.ToString("F1")).Append(", ").Append(centreZ.ToString("F1")).Append(")\n");

        sb.Append("\npiece                       axis    thickness@       run untouched   verdict\n");
        var ok = 0;
        var bad = 0;

        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall", StringComparison.Ordinal)) continue;

            var mf = t.GetComponentInChildren<MeshFilter>();
            var size = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.size : Vector3.one;
            var world = t.rotation * size;
            var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);

            var thickness = alongZ ? t.localPosition.x : t.localPosition.z;
            var run = alongZ ? t.localPosition.z : t.localPosition.x;
            var centre = alongZ ? centreX : centreZ;

            // Thickness should sit 0.05 NEARER the centre than its seam. Comparing distances avoids any
            // special-casing of a seam that happens to lie exactly on the centre line.
            var seam = Mathf.Round(thickness / 1.5f) * 1.5f;
            var distanceBefore = Mathf.Abs(seam - centre);
            var distanceAfter = Mathf.Abs(thickness - centre);
            var thicknessOk = Mathf.Abs(distanceAfter - (distanceBefore - 0.05f)) < 0.0005f;

            // Run must sit on a whole or half multiple of 3, i.e. untouched by the pull.
            var runOff = Mathf.Abs(run - Mathf.Round(run / 1.5f) * 1.5f);
            var runOk = runOff < 0.001f;

            if (thicknessOk && runOk) ok++;
            else bad++;

            sb.Append("  ").Append(t.name.PadRight(26))
              .Append(alongZ ? "alongZ " : "alongX ")
              .Append((alongZ ? "x=" : "z=")).Append(thickness.ToString("F3").PadLeft(8))
              .Append("   run=").Append(run.ToString("F3").PadLeft(8))
              .Append(runOk ? " ok" : " *** MOVED ***")
              .Append(thicknessOk ? "   toward centre" : "   *** WRONG WAY ***")
              .Append('\n');
        }

        sb.Append("\nok=").Append(ok).Append(" bad=").Append(bad).Append('\n');
        sb.Append(bad == 0
            ? "VERDICT: every piece pulled toward centre on its thickness axis, run untouched.\n"
            : "VERDICT: some pieces are wrong.\n");

        AssetDatabase.DeleteAsset(path);
        return Finish(sb);
    }

    private static string Finish(StringBuilder sb)
    {
        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-thickness.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeThickness] wrote " + outPath);
        return sb.ToString();
    }
}
