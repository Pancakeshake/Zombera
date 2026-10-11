using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Dumps every arch piece of a prefab with its full transform and parent, so a HAND-EDITED assembly can
///     be compared against what the generator produces.
/// </summary>
/// <remarks>
///     Written because the intended arch placement in this project is currently demonstrated by rotating
///     pieces inside a generated prefab by hand. Reading that back needs more than positions: a piece's
///     yaw, its scale, which object it hangs under and its exact local offset are each separately meaningful,
///     and a placement that looks wrong in one of them still renders.
/// </remarks>
public static class ProbeArchInspect
{
    private const string Target =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x5/Residential_1_Bedroom_5x5.prefab";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var go = AssetDatabase.LoadAssetAtPath<GameObject>(Target);
        Sb.AppendLine("prefab=" + Target);
        Sb.AppendLine("loaded=" + (go != null));
        if (go == null)
        {
            Write();
            return;
        }

        Sb.AppendLine("--- every arch piece (own GameObject, kit sub-objects skipped) ---");
        var rows = new List<string>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal) ||
                         n.StartsWith("ArchHeader_", System.StringComparison.Ordinal);
            if (!isArch) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var e = t.localEulerAngles;
            var s = t.localScale;

            rows.Add("  " + n.PadRight(26) +
                     " local=(" + F(p.x) + "," + F(p.y) + "," + F(p.z) + ")" +
                     " yaw=" + F(e.y).PadLeft(7) +
                     " scale=(" + F(s.x) + "," + F(s.y) + "," + F(s.z) + ")" +
                     " parent=" + (t.parent != null ? t.parent.name : "(root)"));
        }

        rows.Sort();
        foreach (var r in rows) Sb.AppendLine(r);
        Sb.AppendLine("  total=" + rows.Count);

        Sb.AppendLine();
        Sb.AppendLine("--- any transform with a NON-identity rotation inside a Walls group ---");
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;
            if (!t.name.StartsWith("Arch", System.StringComparison.Ordinal) &&
                !t.name.StartsWith("IntWall", System.StringComparison.Ordinal)) continue;
            if (!IsUnderWalls(t)) continue;

            var e = t.localEulerAngles;
            if (Mathf.Abs(Mathf.DeltaAngle(0f, e.y)) < 1f &&
                Mathf.Abs(Mathf.DeltaAngle(0f, e.x)) < 1f &&
                Mathf.Abs(Mathf.DeltaAngle(0f, e.z)) < 1f) continue;

            Sb.AppendLine("  " + FullPath(t) + "  localEuler=(" + F(e.x) + "," + F(e.y) + "," + F(e.z) + ")");
        }

        Write();
    }

    private static bool IsUnderWalls(Transform t)
    {
        for (var p = t; p != null; p = p.parent)
            if (string.Equals(p.name, "Walls", System.StringComparison.Ordinal)) return true;
        return false;
    }

    private static string FullPath(Transform t)
    {
        var parts = new List<string>();
        for (var p = t; p != null; p = p.parent) parts.Add(p.name);
        parts.Reverse();
        return string.Join("/", parts.ToArray());
    }

    private static void Write()
    {
        File.WriteAllText("artifacts/probe-archinspect.txt", Sb.ToString());
        Debug.Log("ProbeArchInspect wrote artifacts/probe-archinspect.txt");
    }

    private static string F(float v) => v.ToString("0.###");
}
