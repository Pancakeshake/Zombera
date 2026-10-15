// Counts the rooms in the staged building BEFORE and AFTER grouping, so "one room counted as two" is a
// number rather than an impression.
//
// Read-only. Writes artifacts/room-count.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Data;
using Zombera.Editor;

public static class CheckRoomCount
{
    public static string Run()
    {
        var report = new StringBuilder(4096);
        var scene = SceneManager.GetActiveScene();

        GameObject staged = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name.EndsWith("_Stage", System.StringComparison.Ordinal))
            {
                staged = root;
                break;
            }
        }

        if (staged == null)
            return Fail("no staged building (no root ending in '_Stage') in the open scene", report);

        report.AppendLine($"staged: {staged.name}");

        // RAW VOLUMES — one per RECTANGLE, so a decomposed room contributes several.
        var volumes = staged.GetComponentsInChildren<RoomVolume>(true);
        report.AppendLine($"RoomVolume components: {volumes.Length}");

        var rawGroups = new Dictionary<string, List<string>>(8);
        foreach (var v in volumes)
        {
            if (v == null)
                continue;

            var key = $"{v.roomName} L{v.floorIndex}";
            if (!rawGroups.TryGetValue(key, out var list))
            {
                list = new List<string>(2);
                rawGroups[key] = list;
            }

            list.Add($"x[{v.boundsMin.x:F2},{v.boundsMax.x:F2}] z[{v.boundsMin.z:F2},{v.boundsMax.z:F2}]");
        }

        report.AppendLine();
        report.AppendLine("volumes grouped by room name — more than one line each means a DECOMPOSED room:");
        foreach (var group in rawGroups)
            foreach (var rect in group.Value)
                report.AppendLine($"    {group.Key,-18} {rect}");

        // WHAT THE SCANNER NOW RETURNS.
        var rooms = RoomScan.FindRooms(staged, RoomPropPlacementTool.DefaultCellSize);
        report.AppendLine();
        report.AppendLine($"RoomScan.FindRooms: {rooms.Count} room(s)");

        foreach (var room in rooms)
            report.AppendLine($"    {room.Label,-22} {room.Interior.width:F1} x {room.Interior.height:F1} m   " +
                              $"{room.CellsX} x {room.CellsZ} cells   openings " +
                              $"{room.Doorways.Count} door(s), {room.Windows.Count} window(s)");

        report.AppendLine();
        report.AppendLine($"SUMMARY {volumes.Length} volume(s) -> {rooms.Count} room(s).");

        File.WriteAllText("artifacts/room-count.txt", report.ToString());
        return report.ToString();
    }

    private static string Fail(string why, StringBuilder report)
    {
        report.AppendLine($"STOPPED: {why}");
        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/room-count.txt", report.ToString());
        return report.ToString();
    }
}
