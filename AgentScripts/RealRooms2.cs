using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RealRooms2
{
    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/Residential_1_Bedroom_4x3.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6_2.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset");

        foreach (var path in Paths)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null) { sb.AppendLine($"{path}: stage failed"); continue; }

            sb.AppendLine();
            sb.AppendLine($"=== {System.IO.Path.GetFileNameWithoutExtension(path)} " +
                          $"({session.Rooms.Count} rooms)");
            foreach (var r in session.Rooms)
                sb.AppendLine($"   room '{r.RoomName}' {r.Interior.width:F2} x {r.Interior.height:F2} m " +
                              $"doors {r.Doorways.Count} windows {r.Windows.Count}");

            RoomScan.RoomCandidate kitchen = null;
            foreach (var r in session.Rooms)
                if (r.RoomName != null && r.RoomName.StartsWith("Kitchen")) { kitchen = r; break; }
            if (kitchen == null) { sb.AppendLine("   no kitchen"); continue; }

            var req = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, true, 0);
            var corners = RoomPropPlacer.FindFittedCorners(req);
            var shapes = RoomPropPlacer.PlanShapes(req, 0.4207f, -0.01f);
            sb.AppendLine($"   KITCHEN {req.Interior.width:F2} x {req.Interior.height:F2} m  " +
                          $"doors {req.Doorways.Count}  blockedWalls {req.BlockedWalls}  corners {corners.Count}");
            sb.Append("   shapes offered:");
            foreach (var s in shapes) sb.Append($" [{s.Kind} {s.TotalRun:F2}m]");
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
