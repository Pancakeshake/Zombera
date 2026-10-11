using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Diffs two building prefabs piece by piece, so a hand-corrected prefab can be used as the specification
///     for what the generator is failing to produce.
/// </summary>
/// <remarks>
///     Keyed by piece name AND cell pair, because a duplicated wall keeps the same name shape while sitting
///     somewhere new — so name-only comparison would call the correction a rename instead of an addition.
/// </remarks>
public static class ProbePrefabDiff
{
    private const float Cell = 3f;

    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly (string label, string path)[] Files =
    {
        ("WRONG", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab"),
        ("RIGHT", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab")
    };

    public static void Run()
    {
        Sb.Clear();

        var sets = new Dictionary<string, Dictionary<string, string>>();
        foreach (var (label, path) in Files)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Sb.AppendLine(label + " = " + path);
            Sb.AppendLine("  loaded=" + (go != null));
            if (go == null) continue;

            sets[label] = Describe(go);
            Sb.AppendLine("  pieces=" + sets[label].Count);
        }

        Sb.AppendLine();
        if (!sets.ContainsKey("WRONG") || !sets.ContainsKey("RIGHT"))
        {
            Sb.AppendLine("cannot diff: one of the prefabs did not load");
            Write();
            return;
        }

        var wrong = sets["WRONG"];
        var right = sets["RIGHT"];

        Sb.AppendLine("--- in RIGHT but not in WRONG (what the generator is missing) ---");
        var added = 0;
        foreach (var kv in right)
            if (!wrong.ContainsKey(kv.Key))
            {
                Sb.AppendLine("  + " + kv.Value);
                added++;
            }
        if (added == 0) Sb.AppendLine("  (none)");

        Sb.AppendLine();
        Sb.AppendLine("--- in WRONG but not in RIGHT (what the generator adds wrongly) ---");
        var removed = 0;
        foreach (var kv in wrong)
            if (!right.ContainsKey(kv.Key))
            {
                Sb.AppendLine("  - " + kv.Value);
                removed++;
            }
        if (removed == 0) Sb.AppendLine("  (none)");

        Sb.AppendLine();
        Sb.AppendLine("summary added=" + added + " removed=" + removed);

        Write();
    }

    /// <summary>
    ///     One entry per piece, keyed by name + cell pair so a duplicated wall keys distinctly.
    /// </summary>
    private static Dictionary<string, string> Describe(GameObject go)
    {
        var map = new Dictionary<string, string>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isPiece = n.StartsWith("IntWall_", System.StringComparison.Ordinal) ||
                          n.StartsWith("Arch_", System.StringComparison.Ordinal) ||
                          n.StartsWith("ArchHeader_", System.StringComparison.Ordinal) ||
                          n.StartsWith("Wall_L0_", System.StringComparison.Ordinal);
            if (!isPiece) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;

            string key;
            string detail;
            if (n.StartsWith("IntWall_", System.StringComparison.Ordinal))
            {
                var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y)) <= 45f;
                int aX, aZ, bX, bZ;
                if (alongX)
                {
                    aX = bX = Mathf.RoundToInt((p.x - Cell * 0.5f) / Cell);
                    aZ = Mathf.RoundToInt((p.z - Cell * 0.5f) / Cell);
                    bZ = aZ + 1;
                }
                else
                {
                    aZ = bZ = Mathf.RoundToInt((p.z - Cell * 0.5f) / Cell);
                    aX = Mathf.RoundToInt((p.x - Cell * 0.5f) / Cell);
                    bX = aX + 1;
                }
                key = n + "@(" + aX + "," + aZ + ")-(" + bX + "," + bZ + ")";
                detail = key + "   pos=(" + F(p.x) + "," + F(p.z) + ") yaw=" + F(t.localEulerAngles.y);
            }
            else
            {
                key = n + "@(" + F(p.x) + "," + F(p.z) + ")";
                detail = key + "   y=" + F(p.y);
            }

            if (!map.ContainsKey(key)) map[key] = detail;
        }

        return map;
    }

    private static void Write()
    {
        File.WriteAllText("artifacts/probe-prefabdiff.txt", Sb.ToString());
        Debug.Log("ProbePrefabDiff wrote artifacts/probe-prefabdiff.txt");
    }

    private static string F(float v) => v.ToString("0.###");
}
