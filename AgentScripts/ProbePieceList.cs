using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Lists every interior piece of two prefabs side by side, in a fixed order, with its group path.
/// </summary>
/// <remarks>
///     Plain and complete on purpose. A keyed diff can hide a piece that changed in a way the key absorbs —
///     a wall MOVED to a spot where another piece already keys the same is reported as one addition and no
///     removal, which reads as "one wall was added" when a wall actually moved. This prints both lists in
///     full so nothing is summarised away.
/// </remarks>
public static class ProbePieceList
{
    private static readonly (string label, string path)[] Files =
    {
        ("WRONG", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_3.prefab"),
        ("RIGHT", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_3 1.prefab")
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var lists = new Dictionary<string, List<string>>();

        foreach (var (label, path) in Files)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Sb.AppendLine("=== " + label + "  " + Path.GetFileName(path) + "  loaded=" + (go != null));
            if (go == null)
            {
                Sb.AppendLine();
                continue;
            }

            var rows = new List<string>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                var n = t.name;
                var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal) ||
                             n.StartsWith("ArchHeader_", System.StringComparison.Ordinal);
                var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
                if (!isArch && !isWall) continue;

                var p = t.localPosition;
                var parent = t.parent == null ? "?" : t.parent.name;
                var gp = t.parent != null && t.parent.parent != null ? t.parent.parent.name : "-";

                rows.Add(n.PadRight(32)
                         + " pos=(" + p.x.ToString("0.000").PadLeft(7)
                         + "," + p.y.ToString("0.000").PadLeft(6)
                         + "," + p.z.ToString("0.000").PadLeft(7) + ")"
                         + " yaw=" + t.localEulerAngles.y.ToString("0").PadLeft(4)
                         + "  " + gp + "/" + parent);
            }

            rows.Sort(System.StringComparer.Ordinal);
            lists[label] = rows;

            Sb.AppendLine("  count=" + rows.Count);
            foreach (var r in rows) Sb.AppendLine("  " + r);
            Sb.AppendLine();
        }

        if (lists.ContainsKey("WRONG") && lists.ContainsKey("RIGHT"))
        {
            Sb.AppendLine("=== IN RIGHT ONLY ===");
            foreach (var r in lists["RIGHT"])
                if (!lists["WRONG"].Contains(r)) Sb.AppendLine("  " + r);

            Sb.AppendLine();
            Sb.AppendLine("=== IN WRONG ONLY ===");
            foreach (var r in lists["WRONG"])
                if (!lists["RIGHT"].Contains(r)) Sb.AppendLine("  " + r);
        }

        File.WriteAllText("artifacts/probe-piecelist.txt", Sb.ToString());
        Debug.Log("ProbePieceList wrote artifacts/probe-piecelist.txt");
    }
}
