// Measures the island: how often the 50% draw gives one, which rooms are deep enough to take one, how many
// stools the bar seats and whether any of it collides with the run.
//
// The room-depth arithmetic is the interesting part of this feature, because it refuses far more often than it
// builds: a bar needs the run, a working aisle, the island and a seating strip across the room, which is 3.20 m
// and more than two of the three shipped kitchens are deep.
//
// Read-only. Writes artifacts/kitchen-island.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class KitchenIslandProbe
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
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string OutFile = "artifacts/kitchen-island.txt";

    private static readonly int[] Seeds = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

    /// <summary>Mating sockets interpenetrate 10 mm; a stool 50 mm clear of the bar is by design.</summary>
    private const float Joint = 0.012f;

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! palette not found";

        var authored = palette.randomiseLayout;
        palette.randomiseLayout = true;

        sb.AppendLine("== KITCHEN ISLAND ==");
        sb.AppendLine();

        var builtTotal = 0;
        var drawnTotal = 0;

        foreach (var (name, path) in Buildings)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null)
            {
                sb.AppendLine($"=== {name}: STAGE FAILED ===");
                continue;
            }

            RoomScan.RoomCandidate kitchen = null;
            foreach (var r in session.Rooms)
                if (r.RoomName != null && r.RoomName.StartsWith("Kitchen"))
                {
                    kitchen = r;
                    break;
                }

            if (kitchen == null)
            {
                sb.AppendLine($"=== {name}: no kitchen ===");
                continue;
            }

            var request = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, true, 0);
            var across = Mathf.Min(request.Interior.width, request.Interior.height);

            sb.AppendLine($"=== {name} — kitchen {request.Interior.width:F2} x " +
                          $"{request.Interior.height:F2} m (across {across:F2} m) ===");

            for (var seed = 0; seed < Seeds.Length; seed++)
            {
                var result = RoomPropPlacementTool.Place(session, kitchen, palette, true, seed);
                if (!result.Ok)
                {
                    sb.AppendLine($"   seed {seed,-2}: EMPTY — {result.Reason}");
                    continue;
                }

                var report = ReadIfPresent("artifacts/kitchen-shaped.txt");
                var islandLine = Line(report, "island:");
                var noIsland = Line(report, "no island");
                var stools = Line(report, "stool");

                var hasIsland = islandLine != null;
                if (hasIsland)
                    builtTotal++;
                else if (noIsland != null && noIsland.Contains("the draw"))
                    drawnTotal++;

                var folder = RoomPropPlacementTool.FindRoomFolder(session, kitchen);
                var chairs = folder == null ? "-" : ChairNames(folder);
                var clash = folder == null ? null : Clash(folder, kitchen, request);

                sb.AppendLine($"   seed {seed,-2}: island {(hasIsland ? "YES" : "no ")}  " +
                              $"placed {result.Placed,-3} chairs [{chairs}]" +
                              (hasIsland ? $"  | {Clean(islandLine)}" : string.Empty));
                if (stools != null)
                    sb.AppendLine($"             | {Clean(stools)}");
                if (noIsland != null && !hasIsland)
                    sb.AppendLine($"             | {Clean(noIsland)}");
                if (clash != null)
                    sb.AppendLine($"   !! seed {seed}: {clash}");
            }

            sb.AppendLine();
        }

        sb.AppendLine($"islands built: {builtTotal} of {Seeds.Length * Buildings.Length} placements; " +
                      $"{drawnTotal} refused by the seed's own 50% draw");
        palette.randomiseLayout = authored;

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>Any two pieces sharing floor space deeper than one joint, which is the collision that matters.</summary>
    private static string Clash(Transform folder, RoomScan.RoomCandidate room, in RoomPlacementRequest request)
    {
        var boxes = new List<(string Name, Bounds Box)>(64);
        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            var world = new Bounds();
            var any = false;
            foreach (var r in child.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { world = r.bounds; any = true; }
                else world.Encapsulate(r.bounds);
            }

            // Floor-standing only: a wall cupboard over a base unit, a hob on one and a basin in one are all
            // designed overlaps, and so is the canopy rising behind the cupboard line.
            if (any && world.min.y <= room.FloorY + 0.05f)
                boxes.Add((child.name, world));
        }

        for (var a = 0; a < boxes.Count; a++)
            for (var b = a + 1; b < boxes.Count; b++)
            {
                var dx = Mathf.Min(boxes[a].Box.max.x, boxes[b].Box.max.x) -
                         Mathf.Max(boxes[a].Box.min.x, boxes[b].Box.min.x);
                var dz = Mathf.Min(boxes[a].Box.max.z, boxes[b].Box.max.z) -
                         Mathf.Max(boxes[a].Box.min.z, boxes[b].Box.min.z);
                if (dx > Joint && dz > Joint)
                    return $"'{boxes[a].Name}' and '{boxes[b].Name}' share floor space " +
                           $"{dx * 1000f:F0} x {dz * 1000f:F0} mm";
            }

        return null;
    }

    /// <summary>
    ///     The stools present, by prefab name — the height test is what decides which chairs these are, so the
    ///     names are the evidence that it picked the tall ones.
    /// </summary>
    private static string ChairNames(Transform folder)
    {
        var names = new List<string>(4);
        for (var i = 0; i < folder.childCount; i++)
        {
            var name = folder.GetChild(i).name;
            if (name.IndexOf("Chair", System.StringComparison.OrdinalIgnoreCase) >= 0)
                names.Add(name.Replace(" Variant", string.Empty));
        }

        return names.Count == 0 ? "none" : string.Join(",", names);
    }

    private static string Line(string text, string fragment)
    {
        if (text == null)
            return null;

        foreach (var line in text.Split('\n'))
            if (line.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return line.Trim();

        return null;
    }

    private static string Clean(string line) => line == null ? "-" : line.TrimStart(' ', '|');

    private static string ReadIfPresent(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
}
