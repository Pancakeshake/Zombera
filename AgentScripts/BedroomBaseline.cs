// What a bedroom currently receives, room by room and seed by seed: the prop count, the mix of beds / drawers /
// closets, and whether the room got a large bed or a cot.
//
// This is the baseline the requirements are measured against — at least one large bed per bedroom, an optional
// cot, and a 15-prop budget.
//
// Read-only. Writes artifacts/bedroom-baseline.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BedroomBaseline
{
    private static readonly (string Name, string Path)[] Buildings =
    {
        ("4x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
                "Residential_1_Bedroom_4x3.prefab"),
        ("3x5", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/" +
                "Residential_1_Bedroom_3x5.prefab"),
        ("4x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
                "Residential_1_Bedroom_4x6_2.prefab"),
    };

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bedroom-baseline.txt";

    private static readonly int[] Seeds = { 0, 1, 2, 3 };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return "!! no bedroom palette";

        sb.AppendLine("== BEDROOM BASELINE ==");
        sb.AppendLine($"palette: fittedRun={palette.fittedRun} randomiseLayout={palette.randomiseLayout} " +
                      $"entries={palette.entries.Count} maxAccessories={palette.maxAccessories} " +
                      $"optionalRoles={palette.optionalRoles}");
        sb.AppendLine();

        foreach (var (name, path) in Buildings)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null)
            {
                sb.AppendLine($"=== {name}: STAGE FAILED ===");
                continue;
            }

            var bedrooms = new List<RoomScan.RoomCandidate>();
            foreach (var room in session.Rooms)
                if (room.RoomName != null && room.RoomName.StartsWith("Bedroom"))
                    bedrooms.Add(room);

            sb.AppendLine($"=== {name} — {bedrooms.Count} bedroom(s), {session.Rooms.Count} room(s) total ===");

            foreach (var bedroom in bedrooms)
            {
                var request = RoomPropPlacementTool.BuildRequestForDiagnostics(bedroom, palette, true, 0);
                sb.AppendLine($"  {bedroom.RoomName}: {request.Interior.width:F2} x {request.Interior.height:F2} m");

                for (var seed = 0; seed < Seeds.Length; seed++)
                {
                    var result = RoomPropPlacementTool.Place(session, bedroom, palette, true, seed);
                    if (!result.Ok)
                    {
                        sb.AppendLine($"     seed {seed}: EMPTY — {result.Reason}");
                        continue;
                    }

                    var folder = RoomPropPlacementTool.FindRoomFolder(session, bedroom);
                    var names = folder == null ? new List<string>() : ChildNames(folder);
                    sb.AppendLine($"     seed {seed}: {result.Placed,3} prop(s)  " +
                                  $"beds={Count(names, "bed")} drawers={Count(names, "drawer")} " +
                                  $"closets={Count(names, "closet")} other={Count(names, "other")}" +
                                  $"  largeBed={(Has(names, "Bed_Large") ? "YES" : "no ")}" +
                                  $" cot={(Has(names, "Cot_") ? "YES" : "no ")}");
                }
            }

            sb.AppendLine();
        }

        Write(sb);
        return sb.ToString();
    }

    private static List<string> ChildNames(Transform folder)
    {
        var names = new List<string>(64);
        for (var i = 0; i < folder.childCount; i++)
            names.Add(folder.GetChild(i).name);

        return names;
    }

    private static int Count(List<string> names, string kind)
    {
        var n = 0;
        foreach (var name in names)
            if (Kind(name) == kind)
                n++;

        return n;
    }

    private static bool Has(List<string> names, string fragment)
    {
        foreach (var name in names)
            if (name.StartsWith(fragment, System.StringComparison.Ordinal))
                return true;

        return false;
    }

    private static string Kind(string name)
    {
        if (name.StartsWith("Bed_Large", System.StringComparison.Ordinal) ||
            name.StartsWith("Bed_Single", System.StringComparison.Ordinal) ||
            name.StartsWith("Bed_Bunk", System.StringComparison.Ordinal) ||
            name.StartsWith("Bed_Framed", System.StringComparison.Ordinal) ||
            name.StartsWith("Bed_Makeshift", System.StringComparison.Ordinal) ||
            name.StartsWith("AirBed", System.StringComparison.Ordinal) ||
            name.StartsWith("Cot_", System.StringComparison.Ordinal) ||
            name.StartsWith("Mattress", System.StringComparison.Ordinal))
            return "bed";

        if (name.StartsWith("Lowboy", System.StringComparison.Ordinal) ||
            name.StartsWith("Chest", System.StringComparison.Ordinal) ||
            name.StartsWith("Tallboy", System.StringComparison.Ordinal) ||
            name.StartsWith("Dresser", System.StringComparison.Ordinal) ||
            name.StartsWith("Drawer", System.StringComparison.Ordinal))
            return "drawer";

        if (name.StartsWith("Armoire", System.StringComparison.Ordinal) ||
            name.StartsWith("Wardrobe", System.StringComparison.Ordinal) ||
            name.StartsWith("Locker", System.StringComparison.Ordinal) ||
            name.StartsWith("Linen", System.StringComparison.Ordinal) ||
            name.StartsWith("Hutch", System.StringComparison.Ordinal) ||
            name.StartsWith("Broom", System.StringComparison.Ordinal) ||
            name.StartsWith("Etagere", System.StringComparison.Ordinal) ||
            name.StartsWith("Bookcase", System.StringComparison.Ordinal))
            return "closet";

        return "other";
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
