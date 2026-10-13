using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints the XZ footprint of a prop from its MESH VERTICES, so its shape can be seen rather than inferred
///     from a bounding box.
/// </summary>
/// <remarks>
///     <para>
///     A BOX CANNOT TELL A BATH FROM A CORNER BATH. Every tub here reports the same kind of run x depth
///     rectangle, so the placer treats them all as straight units to be seated on one wall — which is wrong for
///     a corner unit with two flat sides and a curved front, and no extent would ever reveal it.
///     </para>
///     <para>
///     The occupancy grid shows the outline; the EDGE COVERAGE then says which sides are flat. A flat side has
///     geometry along its whole length, a curved one only near its ends.
///     </para>
/// </remarks>
public static class MeasurePropShape
{
    private const int Cells = 20;

    /// <summary>How close to an edge geometry must reach to count as standing on that side.</summary>
    private const float EdgeBand = 0.05f;

    private static readonly string[] Props =
    {
        "Assets/02_Shared/Prefabs/Props/Bathroom/BathTub06.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/BathTub03.prefab",
        "Assets/02_Shared/Prefabs/Props/Bathroom/BathTub04.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        foreach (var path in Props)
            Append(sb, path);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var name = System.IO.Path.GetFileNameWithoutExtension(path);

        if (prefab == null)
        {
            sb.AppendLine($"{name}: MISSING");
            return;
        }

        var points = VerticesInLocalXz(prefab, out var count);
        if (count == 0)
        {
            sb.AppendLine($"{name}: no mesh vertices");
            return;
        }

        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;
        for (var i = 0; i < count; i++)
        {
            minX = Mathf.Min(minX, points[i].x);
            maxX = Mathf.Max(maxX, points[i].x);
            minZ = Mathf.Min(minZ, points[i].y);
            maxZ = Mathf.Max(maxZ, points[i].y);
        }

        sb.AppendLine();
        sb.AppendLine($"{name}   {count} vertices   " +
                      $"x=[{minX:F3}..{maxX:F3}]  z=[{minZ:F3}..{maxZ:F3}]   " +
                      $"({maxX - minX:F2} x {maxZ - minZ:F2} m)");
        sb.AppendLine($"    pivot sits at x={-minX / (maxX - minX):P0} of the width, " +
                      $"z={-minZ / (maxZ - minZ):P0} of the depth");

        // Occupancy, so the outline is visible. Rows run from maxZ down, columns from minX across.
        var occupied = new bool[Cells * Cells];
        var spanX = Mathf.Max(0.001f, maxX - minX);
        var spanZ = Mathf.Max(0.001f, maxZ - minZ);

        for (var i = 0; i < count; i++)
        {
            var cx = Mathf.Clamp((int)((points[i].x - minX) / spanX * Cells), 0, Cells - 1);
            var cz = Mathf.Clamp((int)((points[i].y - minZ) / spanZ * Cells), 0, Cells - 1);
            occupied[cz * Cells + cx] = true;
        }

        for (var r = Cells - 1; r >= 0; r--)
        {
            sb.Append("    |");
            for (var c = 0; c < Cells; c++)
                sb.Append(occupied[r * Cells + c] ? '#' : '.');
            sb.AppendLine("|");
        }

        sb.AppendLine("    +" + new string('-', Cells) + "+");

        // Which sides are flat: how much of each edge has geometry within EdgeBand of it.
        var minXRun = EdgeCoverage(points, count, true, minX, minZ, maxZ, spanZ, true);
        var maxXRun = EdgeCoverage(points, count, true, maxX, minZ, maxZ, spanZ, false);
        var minZRun = EdgeCoverage(points, count, false, minZ, minX, maxX, spanX, true);
        var maxZRun = EdgeCoverage(points, count, false, maxZ, minX, maxX, spanX, false);

        sb.AppendLine($"    edge coverage:  -X {minXRun:P0}   +X {maxXRun:P0}   -Z {minZRun:P0}   +Z {maxZRun:P0}");
        sb.AppendLine($"    flat side(s) (>=90%): " + Flat(minXRun, "-X") + Flat(maxXRun, "+X") +
                      Flat(minZRun, "-Z") + Flat(maxZRun, "+Z"));
    }

    private static string Flat(float fraction, string label) =>
        fraction >= 0.9f ? label + " " : string.Empty;

    /// <summary>
    ///     The fraction of slices along an edge whose geometry REACHES the edge.
    /// </summary>
    /// <remarks>
    ///     VERTEX DENSITY IS THE WRONG MEASURE and gave 42-58% for every side of every bath: a straight edge
    ///     needs vertices only at its two ends, while a curve is made of many. What distinguishes a flat side is
    ///     whether the OUTLINE hugs the edge, so each slice asks for the extreme coordinate inside it and tests
    ///     that against the edge — flat sides reach it in every slice, a curved one only near its ends.
    /// </remarks>
    private static float EdgeCoverage(
        Vector2[] points, int count, bool vertical, float edge, float from, float to, float span, bool minEdge)
    {
        const int Slices = 24;
        const float Reach = 0.02f;

        var extreme = new float[Slices];
        var any = new bool[Slices];
        var outward = minEdge ? -1f : 1f; // the interior lies toward the box centre: min edges clamp low, max edges high

        for (var i = 0; i < count; i++)
        {
            var along = vertical ? points[i].y : points[i].x;
            var slice = Mathf.Clamp((int)((along - from) / Mathf.Max(0.001f, span) * Slices), 0, Slices - 1);
            var across = vertical ? points[i].x : points[i].y;

            if (!any[slice])
            {
                extreme[slice] = across;
                any[slice] = true;
                continue;
            }

            extreme[slice] = outward < 0f ? Mathf.Min(extreme[slice], across) : Mathf.Max(extreme[slice], across);
        }

        var reached = 0;
        for (var i = 0; i < Slices; i++)
            if (any[i] && Mathf.Abs(extreme[i] - edge) <= Reach)
                reached++;

        return reached / (float)Slices;
    }

    /// <summary>Every mesh vertex of a prefab, projected to XZ in the prefab's own frame.</summary>
    private static Vector2[] VerticesInLocalXz(GameObject prefab, out int count)
    {
        var filters = prefab.GetComponentsInChildren<MeshFilter>(true);

        // Sized from the meshes themselves. A fixed cap samples the first few hundred vertices of a tub rim
        // and draws a dotted outline that looks like a shape and is not one.
        var total = 0;
        for (var f = 0; f < filters.Length; f++)
            if (filters[f].sharedMesh != null)
                total += filters[f].sharedMesh.vertexCount;

        var all = new Vector2[Mathf.Max(1, total)];
        count = 0;

        var toLocal = prefab.transform.worldToLocalMatrix;

        for (var f = 0; f < filters.Length; f++)
        {
            var mesh = filters[f].sharedMesh;
            if (mesh == null)
                continue;

            var verts = mesh.vertices;
            var toPrefab = toLocal * filters[f].transform.localToWorldMatrix;

            for (var v = 0; v < verts.Length && count < all.Length; v++)
            {
                var local = toPrefab.MultiplyPoint3x4(verts[v]);
                all[count++] = new Vector2(local.x, local.z);
            }
        }

        return all;
    }
}
