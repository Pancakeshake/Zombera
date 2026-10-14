// Why a hallway dresser faces the wall: compares the FRONT DATUM of the hallway's entries against the bedroom's,
// and against the geometry itself.
//
// `frontIsNegativeZ` is what decides whether `FacingYaw` turns a prop through 180 degrees, so a prop whose flag is
// wrong is seated in the right place and facing the wrong way — exactly the report. The flag is meant to be a
// MEASUREMENT, so this states the measurement alongside it rather than trusting either.
//
// Read-only. Writes artifacts/hallway-facing.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class CheckHallwayFacing
{
    private const string HallwayPalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Hallway_RoomPropPalette.asset";

    private const string BedroomPalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/hallway-facing.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        var hallway = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(HallwayPalettePath);
        var bedroom = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(BedroomPalettePath);

        sb.AppendLine("== HALLWAY FACING ==");
        sb.AppendLine();
        sb.AppendLine("hallway entries:");
        Dump(sb, hallway, null);

        sb.AppendLine();
        sb.AppendLine("bedroom DRESSER/BOOKCASE entries, for comparison:");
        Dump(sb, bedroom, "Dresser");
        Dump(sb, bedroom, "Bookcase");

        // The geometric question the flag is supposed to answer: which way do the drawers face? A dresser's front
        // is where its drawer fronts are, and those sit FORWARD of the carcass — so the side of the bounding box
        // that carries the sub-mesh with the most separate Z planes is the front. Reported as the raw extents, so
        // the number can be read rather than a verdict trusted.
        sb.AppendLine();
        sb.AppendLine("hallway geometry, in prefab-local space (depth is local Z):");
        if (hallway != null)
            foreach (var entry in hallway.entries)
                Report(sb, entry);

        Write(sb);
        return sb.ToString();
    }

    private static void Dump(StringBuilder sb, RoomPropPalette palette, string prefix)
    {
        if (palette == null)
        {
            sb.AppendLine("    !! palette missing");
            return;
        }

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null)
                continue;

            if (prefix != null && !entry.prefabName.StartsWith(prefix, System.StringComparison.Ordinal))
                continue;

            sb.AppendLine($"    {entry.prefabName,-42} role={entry.role,-9} " +
                          $"frontIsNegativeZ={(entry.frontIsNegativeZ ? 1 : 0)} " +
                          $"minDepth={entry.minDepth,7:F3} maxDepth={entry.maxDepth,7:F3} " +
                          $"behind={entry.behindPivot,6:F3}");
        }
    }

    /// <summary>The prefab's own extents on each axis, plus where its geometry sits relative to the pivot.</summary>
    private static void Report(StringBuilder sb, RoomPropPaletteEntry entry)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            AssetDatabase.GUIDToAssetPath(entry.guid));

        if (prefab == null)
        {
            var found = RoomPropPlacementTool.ResolveProp(null, entry.prefabName, entry.guid);
            prefab = found;
        }

        if (prefab == null)
        {
            sb.AppendLine($"    {entry.prefabName}: !! not found");
            return;
        }

        var has = false;
        var total = new Bounds();

        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            var matrix = prefab.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            var local = renderer.localBounds;
            var centre = matrix.MultiplyPoint3x4(local.center);
            var e = local.extents;

            var size = new Vector3(
                AbsAxis(matrix, e, 0), AbsAxis(matrix, e, 1), AbsAxis(matrix, e, 2));
            var box = new Bounds(centre, size * 2f);

            if (!has) { total = box; has = true; }
            else total.Encapsulate(box);
        }

        if (!has)
        {
            sb.AppendLine($"    {entry.prefabName}: no geometry");
            return;
        }

        // THE DRAWER TEST. A dresser's front carries its drawer faces and handles, so its silhouette against the
        // depth axis is BUSIER on the front: more distinct mesh vertices sit near the front face than the back one.
        // Vertex counts either side of the pivot are the cheapest form of that, and they need no material data.
        var verts = VertexSides(prefab, out var back, out var front);

        sb.AppendLine($"    {entry.prefabName,-42} " +
                      $"size=({total.size.x:F3},{total.size.y:F3},{total.size.z:F3}) " +
                      $"z=[{total.min.z:F3}..{total.max.z:F3}] " +
                      $"verts z<0:{back} z>0:{front} {verts}");
    }

    private static string VertexSides(GameObject prefab, out int back, out int front)
    {
        back = 0;
        front = 0;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var matrix = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;

            foreach (var vertex in mesh.vertices)
            {
                var local = matrix.MultiplyPoint3x4(vertex);
                if (local.z < 0f) back++;
                else front++;
            }
        }

        return back == 0 && front == 0 ? "(no mesh vertices)" : string.Empty;
    }

    private static float AbsAxis(Matrix4x4 matrix, Vector3 extents, int axis)
    {
        var x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        var y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        var z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
        return Mathf.Abs(x[axis]) + Mathf.Abs(y[axis]) + Mathf.Abs(z[axis]);
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
