using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class CornerProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset");
        if (palette == null) return "palette not found";

        var session = RoomPropPlacementTool.Stage(
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/Residential_1_Bedroom_4x3.prefab",
            RoomPropPlacementTool.DefaultCellSize, true, out var msg);
        if (session == null) return "stage failed: " + msg;

        RoomScan.RoomCandidate kitchen = null;
        foreach (var r in session.Rooms)
            if (r.RoomName != null && r.RoomName.StartsWith("Kitchen")) kitchen = r;
        if (kitchen == null) return "no kitchen";

        var request = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, true, 0);
        sb.AppendLine($"kitchen interior {request.Interior.width:F3} x {request.Interior.height:F3}");

        var corners = RoomPropPlacer.FindFittedCorners(request);
        sb.AppendLine($"FIND FITTED CORNERS -> {corners.Count}");
        foreach (var c in corners)
            sb.AppendLine($"   backWall {c.BackWallId} otherWall {c.OtherWallId} backOn {c.BackOn} " +
                          $"point ({c.CornerPoint.x:F3},{c.CornerPoint.y:F3}) " +
                          $"backArm {c.BackArmLength:F3} otherArm {c.OtherArmLength:F3}");

        if (corners.Count == 0)
        {
            // say WHY: show each corner's arm lengths
            var runs = RoomPropPlacer.BuildWallRuns(request.Interior);
            for (var i = 0; i < runs.Count; i++)
                sb.AppendLine($"   wall {i} len {runs[i].Length:F3} alongX {runs[i].RunsAlongX} " +
                              $"inward ({runs[i].InwardNormal.x:F2},{runs[i].InwardNormal.y:F2})");
            var span = RoomPropPlacer.DefaultCornerSpan;
            sb.AppendLine($"   corner span {span:F3}, min arm {RoomPropPlacer.DefaultMinArmLength:F3} " +
                          $"=> walls must be >= {span + RoomPropPlacer.DefaultMinArmLength:F3} m");
        }

        // The prefab itself, in its own frame, so the face offsets are known rather than assumed.
        GameObject corner = null;
        foreach (var e in palette.entries)
            if (e.prefabName != null && e.prefabName.Contains("CabinetBase_ACorner01"))
            {
                corner = RoomPropPlacementTool.ResolveProp(palette, e.prefabName, e.guid);
                break;
            }

        if (corner == null) { sb.AppendLine("could not resolve a corner prefab"); return sb.ToString(); }

        var inst = Object.Instantiate(corner);
        var box = new Bounds();
        var any = false;
        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = r.bounds; any = true; }
            else box.Encapsulate(r.bounds);
        }
        var o = inst.transform.position;
        sb.AppendLine($"corner prefab at identity: box x {box.min.x:F4}..{box.max.x:F4} " +
                      $"z {box.min.z:F4}..{box.max.z:F4}  origin {o.ToString("F3")}");
        sb.AppendLine($"   so in LOCAL terms: minX-origin {box.min.x - o.x:F4}, maxZ-origin {box.max.z - o.z:F4}, " +
                      $"minZ-origin {box.min.z - o.z:F4}, maxX-origin {box.max.x - o.x:F4}");
        Object.DestroyImmediate(inst);
        return sb.ToString();
    }
}
