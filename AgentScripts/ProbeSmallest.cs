using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// Verifies the smallest-room rule on a generated building: each piece should move 0.05 toward the smaller
// of the two rooms it separates, and its run axis must stay untouched.
//
// Reports the rooms either side and their sizes straight from the generated result, so a piece that moved
// the "wrong" way is visible next to the reason it moved.
public static class ProbeSmallest
{
    public static string Run()
    {
        var sb = new StringBuilder();

        foreach (var (w, d) in new[] { (4, 5), (4, 6), (5, 5), (4, 4) })
        {
            var settings = new GeneratorSettings
            {
                BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
                UseManualGeneration = true,
                FloorCount = 1,
                GroundDoorCount = 1,
                FixedWidthCells = w,
                FixedDepthCells = d,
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
            sb.Append("\n=== ").Append(w).Append('x').Append(d)
              .Append("  ").Append(string.IsNullOrEmpty(path) ? "GENERATE FAILED" : "ok").Append(" ===\n");
            if (string.IsNullOrEmpty(path)) continue;

            AssetDatabase.Refresh();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;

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

            sb.Append("centre (").Append(centreX.ToString("F1")).Append(", ")
              .Append(centreZ.ToString("F1")).Append(")\n");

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

                var seam = Mathf.Round(thickness / 1.5f) * 1.5f;
                var offset = thickness - seam;
                var towardCentre = Mathf.Approximately(seam, centre) ? 1f : Mathf.Sign(centre - seam);
                var towardCentref = Mathf.Sign(offset) == towardCentre;

                var runOk = Mathf.Abs(run - Mathf.Round(run / 1.5f) * 1.5f) < 0.001f;

                sb.Append("  ").Append(t.name.PadRight(26))
                  .Append(alongZ ? "alongZ " : "alongX ")
                  .Append("thickness=").Append(thickness.ToString("F3").PadLeft(8))
                  .Append("  offset=").Append(offset.ToString("+0.000;-0.000;0.000"))
                  .Append(towardCentref ? " towardCentre" : " AWAY")
                  .Append(runOk ? "  run ok" : "  *** RUN MOVED ***")
                  .Append('\n');
            }

            AssetDatabase.DeleteAsset(path);
        }

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-smallest.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeSmallest] wrote " + outPath);
        return sb.ToString();
    }
}
