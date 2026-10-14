using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RealRooms
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset");

        // every building prefab with a Kitchen room, scanned
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/02_Shared/Prefabs/Building" });
        sb.AppendLine($"building prefabs found: {guids.Length}");

        var seen = 0;
        foreach (var g in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null) continue;

            RoomScan.RoomCandidate kitchen = null;
            foreach (var r in session.Rooms)
                if (r.RoomName != null && r.RoomName.StartsWith("Kitchen")) { kitchen = r; break; }

            if (kitchen == null) continue;
            seen++;

            var req = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, true, 0);
            var runs = RoomPropPlacer.BuildWallRuns(req.Interior);
            var corners = RoomPropPlacer.FindFittedCorners(req);
            var shapes = RoomPropPlacer.PlanShapes(req, 0.4207f, -0.01f);

            sb.AppendLine();
            sb.AppendLine($"{System.IO.Path.GetFileNameWithoutExtension(path)}");
            sb.AppendLine($"   kitchen interior {req.Interior.width:F2} x {req.Interior.height:F2} m  " +
                          $"doors {req.Doorways.Count}  blockedWalls {req.BlockedWalls}");
            for (var i = 0; i < runs.Count; i++)
            {
                var has = RoomPropPlacer.TryGetFreeInterval(runs[i], req.Doorways, req.DoorBand,
                    out var f, out var t);
                sb.AppendLine($"     wall {i}: len {runs[i].Length:F2} free {(has ? t - f : runs[i].Length):F2}" +
                              $"{(RoomPropPlacer.IsWallReserved(req.BlockedWalls, runs[i].Id) ? "  RESERVED" : "")}");
            }
            sb.Append($"   corners {corners.Count}  shapes offered:");
            foreach (var s in shapes) sb.Append($" [{s.Kind} {s.TotalRun:F2}m]");
            sb.AppendLine();
            if (seen >= 6) break;
        }

        if (seen == 0) sb.AppendLine("no prefab with a Kitchen room was found");
        return sb.ToString();
    }
}
