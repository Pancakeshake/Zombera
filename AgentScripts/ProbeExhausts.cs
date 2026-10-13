// Measures the kitchen exhausts, and the wall cabinet they would mount to, so the socket design starts from real
// numbers.
//
// AN EXTRACTOR MOUNTS UP, not down. A hob sits ON a worktop; a hood fixes under a wall cupboard, so its mounting
// plane is its TOP and the registration runs upward into the cabinet's underside. That is the opposite direction
// from every socket authored so far, which is why the plane is measured rather than assumed.
//
// The wall cabinet is measured alongside because the alignment problem is a TWO-LEVEL one: the hob is centred on
// a BASE cabinet, and the hood has to end up on the same vertical axis while socketing into a WALL cabinet whose
// position comes from an entirely separate run. Both depths and both centres are printed so the offset between
// the two levels is visible rather than guessed at.
//
// Read-only. Writes artifacts/exhaust-measure.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeExhausts
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/exhaust-measure.txt";

    public static string Run()
    {
        var report = new StringBuilder(8192);

        report.AppendLine("══ KITCHEN EXHAUSTS (hoods) ══");
        report.AppendLine("  piece            width    depth    height    minY      maxY");
        for (var i = 1; i <= 7; i++)
            Report($"{K}KitchenExhaust{i:00} Variant.prefab", $"KitchenExhaust{i:00}", report);

        report.AppendLine();
        report.AppendLine("══ REFERENCE: a wall cabinet and a base cabinet ══");
        report.AppendLine("  piece            width    depth    height    minY      maxY");
        Report($"{K}CabinetWall_A05 Variant.prefab", "CabinetWall_A05", report);
        Report($"{K}CabinetBase_A01 Variant.prefab", "CabinetBase_A01", report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static void Report(string path, string label, StringBuilder report)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            report.AppendLine($"  {label,-16} !! not found");
            return;
        }

        var toRoot = prefab.transform.worldToLocalMatrix;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        var found = false;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null) continue;

            var matrix = toRoot * filter.transform.localToWorldMatrix;
            foreach (var v in mesh.vertices)
            {
                var p = matrix.MultiplyPoint3x4(v);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                found = true;
            }
        }

        if (!found)
        {
            report.AppendLine($"  {label,-16} !! no geometry");
            return;
        }

        report.AppendLine($"  {label,-16} {max.x - min.x,7:F4}  {max.z - min.z,7:F4}  {max.y - min.y,7:F4}  " +
                          $"{min.y,8:F4}  {max.y,8:F4}");

        // Vertical extent is what decides the mount: a hood's top meets a cupboard's underside.
        report.AppendLine($"  {"",-16} rootLocal X=[{min.x:F4},{max.x:F4}] centre {((min.x + max.x) * 0.5f):F4}");
        report.AppendLine($"  {"",-16} rootLocal Z=[{min.z:F4},{max.z:F4}] centre {((min.z + max.z) * 0.5f):F4}");
    }
}
