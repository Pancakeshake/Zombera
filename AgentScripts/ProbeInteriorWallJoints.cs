using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// Verifies interior-wall joints on a generated house.
//
// A cell-boundary wall straddles the seam it sits on, so at a joint the check is in two parts:
//   1. COVERAGE -- is the corner block between two perpendicular runs filled by at least one wall?
//      Before the fix neither run reached it, which is the notch that reads as a crease.
//   2. EXPOSURE -- does a run's end cap sit on another run's outer face? Flush caps z-fight; a cap
//      buried inside the neighbour does not, and that is what the joint pass guarantees.
public static class ProbeInteriorWallJoints
{
    private const float CellSize = 3f;
    private const float Thickness = 0.1f;   // SM_Wall: 3.000 x 3.000 x 0.100

    private enum Axis { AlongX, AlongZ }

    private sealed class Wall
    {
        public string Name;
        public Axis Axis;
        public float Line;
        public float Lo, Hi;
        public bool IsDoor;

        public float MinLine => Line - Thickness * 0.5f;
        public float MaxLine => Line + Thickness * 0.5f;
        public bool IsCollinearWith(Wall other) =>
            Axis == other.Axis && Mathf.Abs(Line - other.Line) < 0.001f;
        public bool Touches(Wall other) =>
            Mathf.Abs(Hi - other.Lo) < 0.001f || Mathf.Abs(other.Hi - Lo) < 0.001f;
    }

    public static void Run()
    {
        var sb = new StringBuilder();
        var summary = new StringBuilder();

        // Generation is not seed-reproducible for room layout, so sweep a few seeds and audit every
        // building that actually produces a perpendicular interior joint.
        var seeds = new[] { 4242, 1337, 7, 99, 2024, 555, 31337, 8080 };
        var audited = 0;

        for (var s = 0; s < seeds.Length; s++)
        {
            var walls = GenerateAndCollect(seeds[s], out var path, out var failure);
            if (walls == null)
            {
                summary.Append("seed=").Append(seeds[s]).Append(" FAILED ").Append(failure).Append('\n');
                continue;
            }

            var junctions = CountPerpendicularJunctions(walls);
            summary.Append("seed=").Append(seeds[s])
                .Append(" pieces=").Append(walls.Count)
                .Append(" perpendicularJunctions=").Append(junctions).Append('\n');

            if (junctions > 0)
            {
                audited++;
                sb.Append("\n=== seed ").Append(seeds[s]).Append(" (").Append(path).Append(") ===\n");
                Dump(walls, sb);
                VerifyJoints(walls, sb);
            }

            AssetDatabase.DeleteAsset(path);
        }

        var report = new StringBuilder();
        report.Append("=== seed sweep ===\n").Append(summary);
        report.Append("\nbuildings with a perpendicular joint audited = ").Append(audited).Append('\n');
        report.Append(sb);
        Write(report);
    }

    private static List<Wall> GenerateAndCollect(int seed, out string path, out string failure)
    {
        var settings = new GeneratorSettings
        {
            BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
            UseManualGeneration = true,
            FloorCount = 1,
            GroundDoorCount = 1,
            FixedWidthCells = 6,
            FixedDepthCells = 6,
            MinRoomsPerFloor = 6,
            MaxRoomsPerFloor = 6,
            WindowChance = 0.5f,
            UseFixedRandomSeed = true,
            RandomSeed = seed,
            GenerateProxyPrefab = false,
            SkipRoofAndCeiling = true,
            KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };

        failure = null;
        path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        if (string.IsNullOrEmpty(path))
        {
            failure = "generate returned null";
            return null;
        }

        AssetDatabase.Refresh();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            failure = "reload failed";
            return null;
        }

        return Collect(prefab);
    }

    private static int CountPerpendicularJunctions(List<Wall> walls)
    {
        var count = 0;
        for (var i = 0; i < walls.Count; i++)
        for (var j = 0; j < walls.Count; j++)
        {
            if (i == j) continue;
            var a = walls[i];
            var b = walls[j];
            if (a.Axis == b.Axis) continue;
            if (b.MinLine > a.MaxLine - 0.0001f || b.MaxLine < a.MinLine + 0.0001f) continue;
            if (Mathf.Min(a.Hi, b.Hi) - Mathf.Max(a.Lo, b.Lo) > 0.0001f) count++;
        }
        return count;
    }

    private static List<Wall> Collect(GameObject prefab)
    {
        var walls = new List<Wall>();
        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.IndexOf("IntWall", System.StringComparison.Ordinal) != 0) continue;
            if (t.name.IndexOf("DoorFrame", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var alongZ = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y)) > 45f;

            walls.Add(new Wall
            {
                Name = t.name,
                Axis = alongZ ? Axis.AlongZ : Axis.AlongX,
                Line = alongZ ? p.x : p.z,
                Lo = (alongZ ? p.z : p.x) - CellSize * 0.5f,
                Hi = (alongZ ? p.z : p.x) + CellSize * 0.5f,
                IsDoor = t.name.IndexOf("_Door_", System.StringComparison.Ordinal) >= 0
            });
        }

        walls.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return walls;
    }

    private static void Dump(List<Wall> walls, StringBuilder sb)
    {
        sb.Append("\n=== interior wall pieces (thickness ").Append(Thickness.ToString("F3")).Append(") ===\n");
        foreach (var w in walls)
            sb.Append("  ").Append(w.Name.PadRight(22))
              .Append(" axis=").Append(w.Axis.ToString().PadRight(7))
              .Append(" line=").Append(w.Line.ToString("F3").PadLeft(8))
              .Append(" span=[").Append(w.Lo.ToString("F3")).Append(',')
              .Append(w.Hi.ToString("F3")).Append(']')
              .Append(w.IsDoor ? "  DOOR" : string.Empty).Append('\n');
    }

    private static void VerifyJoints(List<Wall> walls, StringBuilder sb)
    {
        sb.Append("\n=== joints ===\n");
        var notches = 0;
        var flushCaps = 0;
        var buriedCaps = 0;
        var joins = 0;

        for (var i = 0; i < walls.Count; i++)
        for (var j = 0; j < walls.Count; j++)
        {
            if (i == j) continue;
            var a = walls[i];
            var b = walls[j];
            if (a.Axis == b.Axis) continue;

            // b must straddle a's thickness band, and the two must overlap along a's own axis.
            if (b.MinLine > a.MaxLine - 0.0001f || b.MaxLine < a.MinLine + 0.0001f) continue;
            var overlap = Mathf.Min(a.Hi, b.Hi) - Mathf.Max(a.Lo, b.Lo);
            if (overlap <= 0.0001f) continue;

            joins++;
            var approachesLowEnd = b.MinLine <= a.Lo + 0.0001f;
            var approachesHighEnd = b.MaxLine >= a.Hi - 0.0001f;

            // Which end of a does b arrive at, and is a's cap on b's outer face?
            if (approachesHighEnd && !approachesLowEnd)
            {
                var exposed = Mathf.Abs(a.Hi - b.MaxLine) < 0.001f;
                if (exposed) flushCaps++; else buriedCaps++;
                sb.Append("  ").Append(a.Name).Append(" high end @").Append(a.Hi.ToString("F3"))
                  .Append(" meets ").Append(b.Name).Append(" face @")
                  .Append(b.MaxLine.ToString("F3"))
                  .Append(exposed ? "   FLUSH CAP (z-fight risk)" : "   BURIED CAP").Append('\n');
            }
            else if (approachesLowEnd && !approachesHighEnd)
            {
                var exposed = Mathf.Abs(a.Lo - b.MinLine) < 0.001f;
                if (exposed) flushCaps++; else buriedCaps++;
                sb.Append("  ").Append(a.Name).Append(" low end  @").Append(a.Lo.ToString("F3"))
                  .Append(" meets ").Append(b.Name).Append(" face @")
                  .Append(b.MinLine.ToString("F3"))
                  .Append(exposed ? "   FLUSH CAP (z-fight risk)" : "   BURIED CAP").Append('\n');
            }
        }

        // A joint's corner block is the square where both thickness bands cross at the meeting point.
        // Neither wall reached it before the fix, and an unfilled block is a floor-to-ceiling notch -
        // the crease seen from inside the room.
        sb.Append("\n=== corner blocks ===\n");
        for (var i = 0; i < walls.Count; i++)
        for (var j = 0; j < walls.Count; j++)
        {
            if (i == j) continue;
            var a = walls[i];
            var b = walls[j];
            if (a.Axis == b.Axis) continue;

            foreach (var aEnd in new[] { a.Lo, a.Hi })
            foreach (var bEnd in new[] { b.Lo, b.Hi })
            {
                if (Mathf.Abs(aEnd - b.Line) > Thickness) continue;
                if (Mathf.Abs(bEnd - a.Line) > Thickness) continue;

                var outwardA = AtLowEnd(a, aEnd) ? -1f : 1f;
                var outwardB = AtLowEnd(b, bEnd) ? -1f : 1f;
                var cornerAlongA = a.Line + outwardB * Thickness * 0.5f;
                var cornerAlongB = b.Line + outwardA * Thickness * 0.5f;

                var filledByA = Contains(a, cornerAlongA, cornerAlongB);
                var filledByB = Contains(b, cornerAlongA, cornerAlongB);
                var closed = filledByA || filledByB;

                if (!closed) notches++;
                sb.Append("  ").Append(a.Name).Append(" + ").Append(b.Name)
                  .Append("  corner=(").Append(cornerAlongA.ToString("F3")).Append(',')
                  .Append(cornerAlongB.ToString("F3")).Append(")  ")
                  .Append(closed
                      ? (filledByA ? "FILLED by first" : "FILLED by second")
                      : "*** NOTCH ***")
                  .Append('\n');
            }
        }

        // Collinear end-to-end joins inside a run.
        var collinear = 0;
        for (var i = 0; i < walls.Count; i++)
        for (var j = i + 1; j < walls.Count; j++)
        {
            if (!walls[i].IsCollinearWith(walls[j])) continue;
            if (!walls[i].Touches(walls[j])) continue;
            collinear++;
        }

        sb.Append("\nperpendicular joins examined = ").Append(joins).Append('\n');
        sb.Append("caps buried inside neighbour   = ").Append(buriedCaps).Append('\n');
        sb.Append("caps flush (z-fight risk)      = ").Append(flushCaps).Append('\n');
        sb.Append("corner blocks NOTCHED          = ").Append(notches).Append('\n');
        sb.Append("collinear end-to-end joins     = ").Append(collinear).Append('\n');
        sb.Append(notches == 0 && flushCaps == 0
            ? "VERDICT: every joint is filled and every cap is buried.\n"
            : "VERDICT: joints still need work.\n");
    }

    private static bool AtLowEnd(Wall wall, float end) =>
        Mathf.Abs(end - wall.Lo) <= Mathf.Abs(end - wall.Hi);

    /// <summary>True when the point (alongA, alongB) lies inside this wall's thickness band and span.</summary>
    private static bool Contains(Wall wall, float alongA, float alongB)
    {
        // alongA is an X coordinate, alongB a Z coordinate, for both axes of wall.
        return wall.Axis == Axis.AlongX
            ? alongA >= wall.Lo - 0.0001f && alongA <= wall.Hi + 0.0001f
              && alongB >= wall.MinLine - 0.0001f && alongB <= wall.MaxLine + 0.0001f
            : alongB >= wall.Lo - 0.0001f && alongB <= wall.Hi + 0.0001f
              && alongA >= wall.MinLine - 0.0001f && alongA <= wall.MaxLine + 0.0001f;
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-interior-joints.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeInteriorWallJoints] wrote " + outPath + "\n" + sb);
    }
}
