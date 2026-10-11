using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Names the pieces that differ between two building prefabs, including pieces that MOVED.
/// </summary>
/// <remarks>
///     Keys on the piece's NAME plus its exact position, not on a derived cell pair. Every attempt to derive
///     a cell pair from a position has been wrong, and a name+position key needs no convention at all: a
///     piece that moved simply appears once per file with a different position, and the pair is reported as
///     one move rather than as an add plus a remove.
/// </remarks>
public static class ProbePrefabDiffExact
{
    /// <summary>
    ///     A is the WRONG file, B is the CORRECT one, per the user's naming for this pair.
    /// </summary>
    /// <remarks>
    ///     The " 1" suffix does NOT reliably mean corrected. For the 5x6 pair the " 1" copy was the EDITED
    ///     file, and reading it as the reference sent a whole change in the wrong direction. For this 5x3 pair
    ///     the user has named the plain file as correct and the " 1" copy as wrong. The direction is therefore
    ///     recorded per pair, from what the user says, and never inferred from the filename.
    /// </remarks>
    private static readonly (string label, string path)[] Files =
    {
        ("WRONG_5x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x3/Residential_1_Bedroom_5x3 1.prefab"),
        ("CORRECT_5x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x3/Residential_1_Bedroom_5x3.prefab")
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var sets = new Dictionary<string, Dictionary<string, string>>();

        foreach (var (label, path) in Files)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Sb.AppendLine("=== " + label + "  " + Path.GetFileName(path) + "  loaded=" + (go != null));
            if (go == null)
            {
                Sb.AppendLine();
                continue;
            }

            var map = new Dictionary<string, string>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                // EVERYTHING under the roof, not just interior walls. The first version of this probe filtered
                // to IntWall_/Arch_ and reported "identical" for a pair whose prefabs differ by 4 KB — the
                // change was outside the filter, which reads as "no difference" rather than "not looked at".
                if (t.parent == null) continue;

                var p = t.localPosition;
                var r = t.localRotation;
                var pos = "pos(" + p.x.ToString("0.000") + "," + p.y.ToString("0.000") + "," + p.z.ToString("0.000") + ")"
                          + " rot(" + r.x.ToString("0.000") + "," + r.y.ToString("0.000") + ","
                          + r.z.ToString("0.000") + "," + r.w.ToString("0.000") + ")";

                // The group path BELOW the prefab root. Including the root put the file's own name in every
                // key, and the two roots differ ("...5x3" vs "...5x3 1"), so every group compared as changed
                // and the report was 11 differences and 8 extras for a one-piece edit.
                var parent = t.parent.parent == null ? "(root)" : t.parent.name;
                var key = t.name + "  under " + parent;

                if (map.TryGetValue(key, out var existing))
                    map[key] = existing + "  |  " + pos;
                else
                    map[key] = pos;
            }

            sets[label] = map;
            Sb.AppendLine("  interior pieces=" + map.Count);
            Sb.AppendLine();
        }

        if (!sets.ContainsKey("WRONG_5x3") || !sets.ContainsKey("CORRECT_5x3"))
        {
            Sb.AppendLine("cannot diff");
            Write();
            return;
        }

        var reference = sets["CORRECT_5x3"];
        var reported = sets["WRONG_5x3"];

        Sb.AppendLine("--- IN REFERENCE, DIFFERENT OR ABSENT IN REPORTED ---");
        var n1 = 0;
        foreach (var kv in reference)
        {
            if (reported.TryGetValue(kv.Key, out var other) && other == kv.Value) continue;
            Sb.AppendLine("  " + kv.Key);
            Sb.AppendLine("      REFERENCE: " + kv.Value);
            Sb.AppendLine("      REPORTED : " + (other ?? "(absent)"));
            n1++;
        }

        if (n1 == 0) Sb.AppendLine("  (none)");

        Sb.AppendLine();
        Sb.AppendLine("--- IN REPORTED, ABSENT FROM REFERENCE ---");
        var n2 = 0;
        foreach (var kv in reported)
            if (!reference.ContainsKey(kv.Key))
            {
                Sb.AppendLine("  " + kv.Key + "   " + kv.Value);
                n2++;
            }

        if (n2 == 0) Sb.AppendLine("  (none)");

        Sb.AppendLine();
        Sb.AppendLine("summary differing=" + n1 + " extraInReported=" + n2);

        Write();
    }

    private static void Write()
    {
        File.WriteAllText("artifacts/probe-prefabdiffexact.txt", Sb.ToString());
        Debug.Log("ProbePrefabDiffExact wrote artifacts/probe-prefabdiffexact.txt");
    }
}
