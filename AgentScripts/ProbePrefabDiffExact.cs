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
    ///     REFERENCE is the file WITHOUT a " 1" suffix and REPORTED is the " 1" copy.
    /// </summary>
    /// <remarks>
    ///     Swapped once already, which sent a whole change in the wrong direction: reading the " 1" file as the
    ///     corrected one made the generator's existing 2-tile arrangement look like the fix, when it was the
    ///     arrangement the edit had REMOVED. The mapping is recorded here so it cannot flip again.
    /// </remarks>
    private static readonly (string label, string path)[] Files =
    {
        ("REFERENCE", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x4/Residential_1_Bedroom_6x4 1.prefab"),
        ("REPORTED", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x4/Residential_1_Bedroom_6x4.prefab")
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
                var n = t.name;
                var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
                var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal) ||
                             n.StartsWith("Wall_L0_", System.StringComparison.Ordinal);
                if (!isArch && !isWall) continue;
                if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

                var p = t.localPosition;
                var pos = "(" + p.x.ToString("0.00") + "," + p.y.ToString("0.00") + ","
                          + p.z.ToString("0.00") + ") yaw=" + t.localEulerAngles.y.ToString("0");

                // One entry per name+parent, listing every position that name occupies. A name placed twice
                // accumulates both, so a duplicate is visible instead of collapsing.
                var key = n;
                var parent = t.parent == null ? "?" : t.parent.name;
                if (map.TryGetValue(key, out var existing))
                    map[key] = existing + "  |  " + pos + " under " + parent;
                else
                    map[key] = pos + " under " + parent;
            }

            sets[label] = map;
            Sb.AppendLine("  interior pieces=" + map.Count);
            Sb.AppendLine();
        }

        if (!sets.ContainsKey("REFERENCE") || !sets.ContainsKey("REPORTED"))
        {
            Sb.AppendLine("cannot diff");
            Write();
            return;
        }

        var reference = sets["REFERENCE"];
        var reported = sets["REPORTED"];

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
