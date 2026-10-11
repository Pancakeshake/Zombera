using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Lists every interior piece of a prefab with its position, its run axis and which grid line it sits on.
/// </summary>
/// <remarks>
///     Plain output on purpose. Boundary-by-boundary reports have been wrong repeatedly because the frame
///     conversion is easy to get half a cell out, and a wrong conversion reads as "no piece here" — a
///     fabrication rather than an error. Positions and axes cannot be wrong: they are what the prefab holds.
/// </remarks>
public static class ProbeWalls
{
    private const float Cell = 3f;
    private const float Frame = 1.5f;

    private static readonly (string label, string path)[] Files =
    {
        ("5x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6.prefab")
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var (label, path) in Files)
            Dump(label, path);

        File.WriteAllText("artifacts/probe-walls.txt", Sb.ToString());
        Debug.Log("ProbeWalls wrote artifacts/probe-walls.txt");
    }

    private static void Dump(string label, string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("=== " + label + "  " + Path.GetFileName(path) + "  loaded=" + (go != null));
        if (go == null)
        {
            Sb.AppendLine();
            return;
        }

        var rows = new List<(float x, float z, string text)>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var yaw = Mathf.Round(Mathf.DeltaAngle(0f, t.localEulerAngles.y));
            var y = Mathf.Abs(yaw);
            var alongX = y <= 45f || y >= 135f;

            // Grid line the piece sits on, in GRID coordinates (prefab + Frame).
            var gridX = p.x + Frame;
            var gridZ = p.z + Frame;

            var kind = isArch ? "arch" : n.IndexOf("Door", System.StringComparison.Ordinal) >= 0 ? "door" : "wall";

            var text = n.PadRight(28)
                       + kind.PadRight(6)
                       + (alongX ? "alongX" : "alongZ").PadRight(8)
                       + " yaw=" + yaw.ToString("0").PadLeft(4)
                       + "  world(" + p.x.ToString("0.00").PadLeft(7) + "," + p.z.ToString("0.00").PadLeft(7) + ")"
                       + "  grid(" + gridX.ToString("0.00").PadLeft(6) + "," + gridZ.ToString("0.00").PadLeft(6) + ")";

            rows.Add((p.x, p.z, text));
        }

        rows.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));

        Sb.AppendLine("  interiorPieces=" + rows.Count);
        Sb.AppendLine("  a piece on a SEAM has a grid coordinate on a multiple of 3; on a cell CENTRE it is x.5");
        foreach (var (_, _, text) in rows)
            Sb.AppendLine("    " + text);

        Sb.AppendLine();

        // Which alongZ seams are occupied, per z, and which alongX seams per x.
        var alongZByX = new SortedDictionary<float, List<float>>();
        var alongXByZ = new SortedDictionary<float, List<float>>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var y = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y));
            var alongX = y <= 45f || y >= 135f;

            var key = Mathf.Round((alongX ? p.z : p.x) * 100f) / 100f;
            var run = Mathf.Round((alongX ? p.x : p.z) * 100f) / 100f;

            var map = alongX ? alongXByZ : alongZByX;
            if (!map.TryGetValue(key, out var list)) map[key] = list = new List<float>();
            list.Add(run);
        }

        Sb.AppendLine("  alongZ pieces grouped by their seam x (world):");
        foreach (var kv in alongZByX)
        {
            kv.Value.Sort();
            Sb.AppendLine("    seam x=" + kv.Key.ToString("0.00").PadLeft(7)
                          + "  count=" + kv.Value.Count + "  at z: "
                          + string.Join(", ", kv.Value.ConvertAll(v => v.ToString("0.00")).ToArray()));
        }

        Sb.AppendLine();
        Sb.AppendLine("  alongX pieces grouped by their seam z (world):");
        foreach (var kv in alongXByZ)
        {
            kv.Value.Sort();
            Sb.AppendLine("    seam z=" + kv.Key.ToString("0.00").PadLeft(7)
                          + "  count=" + kv.Value.Count + "  at x: "
                          + string.Join(", ", kv.Value.ConvertAll(v => v.ToString("0.00")).ToArray()));
        }

        Sb.AppendLine();
    }
}
