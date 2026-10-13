// Prints the corner unit's PLAN SILHOUETTE as ASCII, taken from the mesh itself.
//
// The bounds are a square (0.7805 x 0.7805) and a square bounds says nothing about the shape inside them: a
// corner base unit is usually L-shaped in plan, with a notch where you stand. Probed "the inner side has the
// short right angle and the outer the large" — this is the measurement that settles which is which, because the
// notch position, not the bounds, is what says where the walls are.
//
// Read-only. Writes artifacts/corner-plan.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeCornerPlan
{
    private const string OutFile = "artifacts/corner-plan.txt";

    private const string BaseCorner =
        "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_ACorner01 Variant.prefab";
    private const string WallCorner =
        "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetWall_ACorner02 Variant.prefab";

    private const int Cells = 46;

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        foreach (var path in new[] { BaseCorner, WallCorner })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            sb.Append("=== ").AppendLine(path);
            if (prefab == null)
            {
                sb.AppendLine("  !! not found");
                continue;
            }

            if (!TryCollectTriangles(prefab, out var triangles, out var min, out var max))
            {
                sb.AppendLine("  !! no mesh triangles");
                continue;
            }

            sb.AppendLine($"  rootLocal X=[{min.x:F4},{max.x:F4}] Z=[{min.z:F4},{max.z:F4}] " +
                          $"triangles={triangles.Count / 9}");

            var grid = Rasterize(triangles, min, max);
            AppendGrid(sb, grid, min, max);
            sb.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Rasterises the XZ silhouette by testing each cell centre against every triangle in plan. A point is
    ///     "inside" if it falls in any triangle, which is enough to read a box outline.
    /// </summary>
    private static bool[] Rasterize(List<Vector3> triangles, Vector3 min, Vector3 max)
    {
        var grid = new bool[Cells * Cells];
        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;

        for (var row = 0; row < Cells; row++)
        {
            // Row 0 is the HIGHEST Z so the printout reads the way a plan looks on screen.
            var z = max.z - sizeZ * (row + 0.5f) / Cells;

            for (var col = 0; col < Cells; col++)
            {
                var x = min.x + sizeX * (col + 0.5f) / Cells;
                if (Contains(triangles, x, z)) grid[row * Cells + col] = true;
            }
        }

        return grid;
    }

    private static bool Contains(List<Vector3> triangles, float x, float z)
    {
        for (var i = 0; i < triangles.Count; i += 3)
        {
            var a = triangles[i];
            var b = triangles[i + 1];
            var c = triangles[i + 2];
            if (InTriangle(x, z, a.x, a.z, b.x, b.z, c.x, c.z)) return true;
        }

        return false;
    }

    private static bool InTriangle(float px, float pz, float ax, float az, float bx, float bz, float cx,
        float cz)
    {
        var d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz);
        var d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz);
        var d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);

        var hasNegative = d1 < 0f || d2 < 0f || d3 < 0f;
        var hasPositive = d1 > 0f || d2 > 0f || d3 > 0f;
        return !(hasNegative && hasPositive);
    }

    private static void AppendGrid(StringBuilder sb, bool[] grid, Vector3 min, Vector3 max)
    {
        sb.AppendLine($"  plan (top row = Z {max.z:F3}, bottom row = Z {min.z:F3}; " +
                      $"left col = X {min.x:F3}, right col = X {max.x:F3})");
        sb.AppendLine("     +" + new string('-', Cells) + "+");

        for (var row = 0; row < Cells; row++)
        {
            sb.Append("     |");
            for (var col = 0; col < Cells; col++) sb.Append(grid[row * Cells + col] ? '#' : '.');
            sb.AppendLine("|");
        }

        sb.AppendLine("     +" + new string('-', Cells) + "+");
        sb.AppendLine($"  # = material, . = empty.   (X+ is right, Z+ is UP in this printout)");
    }

    private static bool TryCollectTriangles(GameObject prefab, out List<Vector3> triangles, out Vector3 min,
        out Vector3 max)
    {
        triangles = new List<Vector3>(4096);
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var toRoot = prefab.transform.worldToLocalMatrix;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null) continue;

            var matrix = toRoot * filter.transform.localToWorldMatrix;
            var vertices = mesh.vertices;
            var indices = mesh.triangles;

            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                for (var k = 0; k < 3; k++)
                {
                    var v = matrix.MultiplyPoint3x4(vertices[indices[i + k]]);
                    triangles.Add(v);
                    min = Vector3.Min(min, v);
                    max = Vector3.Max(max, v);
                }
            }
        }

        return triangles.Count > 0;
    }
}
