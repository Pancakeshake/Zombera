using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.BuildingSystem;

public static class CornerSeatProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset");
        var session = RoomPropPlacementTool.Stage(
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/Residential_1_Bedroom_4x3.prefab",
            RoomPropPlacementTool.DefaultCellSize, true, out _);
        if (session == null) return "stage failed";

        RoomScan.RoomCandidate kitchen = null;
        foreach (var r in session.Rooms)
            if (r.RoomName != null && r.RoomName.StartsWith("Kitchen")) kitchen = r;

        var request = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, true, 0);
        var runs = RoomPropPlacer.BuildWallRuns(request.Interior);
        var root = session.Root.transform;

        // Which corners does the rotation/notch engine actually accept, and with what rotation?
        for (var corner = 0; corner < 4; corner++)
        {
            var rightHalf = corner == 1 || corner == 2;
            var topHalf = corner >= 2;
            var zWallId = topHalf ? 2 : 0;
            var xWallId = rightHalf ? 1 : 3;
            var zRun = runs[zWallId];
            var xRun = runs[xWallId];

            var ok = RoomPropPlacer.CornerUnitRotation(zRun.InwardNormal, xRun.InwardNormal,
                out var rot, out var backOn);
            var notch = ok && RoomPropPlacer.NotchFacesIntoRoom(rot, zRun.InwardNormal, xRun.InwardNormal);
            sb.AppendLine($"corner {corner}: rotationOk={ok} backOn={backOn} notchInRoom={notch} " +
                          $"yaw={rot.eulerAngles.y:F1} zWall={zWallId} xWall={xWallId}");
            if (!ok || !notch) continue;

            // Build it: seat the unit so its back face is on the back wall and its other wall face on the other
            // wall, then measure both faces against the wall planes.
            var prefab = ResolveCorner(palette);
            if (prefab == null) { sb.AppendLine("  no corner prefab"); continue; }

            var go = Object.Instantiate(prefab, session.Root.transform);
            go.name = "CornerProbe_" + corner;
            go.transform.rotation = rot;

            var backRun = backOn == RoomPropPlacer.CornerBackWall.AlongZ ? zRun : xRun;
            var otherRun = backOn == RoomPropPlacer.CornerBackWall.AlongZ ? xRun : zRun;

            // Local box, measured at identity: origin sits at the box minX/maxZ corner.
            var localBack = new Vector3(0f, 0f, 0.5470f);
            var localOther = new Vector3(0.7805f, 0f, 0f);

            var outward = new Vector3(backRun.InwardNormal.x, 0f, backRun.InwardNormal.y);
            var otherOut = new Vector3(otherRun.InwardNormal.x, 0f, otherRun.InwardNormal.y);

            // The wall FACE plane, in room-local terms: wallCoord is the off-axis coordinate of the run.
            var cornerX = rightHalf ? request.Interior.xMax : request.Interior.xMin;
            var cornerZ = topHalf ? request.Interior.yMax : request.Interior.yMin;
            var wallPoint = new Vector3(cornerX - outward.x * 0.0001f, 0f, cornerZ - outward.z * 0.0001f);

            // Put the back FACE on the back wall plane, and the other wall face on the other wall plane.
            var backFaceWorld = go.transform.TransformPoint(localBack);
            go.transform.position += wallPoint - backFaceWorld;

            var otherFaceWorld = go.transform.TransformPoint(localOther);
            var otherWallPlanePoint = new Vector3(cornerX, 0f, cornerZ);
            var toOther = Vector3.Dot(otherFaceWorld - otherWallPlanePoint, otherOut);
            go.transform.position -= otherOut * toOther;

            var box = Bounds(go);
            var backFace = go.transform.TransformPoint(localBack);
            var otherFace = go.transform.TransformPoint(localOther);
            sb.AppendLine($"   placed: box x {box.min.x:F3}..{box.max.x:F3} z {box.min.z:F3}..{box.max.z:F3}");
            sb.AppendLine($"   back face world ({backFace.x:F3},{backFace.z:F3})  " +
                          $"gap to back wall {GapToWall(backFace, backRun, request, topHalf, rightHalf, true):F4}");
            sb.AppendLine($"   other face world ({otherFace.x:F3},{otherFace.z:F3})  " +
                          $"gap to other wall {GapToWall(otherFace, otherRun, request, topHalf, rightHalf, false):F4}");
        }
        return sb.ToString();
    }

    private static float GapToWall(Vector3 p, WallRun run, in RoomPlacementRequest req, bool top, bool right, bool isBack)
    {
        // distance from the point to the wall plane, along the wall inward normal
        var inward = new Vector3(run.InwardNormal.x, 0f, run.InwardNormal.y);
        var planeCoord = run.WallCoord;
        var pCoord = run.RunsAlongX ? p.z : p.x;
        return (pCoord - planeCoord) * (run.RunsAlongX ? 1f : 1f);
    }

    private static Bounds Bounds(GameObject go)
    {
        var b = new Bounds();
        var any = false;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    private static GameObject ResolveCorner(RoomPropPalette palette)
    {
        foreach (var e in palette.entries)
            if (e.prefabName != null && e.prefabName.Contains("CabinetBase_ACorner01"))
                return RoomPropPlacementTool.ResolveProp(palette, e.prefabName, e.guid);
        return null;
    }
}
