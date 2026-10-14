// WHICH SIDE IS EACH CORNER'S BACK ACTUALLY ON?
//
// The socket names are a convention and a convention can drift from the geometry under it - this joint has
// already been got wrong twice by trusting a name. A sofa corner's footprint is not a plain square: it has a
// back rail running along TWO of its four sides, and those two sides ARE its handedness. Everything else
// (which socket is called Left, which way it faces) is derived from that.
//
// So this prints the piece itself: a top-down HEIGHT MAP of the mesh in prefab space, plus the tallest vertex
// found in each of the four edge bands. The two tall sides are the back; the other two are the open ends where
// the run and the return join. No naming, no convention, just the shape.
//
// Writes artifacts/corner-handedness.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CornerHandedness
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private const int Grid = 18;

    private static readonly string[] Targets =
    {
        "Left_Corner_082x082x071_White_d",     // the white LEFT, confirmed correct in the L layouts
        "Right_Corner_082x082x071_White",      // the white RIGHT
        "Right_Corner_070x069x080_Orange_b",   // the brown RIGHT - the piece L6 uses
        "Left_Corner_070x069x080_Orange",      // the brown LEFT, freshly baked
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);

        foreach (var name in Targets)
            Inspect(name, report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/corner-handedness.txt", report.ToString());
        return "wrote artifacts/corner-handedness.txt\n" + report;
    }

    private static void Inspect(string name, StringBuilder report)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{name}.prefab");
        if (prefab == null)
        {
            report.AppendLine($"== {name}: NOT FOUND");
            return;
        }

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        try
        {
            var filter = instance.GetComponentInChildren<MeshFilter>(true);
            var matrix = instance.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var verts = filter.sharedMesh.vertices;

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (var i = 0; i < verts.Length; i++)
            {
                verts[i] = matrix.MultiplyPoint3x4(verts[i]);
                min = Vector3.Min(min, verts[i]);
                max = Vector3.Max(max, verts[i]);
            }

            var size = max - min;
            report.AppendLine($"== {name}");
            report.AppendLine($"   x[{min.x:F3},{max.x:F3}] z[{min.z:F3},{max.z:F3}] " +
                              $"width {size.x:F3} depth {size.z:F3} height {size.y:F3}");
            report.AppendLine($"   map: rows are +Z (back) at the top down to -Z (front); " +
                              $"cols are -X (west) at the left to +X (east). digit = height/10 mm");

            PrintMap(verts, min, size, report);
            PrintBands(verts, min, max, size, report);
            report.AppendLine();
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    /// <summary>Top-down map of the tallest vertex in each cell — the back rail draws itself as the high band.</summary>
    private static void PrintMap(Vector3[] verts, Vector3 min, Vector3 size, StringBuilder report)
    {
        var top = new float[Grid, Grid];

        foreach (var v in verts)
        {
            var cx = Cell(v.x, min.x, size.x);
            var cz = Cell(v.z, min.z, size.z);
            if (cx < 0 || cz < 0)
                continue;

            top[cz, cx] = Mathf.Max(top[cz, cx], v.y);
        }

        for (var row = Grid - 1; row >= 0; row--)
        {
            var line = new StringBuilder(Grid + 8);
            line.Append("   ");
            for (var col = 0; col < Grid; col++)
            {
                var h = top[row, col];
                line.Append(h <= 0.001f ? '.' : (char)('0' + Mathf.Clamp(Mathf.RoundToInt(h * 100f), 0, 9)));
            }

            report.AppendLine(line.ToString());
        }
    }

    private static int Cell(float value, float origin, float span)
    {
        if (span <= 1e-5f)
            return -1;

        var t = (value - origin) / span;
        if (t < 0f)
            t = 0f;
        if (t > 0.9999f)
            t = 0.9999f;

        return Mathf.FloorToInt(t * Grid);
    }

    /// <summary>The tallest vertex in each of the four 20% edge bands. The two tall sides are the backs.</summary>
    private static void PrintBands(Vector3[] verts, Vector3 min, Vector3 max, Vector3 size, StringBuilder report)
    {
        var west = 0f;
        var east = 0f;
        var north = 0f;
        var south = 0f;

        foreach (var v in verts)
        {
            if (v.x <= min.x + size.x * 0.2f)
                west = Mathf.Max(west, v.y);
            if (v.x >= max.x - size.x * 0.2f)
                east = Mathf.Max(east, v.y);
            if (v.z >= max.z - size.z * 0.2f)
                north = Mathf.Max(north, v.y);
            if (v.z <= min.z + size.z * 0.2f)
                south = Mathf.Max(south, v.y);
        }

        report.AppendLine($"   tallest vertex by band:  WEST(-X) {west:F3}   EAST(+X) {east:F3}   " +
                          $"NORTH(+Z) {north:F3}   SOUTH(-Z) {south:F3}");
        report.AppendLine($"   BACK RAIL ON: {(west > east ? "-X (west)" : "+X (east)")} and " +
                          $"{(north > south ? "+Z (north)" : "-Z (south)")}");
    }
}
