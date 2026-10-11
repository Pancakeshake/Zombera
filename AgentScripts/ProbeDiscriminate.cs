using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// RAW DATA ONLY. Reports the plan's footprint arithmetic and a per-piece table for a 4x5 and a 4x6
// residential building, for both a freshly generated building (with plan data reachable) and the two
// hand-corrected reference prefabs (plan data not reachable).
//
// Thickness axis is derived from GEOMETRY: a piece's run is its longer world extent, so its thickness is
// the shorter one. That is independent of AxisOf, as requested.
public static class ProbeDiscriminate
{
    private const float Cell = 3f;
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;

    private sealed class Piece
    {
        public string Name;
        public string Path;
        public Vector3 Pos;
        public float EulerY;
        public char RunAxis;        // 'X' or 'Z'
        public char ThicknessAxis;  // 'X' or 'Z'
        public float Across;        // coordinate along the thickness axis
        public float Along;         // coordinate along the run axis
        public float RunLength;
        public float Thickness;
        public int RoomA = -1;
        public int RoomB = -1;
        public bool HasRooms;
    }

    public static string Run()
    {
        var sb = new StringBuilder();

        // ── 1. Generated buildings, plan data reachable ──
        foreach (var (w, d) in new[] { (4, 5), (4, 6) })
            Generate(sb, w, d);

        // ── 2. The reference prefabs the user called CORRECT. Both folders are now EMPTY (the user has
        //       regenerated over them), so the paths are probed and any that still exist are read.
        Read(sb, "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x5/Residential_1_Bedroom_4x5 1.prefab", "REF 4x5 CORRECT");
        Read(sb, "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6 1.prefab", "REF 4x6 CORRECT");
        Read(sb, "Assets/02_Shared/Proxies/Buildings_Complete/Residential/4x5/Residential_1_Bedroom_4x5_2_7fa20aa4_Proxy.prefab", "PROXY 4x5 _2");
        Read(sb, "Assets/02_Shared/Proxies/Buildings_Complete/Residential/4x5/Residential_1_Bedroom_4x5_41ade7a5_Proxy.prefab", "PROXY 4x5");
        Read(sb, "Assets/02_Shared/Proxies/Buildings_Complete/Residential/4x6/Residential_1_Bedroom_4x6_ffa07410_Proxy.prefab", "PROXY 4x6");
        Read(sb, "Assets/02_Shared/Proxies/Buildings_Complete/Residential/4x6/Residential_1_Bedroom_4x6_2_b4bc59c8_Proxy.prefab", "PROXY 4x6 _2");
        Read(sb, "Assets/02_Shared/Proxies/Buildings_Complete/Residential/4x6/Residential_1_Bedroom_4x6_3_2e73ecf3_Proxy.prefab", "PROXY 4x6 _3");
        Read(sb, "Assets/02_Shared/Proxies/Buildings_Complete/Residential/4x6/Residential_1_Bedroom_4x6_4_55d2b744_Proxy.prefab", "PROXY 4x6 _4");

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-discriminate.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeDiscriminate] wrote " + outPath);
        return sb.ToString();
    }

    // ─────────────────────────────────────────────────────────────── generated building

    private static void Generate(StringBuilder sb, int width, int depth)
    {
        // Generation is not seed-reproducible, and a low room count can yield a layout that is all
        // doorways with no plain wall and no 2_3 piece. Try several configurations and report the first
        // that carries both, so the table is not a degenerate case.
        var roomCounts = new[] { 4, 5, 6 };
        var seeds = new[] { 7, 99, 2024, 4242, 555 };

        foreach (var rooms in roomCounts)
        foreach (var seed in seeds)
        {
            var attempt = new StringBuilder();
            if (TryGenerate(attempt, width, depth, rooms, seed, out var foundWalls, out var found23))
            {
                if (!foundWalls || !found23) continue;
                sb.Append(attempt);
                sb.Append("selected: rooms=").Append(rooms).Append(" seed=").Append(seed)
                  .Append("  (plainWalls=").Append(foundWalls)
                  .Append(", has2_3=").Append(found23).Append(")\n");
                return;
            }
        }

        sb.Append("\n============================================================\n");
        sb.Append("GENERATED ").Append(width).Append('x').Append(depth)
          .Append(": no configuration produced both a plain wall and an IntWall_2_3 piece\n");
        sb.Append("============================================================\n");
    }

    private static bool TryGenerate(StringBuilder sb, int width, int depth, int rooms, int seed,
        out bool foundWalls, out bool found23)
    {
        foundWalls = false;
        found23 = false;

        sb.Append("\n============================================================\n");
        sb.Append("GENERATED ").Append(width).Append('x').Append(depth)
          .Append("  (rooms=").Append(rooms).Append(", seed=").Append(seed).Append(")\n");
        sb.Append("============================================================\n");

        var tool = typeof(ModularSingleLevelHouseGeneratorTool);
        var createCtx = tool.GetMethod("CreateGenerationContext", Private);
        var planRooms = tool.GetMethod("PlanFloorRooms", Private);
        var planType = tool.GetNestedType("GenerationPlan", Private);
        var floorPlanType = tool.GetNestedType("FloorRoomPlan", Private);
        if (createCtx == null || planRooms == null || planType == null || floorPlanType == null)
        {
            sb.Append("reflection surface changed\n");
            return false;
        }

        var settings = MakeSettings(width, depth, rooms, seed);
        var ctx = createCtx.Invoke(null, new object[] { settings });
        planRooms.Invoke(null, new[] { ctx });

        var ctxType = ctx.GetType();
        var planField = ctxType.GetField("Plan", BindingFlags.NonPublic | BindingFlags.Instance);

        // Dimension fields live on the context, not the plan. Scan every scalar field and report the ones
        // whose name mentions width/depth/cell, printing the value and its type.
        sb.Append("plan dimensions (scanned from GenerationContext fields):\n");
        var seen = 0;
        foreach (var f in ctxType.GetFields(BindingFlags.NonPublic | BindingFlags.Instance
                                            | BindingFlags.Public))
        {
            if (f.Name == "Plan") continue;
            if (!f.FieldType.IsPrimitive && f.FieldType != typeof(decimal)) continue;
            var n = f.Name;
            if (n.IndexOf("Width", StringComparison.OrdinalIgnoreCase) < 0
                && n.IndexOf("Depth", StringComparison.OrdinalIgnoreCase) < 0
                && n.IndexOf("Cell", StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            seen++;
            sb.Append("  ").Append(f.Name).Append(" (").Append(f.FieldType.Name).Append(") = ")
              .Append(f.GetValue(ctx)).Append('\n');
        }
        if (seen == 0) sb.Append("  (no width/depth/cell field found on the context)\n");

        var plan = planField?.GetValue(ctx);
        var plans = plan == null
            ? null
            : (IList)planType.GetField("FloorRoomPlans",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(plan);

        var roomsField = floorPlanType.GetField("Rooms", BindingFlags.NonPublic | BindingFlags.Instance);
        var wallsField = floorPlanType.GetField("InteriorWalls",
            BindingFlags.NonPublic | BindingFlags.Instance);

        // Rooms, once, from the first floor plan.
        if (plans != null && plans.Count > 0)
        {
            var roomList = (IList)roomsField.GetValue(plans[0]);
            sb.Append("rooms (").Append(roomList.Count).Append("):\n");
            for (var r = 0; r < roomList.Count; r++)
            {
                var room = roomList[r];
                var t = room.GetType();
                sb.Append("  [").Append(r).Append("] ")
                  .Append(((string)t.GetField("Name").GetValue(room)).PadRight(16))
                  .Append(" ix ").Append(t.GetField("Ix0").GetValue(room)).Append("..")
                  .Append(t.GetField("Ix1").GetValue(room))
                  .Append(" iz ").Append(t.GetField("Iz0").GetValue(room)).Append("..")
                  .Append(t.GetField("Iz1").GetValue(room)).Append('\n');
            }
        }

        // Generate the prefab so the pieces can be read as placed.
        var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(width, depth, rooms, seed));
        if (string.IsNullOrEmpty(path))
        {
            sb.Append("GENERATE FAILED\n");
            return false;
        }

        AssetDatabase.Refresh();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            sb.Append("RELOAD FAILED\n");
            return false;
        }

        // Plan-declared interior segments, for the RoomA/RoomB of each piece.
        var declared = new Dictionary<string, (int a, int b)>(StringComparer.Ordinal);
        if (plans != null)
            foreach (var floor in plans)
            {
                var walls = (IList)wallsField.GetValue(floor);
                for (var i = 0; i < walls.Count; i++)
                {
                    var wall = walls[i];
                    var t = wall.GetType();
                    var a = (int)t.GetField("RoomA").GetValue(wall);
                    var b = (int)t.GetField("RoomB").GetValue(wall);
                    var idx = (int)t.GetField("SegmentIndex").GetValue(wall);
                    var door = (bool)t.GetField("IsDoorway").GetValue(wall);
                    var key = door
                        ? $"IntWall_Door_{a}_{b}"
                        : $"IntWall_{a}_{b}_{idx:D2}";
                    declared[key] = (a, b);
                }
            }

        var pieces = Collect(prefab);
        foreach (var p in pieces)
        {
            if (p.Name.StartsWith("IntWall_2_3", StringComparison.Ordinal)) found23 = true;
            if (!p.Name.StartsWith("IntWall_Door", StringComparison.Ordinal)) foundWalls = true;
            if (declared.TryGetValue(p.Name, out var rb))
            {
                p.RoomA = rb.a;
                p.RoomB = rb.b;
                p.HasRooms = true;
            }
        }

        // Footprint centre from the plan dimensions, as the generator computes it.
        var cx = (width - 1) * Cell * 0.5f;
        var cz = (depth - 1) * Cell * 0.5f;
        sb.Append("footprint centre (from cell counts): centreX=").Append(cx.ToString("F4"))
          .Append("  centreZ=").Append(cz.ToString("F4")).Append('\n');

        // Also measure the centre from the perimeter, for comparison.
        var (mx, mz) = MeasuredCentre(prefab);
        sb.Append("footprint centre (measured from perimeter pieces): centreX=")
          .Append(mx.ToString("F4")).Append("  centreZ=").Append(mz.ToString("F4")).Append('\n');
        sb.Append("generated prefab = ").Append(path).Append('\n');

        Table(sb, pieces, cx, cz);
        AssetDatabase.DeleteAsset(path);
        return true;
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
        UseFixedRandomSeed = true,
        RandomSeed = seed,
        SkipRoofAndCeiling = true,
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };

    // ─────────────────────────────────────────────────────────────── reference prefab

    private static void Read(StringBuilder sb, string assetPath, string label)
    {
        sb.Append("\n============================================================\n");
        sb.Append(label).Append('\n');
        sb.Append("============================================================\n");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        if (prefab == null)
        {
            sb.Append("NOT FOUND: ").Append(assetPath).Append('\n');
            return;
        }

        sb.Append("asset = ").Append(assetPath).Append('\n');
        sb.Append("plan Width/Depth: NOT REACHABLE from a saved prefab (no GenerationContext)\n");

        var (cx, cz) = MeasuredCentre(prefab);
        sb.Append("footprint centre (measured from perimeter pieces): centreX=")
          .Append(cx.ToString("F4")).Append("  centreZ=").Append(cz.ToString("F4")).Append('\n');
        sb.Append("implied cell counts (from perimeter span / 3): width=")
          .Append(((int)Mathf.Round((cx * 2) / Cell) + 1)).Append("  depth=")
          .Append(((int)Mathf.Round((cz * 2) / Cell) + 1)).Append('\n');

        sb.Append("rooms from RoomVolume components (bounding boxes, not cell ownership):\n");
        foreach (var rv in prefab.GetComponentsInChildren<Zombera.Data.RoomVolume>(true))
            sb.Append("  ").Append(rv.name.PadRight(18))
              .Append(" x ").Append(rv.boundsMin.x.ToString("F2")).Append("..")
              .Append(rv.boundsMax.x.ToString("F2"))
              .Append("  z ").Append(rv.boundsMin.z.ToString("F2")).Append("..")
              .Append(rv.boundsMax.z.ToString("F2")).Append('\n');

        var pieces = Collect(prefab);
        Table(sb, pieces, cx, cz);
    }

    // ─────────────────────────────────────────────────────────────── shared

    private static (float, float) MeasuredCentre(GameObject prefab)
    {
        var minX = float.MaxValue; var maxX = float.MinValue;
        var minZ = float.MaxValue; var maxZ = float.MinValue;

        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Wall_L", StringComparison.Ordinal)) continue;
            var mf = t.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var size = mf.sharedMesh.bounds.size;
            var world = t.rotation * size;
            var halfLong = Mathf.Max(Mathf.Abs(world.x), Mathf.Abs(world.z)) * 0.5f;
            var halfThick = Mathf.Min(Mathf.Abs(world.x), Mathf.Abs(world.z)) * 0.5f;
            var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);

            minX = Mathf.Min(minX, alongZ ? t.localPosition.x - halfThick : t.localPosition.x - halfLong);
            maxX = Mathf.Max(maxX, alongZ ? t.localPosition.x + halfThick : t.localPosition.x + halfLong);
            minZ = Mathf.Min(minZ, alongZ ? t.localPosition.z - halfLong : t.localPosition.z - halfThick);
            maxZ = Mathf.Max(maxZ, alongZ ? t.localPosition.z + halfLong : t.localPosition.z + halfThick);
        }

        return ((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
    }

    private static List<Piece> Collect(GameObject prefab)
    {
        var list = new List<Piece>();

        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall", StringComparison.Ordinal)) continue;
            var mf = t.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            var size = mf.sharedMesh.bounds.size;
            var world = t.rotation * size;
            var runAlongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);

            var runLength = Mathf.Max(Mathf.Abs(world.x), Mathf.Abs(world.z));
            var thickness = Mathf.Min(Mathf.Abs(world.x), Mathf.Abs(world.z));

            list.Add(new Piece
            {
                Name = t.name,
                Path = PathOf(t, prefab.transform),
                Pos = t.localPosition,
                EulerY = t.localEulerAngles.y,
                RunAxis = runAlongZ ? 'Z' : 'X',
                ThicknessAxis = runAlongZ ? 'X' : 'Z',
                Across = runAlongZ ? t.localPosition.x : t.localPosition.z,
                Along = runAlongZ ? t.localPosition.z : t.localPosition.x,
                RunLength = runLength,
                Thickness = thickness
            });
        }

        return list;
    }

    private static void Table(StringBuilder sb, List<Piece> pieces, float cx, float cz)
    {
        sb.Append("\npieces=").Append(pieces.Count).Append('\n');
        sb.Append("name                      path suffix            pos(x,y,z)                 eulerY  runAxis thicknessAxis across   along    |across-centre| sign  ==centre\n");

        foreach (var p in pieces)
        {
            var centre = p.ThicknessAxis == 'X' ? cx : cz;
            var diff = p.Across - centre;

            sb.Append(p.Name.PadRight(26))
              .Append(p.Path.Replace("Walls/Internal/", "I/").PadRight(23))
              .Append('(').Append(p.Pos.x.ToString("F4")).Append(", ")
              .Append(p.Pos.y.ToString("F4")).Append(", ")
              .Append(p.Pos.z.ToString("F4")).Append(")  ")
              .Append(p.EulerY.ToString("F1").PadLeft(6))
              .Append("  ").Append(p.RunAxis).Append("       ")
              .Append(p.ThicknessAxis).Append("             ")
              .Append(p.Across.ToString("F4").PadLeft(8))
              .Append("  ").Append(p.Along.ToString("F4").PadLeft(8))
              .Append("  ").Append(Mathf.Abs(diff).ToString("F4").PadLeft(7))
              .Append("  ").Append((diff >= 0f ? "+" : "-"))
              .Append("   ")
              .Append(Mathf.Abs(diff) < 1e-4f ? "YES" : "no")
              .Append('\n');
        }

        // Flag non-standard rotations.
        sb.Append("\nflag: rotations other than exactly 0 / 270:\n");
        var flagged = 0;
        foreach (var p in pieces)
        {
            var e = ((p.EulerY % 360f) + 360f) % 360f;
            var standard = Mathf.Abs(e) < 0.01f || Mathf.Abs(e - 270f) < 0.01f;
            if (standard) continue;
            flagged++;
            sb.Append("  ").Append(p.Name.PadRight(26))
              .Append("eulerY=").Append(p.EulerY.ToString("F2"))
              .Append("  runAxis=").Append(p.RunAxis).Append('\n');
        }
        if (flagged == 0) sb.Append("  (none)\n");

        // Flag any piece whose run axis contradicts its rotation.
        sb.Append("flag: rotation disagrees with geometry:\n");
        var mismatched = 0;
        foreach (var p in pieces)
        {
            var e = ((p.EulerY % 360f) + 360f) % 360f;
            var expectRunZ = Mathf.Abs(e - 270f) < 0.01f;
            var expectRunX = Mathf.Abs(e) < 0.01f;
            if ((expectRunZ && p.RunAxis == 'Z') || (expectRunX && p.RunAxis == 'X')) continue;
            mismatched++;
            sb.Append("  ").Append(p.Name.PadRight(26))
              .Append("eulerY=").Append(e.ToString("F1"))
              .Append(" runAxis=").Append(p.RunAxis)
              .Append(" expectedRun=").Append(expectRunZ ? "Z" : expectRunX ? "X" : "?")
              .Append('\n');
        }
        if (mismatched == 0) sb.Append("  (none)\n");

        // IntWall_2_3* rooms.
        sb.Append("IntWall_2_3* pieces and their RoomA/RoomB:\n");
        var any23 = false;
        foreach (var p in pieces)
        {
            if (!p.Name.StartsWith("IntWall_2_3", StringComparison.Ordinal)) continue;
            any23 = true;
            sb.Append("  ").Append(p.Name.PadRight(26))
              .Append(p.HasRooms ? $"RoomA={p.RoomA} RoomB={p.RoomB}" : "RoomA/RoomB NOT REACHABLE")
              .Append('\n');
        }
        if (!any23) sb.Append("  (no IntWall_2_3* pieces in this building)\n");

        // Group by seam: same thickness-axis coordinate and same run axis.
        sb.Append("seam groups (key = runAxis + thicknessAxis coordinate):\n");
        var groups = new Dictionary<string, List<Piece>>(StringComparer.Ordinal);
        foreach (var p in pieces)
        {
            var key = p.RunAxis + "@" + p.Across.ToString("F3");
            if (!groups.TryGetValue(key, out var g))
            {
                g = new List<Piece>();
                groups[key] = g;
            }
            g.Add(p);
        }

        var keys = new List<string>(groups.Keys);
        keys.Sort(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            var g = groups[key];
            g.Sort((a, b) => a.Along.CompareTo(b.Along));
            sb.Append("  ").Append(key.PadRight(14))
              .Append(" count=").Append(g.Count).Append("   ");
            for (var i = 0; i < g.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('[').Append(i).Append("] ").Append(g[i].Name)
                  .Append("(along=").Append(g[i].Along.ToString("F2")).Append(')');
            }
            sb.Append('\n');
        }
    }

    private static string PathOf(Transform t, Transform root)
    {
        if (t == root) return string.Empty;
        var sb = new StringBuilder(t.name);
        var p = t.parent;
        while (p != null && p != root)
        {
            sb.Insert(0, '/').Insert(0, p.name);
            p = p.parent;
        }
        return sb.ToString();
    }
}
