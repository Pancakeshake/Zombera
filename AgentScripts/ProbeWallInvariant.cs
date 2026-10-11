using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Editor;

// The interior-wall invariant, checked semantically rather than geometrically.
//
// A wall exists because two ADJACENT CELLS have different room owners, so the authoritative test is:
// read the wall's own segment, work out which two cells it lies between, and confirm the ownership
// grid gives those two cells different, non-negative room indices. That test cannot be inverted by
// getting an axis or a half-cell convention wrong, which three earlier geometric versions of this
// probe did — each reporting a different, wrong set of "off-seam" walls.
//
// It also reports the doorway count, since a wall whose two cells are not rooms is exactly how a door
// ends up standing where no room is.
public static class ProbeWallInvariant
{
    private const float Cell = 3f;
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;
    private static Type _tool;

    public static string Run()
    {
        var sb = new StringBuilder();
        _tool = typeof(Zombera.Editor.ModularSingleLevelHouseGeneratorTool);

        var planMethod = _tool.GetMethod("PlanFloorRooms", Private);
        var createCtx = _tool.GetMethod("CreateGenerationContext", Private);
        var planType = _tool.GetNestedType("GenerationPlan", BindingFlags.NonPublic);
        var floorPlanType = _tool.GetNestedType("FloorRoomPlan", BindingFlags.NonPublic);
        if (planMethod == null || createCtx == null || planType == null || floorPlanType == null)
            return "reflection surface changed";

        var plansField = planType.GetField("FloorRoomPlans", BindingFlags.NonPublic | BindingFlags.Instance);
        var wallsField = floorPlanType.GetField("InteriorWalls", BindingFlags.NonPublic | BindingFlags.Instance);
        var roomAtField = floorPlanType.GetField("RoomAt", BindingFlags.NonPublic | BindingFlags.Instance);

        var seeds = new[] { 7, 99, 2024, 4242 };
        var totalWalls = 0;
        var violations = 0;
        var totalDoors = 0;
        var unownedCellsTotal = 0;

        foreach (var seed in seeds)
        {
            var ctx = createCtx.Invoke(null, new object[] { Settings(seed) });
            planMethod.Invoke(null, new[] { ctx });
            var plan = ctx.GetType().GetField("Plan", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ctx);
            var plans = (System.Collections.IList)plansField.GetValue(plan);

            for (var f = 0; f < plans.Count; f++)
            {
                var floor = plans[f];
                var walls = (System.Collections.IList)wallsField.GetValue(floor);
                var roomAt = (int[,])roomAtField.GetValue(floor);
                if (roomAt == null) { sb.Append("seed ").Append(seed).Append(": RoomAt is NULL\n"); violations++; continue; }

                var w = roomAt.GetLength(0);
                var d = roomAt.GetLength(1);

                var unowned = 0;
                for (var x = 0; x < w; x++)
                    for (var z = 0; z < d; z++)
                        if (roomAt[x, z] < 0) unowned++;
                unownedCellsTotal += unowned;

                var seedViolations = 0;
                var seedDoors = 0;

                for (var i = 0; i < walls.Count; i++)
                {
                    var wall = walls[i];
                    var segment = wall.GetType().GetField("Segment").GetValue(wall);
                    var pos = (Vector3)segment.GetType().GetField("Position").GetValue(segment);
                    var rot = (Quaternion)segment.GetType().GetField("Rotation").GetValue(segment);
                    var isDoor = (bool)wall.GetType().GetField("IsDoorway").GetValue(wall);

                    totalWalls++;
                    if (isDoor) { totalDoors++; seedDoors++; }

                    // Which two cells does this wall separate? The wall's centre lies on the seam, so its
                    // coordinate on the seam axis is a boundary between two cells.
                    var alongZ = Mathf.Abs(Mathf.DeltaAngle(0f, rot.eulerAngles.y)) > 45f;
                    int ax, az, bx, bz;
                    if (alongZ)
                    {
                        // Line is an x boundary between column ix-1 and column ix.
                        var ix = Mathf.RoundToInt(pos.x / Cell);
                        var iz = Mathf.RoundToInt(pos.z / Cell);
                        ax = ix - 1; az = iz; bx = ix; bz = iz;
                    }
                    else
                    {
                        var iz = Mathf.RoundToInt(pos.z / Cell);
                        var ix = Mathf.RoundToInt(pos.x / Cell);
                        ax = ix; az = iz - 1; bx = ix; bz = iz;
                    }

                    var ra = In(roomAt, ax, az) ? roomAt[ax, az] : -2;
                    var rb = In(roomAt, bx, bz) ? roomAt[bx, bz] : -2;

                    var ok = ra >= 0 && rb >= 0 && ra != rb;
                    if (ok) continue;

                    seedViolations++;
                    sb.Append("  seed ").Append(seed).Append(" VIOLATION ")
                      .Append(alongZ ? "alongZ x=" : "alongX z=")
                      .Append((alongZ ? pos.x : pos.z).ToString("F2"))
                      .Append(" at ").Append((alongZ ? pos.z : pos.x).ToString("F2"))
                      .Append("  cells (").Append(ax).Append(',').Append(az).Append(")=").Append(ra)
                      .Append(" (").Append(bx).Append(',').Append(bz).Append(")=").Append(rb)
                      .Append(isDoor ? "  [DOOR]" : string.Empty).Append('\n');
                }

                violations += seedViolations;
                sb.Append("seed ").Append(seed).Append("  grid ").Append(w).Append('x').Append(d)
                  .Append("  unownedCells=").Append(unowned)
                  .Append("  walls=").Append(walls.Count)
                  .Append("  doorways=").Append(seedDoors)
                  .Append("  violations=").Append(seedViolations).Append('\n');
            }
        }

        sb.Append("\nseeds=").Append(seeds.Length)
          .Append("  wallsChecked=").Append(totalWalls)
          .Append("  doorways=").Append(totalDoors)
          .Append("  unownedCellsTotal=").Append(unownedCellsTotal)
          .Append("  violations=").Append(violations).Append('\n');
        sb.Append(violations == 0 && unownedCellsTotal == 0
            ? "VERDICT: every interior wall separates two different rooms, and no cell is unowned.\n"
            : "VERDICT: invariant broken — see violations above.\n");

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-wall-invariant.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeWallInvariant] wrote " + outPath + "\n" + sb);
        return sb.ToString();
    }

    private static bool In(int[,] grid, int x, int z) =>
        x >= 0 && z >= 0 && x < grid.GetLength(0) && z < grid.GetLength(1);

    private static GeneratorSettings Settings(int seed) => new()
    {
        BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = 6,
        FixedDepthCells = 6,
        MinRoomsPerFloor = 5,
        MaxRoomsPerFloor = 5,
        UseFixedRandomSeed = true,
        RandomSeed = seed,
        GenerateProxyPrefab = false,
        KitConfig = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
