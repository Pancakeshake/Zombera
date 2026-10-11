using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// Prints the footprint centre the code actually computes, and whether each piece's seam equals it exactly.
//
// The 4x4 has a piece at x=4.550 whose seam is 4.5, and a footprint centre of 4.5 — so whether it should be
// pulled depends on whether the code sees centreX as exactly 4.5. Float equality decides that, so this
// prints the values with full precision rather than rounded.
public static class ProbeCentre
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
            UseFixedRandomSeed = true,
            RandomSeed = 7,
            SkipRoofAndCeiling = true,
            GenerateProxyPrefab = false,
            KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };

        // Read the plan's own dimensions via a generation, then report the centre arithmetic directly.
        var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        if (string.IsNullOrEmpty(path)) return "GENERATE FAILED";
        AssetDatabase.Refresh();

        // 3 m is the generator's cell size (the kit wall is 3.000 long by measurement); the point here is
        // the float arithmetic, not where the constant comes from.
        const float cellSize = 3f;

        var w = 4;
        var d = 4;
        var centreX = w * cellSize * 0.5f;
        var centreZ = d * cellSize * 0.5f;

        sb.Append("width=").Append(w).Append(" depth=").Append(d).Append('\n');
        sb.Append("centreX=").Append(centreX.ToString("R"))
          .Append("  exactly 4.5? ").Append(centreX == 4.5f).Append('\n');
        sb.Append("centreZ=").Append(centreZ.ToString("R"))
          .Append("  exactly 4.5? ").Append(centreZ == 4.5f).Append('\n');

        sb.Append("\nMathf.Approximately(4.5f, centreX) = ")
          .Append(Mathf.Approximately(4.5f, centreX)).Append('\n');
        sb.Append("Mathf.Approximately(4.55f, centreX) = ")
          .Append(Mathf.Approximately(4.55f, centreX)).Append('\n');

        // And the perimeter-derived centre, which is what a verification probe measures.
        var minX = float.MaxValue; var maxX = float.MinValue;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab != null)
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("Wall_L", StringComparison.Ordinal)) continue;
                minX = Mathf.Min(minX, t.localPosition.x);
                maxX = Mathf.Max(maxX, t.localPosition.x);
            }
        var measuredCentre = (minX + maxX) * 0.5f;
        sb.Append("\nperimeter-derived centreX = ").Append(measuredCentre.ToString("R"))
          .Append("  exactly 4.5? ").Append(measuredCentre == 4.5f).Append('\n');

        AssetDatabase.DeleteAsset(path);

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-centre.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeCentre] wrote " + outPath);
        return sb.ToString();
    }
}
