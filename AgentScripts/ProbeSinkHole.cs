// Finds the SINK HOLE by building a HEIGHT MAP of the top surface.
//
// The Y-sliced silhouette before this was wrong — it reported every slice empty, which is impossible for a solid
// box — and rather than debug a binary test, a height field answers more: for each plan cell, the HIGHEST
// surface above it. A hole is then simply a region whose top is far below the counter, and its DEPTH comes out
// too, which a silhouette could never give.
//
// Printed as digits: 9 = top of the piece, 0 = its lowest surface.
//
// Read-only. Writes artifacts/sink-hole.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeSinkHole
{
    private const string OutFile = "artifacts/sink-hole.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private static readonly string[] Prefabs =
    {
        K + "CabinetBase_A_Sink Variant.prefab",
        K + "CabinetBase_D_Sink Variant.prefab",
        K + "Sink01 Variant.prefab",
        K + "Sink02 Variant.prefab",
        K + "Sink03 Variant.prefab",
        K + "Sink04 Variant.prefab",
        K + "Sink05 Variant.prefab",
        K + "Sink06 Variant.prefab",
        K + "Sink07 Variant.prefab",
    };

    private const int Cells = 52;

    public static string Run()
    {
        var sb = new StringBuilder(16384);

        foreach (var path in Prefabs)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            sb.Append("=== ").AppendLine(prefab == null ? path + "  !! not found" : prefab.name);
            if (prefab == null) continue;

            if (!TryCollect(prefab, out var triangles, out var min, out var max))
            {
                sb.AppendLine("  !! no triangles");
                continue;
            }

            sb.AppendLine($"  rootLocal X=[{min.x:F4},{max.x:F4}] Y=[{min.y:F4},{max.y:F4}] " +
                          $"Z=[{min.z:F4},{max.z:F4}]");
            sb.AppendLine($"  triangles={triangles.Count / 3}");

            var height = HeightMap(triangles, min, max);
            AppendMap(sb, height, min, max);
            ReportHole(sb, height, min, max);
            sb.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static float[] HeightMap(List<Vector3> triangles, Vector3 min, Vector3 max)
    {
        var map = new float[Cells * Cells];
        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;

        for (var row = 0; row < Cells; row++)
        {
            var z = max.z - sizeZ * (row + 0.5f) / Cells;
            for (var col = 0; col < Cells; col++)
            {
                var x = min.x + sizeX * (col + 0.5f) / Cells;
                map[row * Cells + col] = TopAt(triangles, x, z);
            }
        }

        return map;
    }

    /// <summary>Highest surface above (x,z), or NaN when nothing covers that cell.</summary>
    private static float TopAt(List<Vector3> triangles, float x, float z)
    {
        var best = float.NaN;

        for (var i = 0; i < triangles.Count; i += 3)
        {
            var a = triangles[i];
            var b = triangles[i + 1];
            var c = triangles[i + 2];

            var denom = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(denom) < 1e-9f) continue; // edge-on in plan

            var w1 = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / denom;
            var w2 = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / denom;
            var w3 = 1f - w1 - w2;

            if (w1 < -0.001f || w2 < -0.001f || w3 < -0.001f) continue;

            var y = w1 * a.y + w2 * b.y + w3 * c.y;
            if (float.IsNaN(best) || y > best) best = y;
        }

        return best;
    }

    private static void AppendMap(StringBuilder sb, float[] map, Vector3 min, Vector3 max)
    {
        var span = max.y - min.y;
        sb.AppendLine($"  height map (9 = top {max.y:F4}, 0 = base {min.y:F4}); top row = Z {max.z:F3}, " +
                      $"left = X {min.x:F3}");
        sb.AppendLine("     +" + new string('-', Cells) + "+");

        for (var row = 0; row < Cells; row++)
        {
            sb.Append("     |");
            for (var col = 0; col < Cells; col++)
            {
                var y = map[row * Cells + col];
                if (float.IsNaN(y))
                {
                    sb.Append(' ');
                    continue;
                }

                var t = Mathf.Clamp01((y - min.y) / span);
                sb.Append((char)('0' + Mathf.RoundToInt(t * 9f)));
            }

            sb.AppendLine("|");
        }

        sb.AppendLine("     +" + new string('-', Cells) + "+");
    }

    /// <summary>The region whose top sits well below the piece's top — the hole, and how deep it is.</summary>
    private static void ReportHole(StringBuilder sb, float[] map, Vector3 min, Vector3 max)
    {
        var top = max.y;
        var threshold = top - 0.05f;

        ReportRim(sb, map, min, max);

        var minCol = int.MaxValue;
        var maxCol = int.MinValue;
        var minRow = int.MaxValue;
        var maxRow = int.MinValue;
        var deepest = float.MaxValue;
        var count = 0;

        for (var row = 0; row < Cells; row++)
        for (var col = 0; col < Cells; col++)
        {
            var y = map[row * Cells + col];
            if (float.IsNaN(y) || y >= threshold) continue;

            count++;
            minCol = Mathf.Min(minCol, col);
            maxCol = Mathf.Max(maxCol, col);
            minRow = Mathf.Min(minRow, row);
            maxRow = Mathf.Max(maxRow, row);
            deepest = Mathf.Min(deepest, y);
        }

        if (count == 0)
        {
            sb.AppendLine("  no hole: every covered cell reaches within 50 mm of the top");
            return;
        }

        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;
        var x0 = min.x + sizeX * minCol / Cells;
        var x1 = min.x + sizeX * (maxCol + 1) / Cells;
        var z1 = max.z - sizeZ * minRow / Cells;
        var z0 = max.z - sizeZ * (maxRow + 1) / Cells;

        sb.AppendLine($"  RECESS: {count} cells, X=[{x0:F4},{x1:F4}] ({x1 - x0:F4} wide)  " +
                      $"Z=[{z0:F4},{z1:F4}] ({z1 - z0:F4} deep)");
        sb.AppendLine($"          centre X={(x0 + x1) * 0.5f:F4} Z={(z0 + z1) * 0.5f:F4}  " +
                      $"deepest surface y={deepest:F4}, so {top - deepest:F4} m below the top");
    }

    /// <summary>
    ///     The RIM: cells whose top reaches within 50 mm of the piece's top — the landing footprint that would
    ///     rest on a counter. This is the number a sink has to be matched on, not its overall bounds: a sink's
    ///     bounds include the bowl hanging below and any tap above.
    /// </summary>
    private static void ReportRim(StringBuilder sb, float[] map, Vector3 min, Vector3 max)
    {
        var threshold = max.y - 0.05f;
        var minCol = int.MaxValue;
        var maxCol = int.MinValue;
        var minRow = int.MaxValue;
        var maxRow = int.MinValue;
        var count = 0;

        for (var row = 0; row < Cells; row++)
        for (var col = 0; col < Cells; col++)
        {
            var y = map[row * Cells + col];
            if (float.IsNaN(y) || y < threshold) continue;

            count++;
            minCol = Mathf.Min(minCol, col);
            maxCol = Mathf.Max(maxCol, col);
            minRow = Mathf.Min(minRow, row);
            maxRow = Mathf.Max(maxRow, row);
        }

        if (count == 0)
        {
            sb.AppendLine("  RIM: none — nothing reaches the top surface");
            return;
        }

        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;
        var x0 = min.x + sizeX * minCol / Cells;
        var x1 = min.x + sizeX * (maxCol + 1) / Cells;
        var z1 = max.z - sizeZ * minRow / Cells;
        var z0 = max.z - sizeZ * (maxRow + 1) / Cells;

        sb.AppendLine($"  RIM (top 50 mm): X=[{x0:F4},{x1:F4}] ({x1 - x0:F4} wide)  " +
                      $"Z=[{z0:F4},{z1:F4}] ({z1 - z0:F4} deep)  " +
                      $"centre X={(x0 + x1) * 0.5f:F4} Z={(z0 + z1) * 0.5f:F4}");
    }

    private static bool TryCollect(GameObject prefab, out List<Vector3> triangles, out Vector3 min,
        out Vector3 max)
    {
        triangles = new List<Vector3>(8192);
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
                for (var k = 0; k < 3; k++)
                {
                    var v = matrix.MultiplyPoint3x4(vertices[indices[i + k]]);
                    triangles.Add(v);
                    min = Vector3.Min(min, v);
                    max = Vector3.Max(max, v);
                }
        }

        return triangles.Count > 0;
    }
}
