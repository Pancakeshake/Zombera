// Measures the gas stoves so a benchtop socket can be designed against real numbers rather than assumed ones.
//
// A hob SITS ON the counter, unlike the sink which drops INTO a cutout. That difference decides the socket: the
// registration plane is the hob's BASE (where it touches the worktop), not a rim that lands inside a hole. So
// this reports the base plane and the footprint that rests on it, plus how much of the height is above the
// counter — the part that would foul a wall or an upper cupboard if it were wrong.
//
// Read-only. Writes artifacts/gas-stove-measure.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeGasStoves
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/gas-stove-measure.txt";

    public static string Run()
    {
        var report = new StringBuilder(8192);
        report.AppendLine("root-local bounds of each gas stove, and the footprint of the LOWEST 20 mm —");
        report.AppendLine("the part that actually rests on a worktop.");
        report.AppendLine();

        for (var i = 1; i <= 7; i++)
        {
            var path = $"{K}GasStove{i:00} Variant.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            report.AppendLine($"=== GasStove{i:00}");

            if (prefab == null)
            {
                report.AppendLine("  !! not found");
                report.AppendLine();
                continue;
            }

            if (!TryCollect(prefab, out var triangles, out var min, out var max))
            {
                report.AppendLine("  !! no geometry");
                report.AppendLine();
                continue;
            }

            report.AppendLine($"  bounds   X=[{min.x:F4},{max.x:F4}] ({max.x - min.x:F4} wide)");
            report.AppendLine($"           Y=[{min.y:F4},{max.y:F4}] ({max.y - min.y:F4} tall)");
            report.AppendLine($"           Z=[{min.z:F4},{max.z:F4}] ({max.z - min.z:F4} deep)");
            report.AppendLine($"  min Y = {min.y:F4}  (the plane it would sit on if the root is unrotated)");

            // Footprint of the bottom 20 mm: the contact patch, not the widest part of the body.
            var cut = min.y + 0.020f;
            var x0 = float.MaxValue;
            var x1 = float.MinValue;
            var z0 = float.MaxValue;
            var z1 = float.MinValue;
            var cells = 0;

            foreach (var v in triangles)
            {
                if (v.y > cut) continue;
                cells++;
                x0 = Mathf.Min(x0, v.x);
                x1 = Mathf.Max(x1, v.x);
                z0 = Mathf.Min(z0, v.z);
                z1 = Mathf.Max(z1, v.z);
            }

            if (cells == 0)
            {
                report.AppendLine("  base contact: none within 20 mm of the bottom");
            }
            else
            {
                report.AppendLine($"  base contact X=[{x0:F4},{x1:F4}] ({x1 - x0:F4})  " +
                                  $"Z=[{z0:F4},{z1:F4}] ({z1 - z0:F4})  centre " +
                                  $"({(x0 + x1) * 0.5f:F4}, {(z0 + z1) * 0.5f:F4})  ({cells} verts)");
            }

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            report.AppendLine($"  renderers={renderers.Length}, meshFilters=" +
                              $"{prefab.GetComponentsInChildren<MeshFilter>(true).Length}");

            report.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool TryCollect(GameObject prefab, out List<Vector3> vertices, out Vector3 min,
        out Vector3 max)
    {
        vertices = new List<Vector3>(8192);
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var toRoot = prefab.transform.worldToLocalMatrix;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null) continue;

            var matrix = toRoot * filter.transform.localToWorldMatrix;
            foreach (var v in mesh.vertices)
            {
                var p = matrix.MultiplyPoint3x4(v);
                vertices.Add(p);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }

        return vertices.Count > 0;
    }
}
