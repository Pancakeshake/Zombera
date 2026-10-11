using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Editor;

// Tests the hypothesis behind the reported symptoms directly: are there cells inside the footprint that
// NO room owns, and does every missing wall / stray door sit at one?
//
// The generator's own ownership grid is the authority, so this reads FloorRoomPlan.RoomAt rather than
// reconstructing ownership from the labels — a room's label bounds are its bounding box, which overlaps
// its neighbours whenever a room is L-shaped and would hide exactly the cells being looked for.
public static class ProbeUnownedCells
{
    private const float Cell = 3f;
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;

    private static Type _tool;
    private static MethodInfo _planFloorRooms;
    private static FieldInfo _planFloorPlans;
    private static FieldInfo _floorRoomAt;
    private static FieldInfo _floorInteriorWalls;

    public static string Run()
    {
        var sb = new StringBuilder();
        _tool = typeof(ModularSingleLevelHouseGeneratorTool);
        _planFloorRooms = _tool.GetMethod("PlanFloorRooms", Private);
        var planType = _tool.GetNestedType("GenerationPlan", Private);
        var floorPlanType = _tool.GetNestedType("FloorRoomPlan", Private);
        _planFloorPlans = planType?.GetField("FloorRoomPlans", BindingFlags.NonPublic | BindingFlags.Instance);
        _floorRoomAt = floorPlanType?.GetField("RoomAt", BindingFlags.NonPublic | BindingFlags.Instance);
        _floorInteriorWalls = floorPlanType?.GetField("InteriorWalls", BindingFlags.NonPublic | BindingFlags.Instance);

        if (_planFloorRooms == null || _planFloorPlans == null || _floorRoomAt == null)
            return "reflection surface changed";

        // A real GenerationContext through the production entry point, so the plan is whatever the
        // generator actually builds — not a hand-made stand-in.
        var ctxType = _tool.GetNestedType("GenerationContext", Private);
        var ctx = CreateContext();
        if (ctx == null) return "could not build a GenerationContext";

        _planFloorRooms.Invoke(null, new[] { ctx });
        _ = ctxType;

        var plan = ctxType.GetField("Plan", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ctx);
        var plans = (System.Collections.IList)_planFloorPlans.GetValue(plan);

        sb.Append("floors=").Append(plans.Count).Append('\n');

        for (var f = 0; f < plans.Count; f++)
        {
            var floor = plans[f];
            var roomAt = (int[,])_floorRoomAt.GetValue(floor);
            var walls = (System.Collections.IList)_floorInteriorWalls.GetValue(floor);
            if (roomAt == null) { sb.Append("floor ").Append(f).Append(": RoomAt is null\n"); continue; }

            var w = roomAt.GetLength(0);
            var d = roomAt.GetLength(1);

            // Which cells does the grid leave unowned?
            var unowned = new List<Vector2Int>();
            for (var ix = 0; ix < w; ix++)
                for (var iz = 0; iz < d; iz++)
                    if (roomAt[ix, iz] < 0) unowned.Add(new Vector2Int(ix, iz));

            sb.Append("\n=== floor ").Append(f).Append(" grid ").Append(w).Append('x').Append(d)
              .Append(" ===\n");
            sb.Append("unownedCells=").Append(unowned.Count).Append(" of ").Append(w * d).Append('\n');

            sb.Append("ownership grid (row = iz, col = ix; '.' = unowned):\n");
            for (var iz = 0; iz < d; iz++)
            {
                sb.Append("  iz=").Append(iz.ToString().PadLeft(2)).Append("  ");
                for (var ix = 0; ix < w; ix++)
                {
                    var v = roomAt[ix, iz];
                    sb.Append(v < 0 ? " ." : v.ToString().PadLeft(2));
                }
                sb.Append('\n');
            }

            // Every interior wall, and whether each side of it is owned.
            sb.Append("\ninteriorWalls=").Append(walls.Count).Append('\n');
            var strayWalls = 0;
            for (var i = 0; i < walls.Count; i++)
            {
                var wall = walls[i];
                var segment = wall.GetType().GetField("Segment").GetValue(wall);
                var pos = (Vector3)segment.GetType().GetField("Position").GetValue(segment);
                var rot = (Quaternion)segment.GetType().GetField("Rotation").GetValue(segment);
                var name = "room " + wall.GetType().GetField("RoomA").GetValue(wall)
                           + "-" + wall.GetType().GetField("RoomB").GetValue(wall);

                var alongZ = Mathf.Abs(Mathf.DeltaAngle(0f, rot.eulerAngles.y)) > 45f;
                int ax, az, bx, bz;
                if (alongZ)
                {
                    var ix = Mathf.RoundToInt(pos.x / Cell) - 1;
                    var iz = Mathf.RoundToInt(pos.z / Cell);
                    ax = ix; az = iz; bx = ix + 1; bz = iz;
                }
                else
                {
                    var iz = Mathf.RoundToInt(pos.z / Cell) - 1;
                    var ix = Mathf.RoundToInt(pos.x / Cell);
                    ax = ix; az = iz; bx = ix; bz = iz + 1;
                }

                var ra = In(roomAt, ax, az) ? roomAt[ax, az] : -2;
                var rb = In(roomAt, bx, bz) ? roomAt[bx, bz] : -2;
                var stray = ra < 0 || rb < 0;
                if (stray) strayWalls++;

                sb.Append("  ").Append(name.PadRight(12))
                  .Append(alongZ ? " x=" : " z=").Append((alongZ ? pos.x : pos.z).ToString("F2"))
                  .Append("  cells (").Append(ax).Append(',').Append(az).Append(")=")
                  .Append(ra < -1 ? "out" : ra.ToString())
                  .Append(" (").Append(bx).Append(',').Append(bz).Append(")=")
                  .Append(rb < -1 ? "out" : rb.ToString())
                  .Append(stray ? "   *** WALL ON AN UNOWNED CELL ***" : string.Empty)
                  .Append('\n');
            }

            sb.Append("strayWalls=").Append(strayWalls).Append('\n');
        }

        return Finish(sb);
    }

    private static bool In(int[,] grid, int x, int z) =>
        x >= 0 && z >= 0 && x < grid.GetLength(0) && z < grid.GetLength(1);

    /// <summary>
    ///     Builds the context the way generation does, by asking the production entry point for one:
    ///     a real context needs the kit config, template resolution and footprint roll to match.
    /// </summary>
    private static object CreateContext()
    {
        var create = _tool.GetMethod("CreateGenerationContext", Private);
        if (create == null) return null;

        var settings = new GeneratorSettings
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
            RandomSeed = 7,
            GenerateProxyPrefab = false,
            KitConfig = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };

        return create.Invoke(null, new object[] { settings });
    }

    private static string Finish(StringBuilder sb)
    {
        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-unowned-cells.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeUnownedCells] wrote " + outPath + "\n" + sb);
        return sb.ToString();
    }
}
