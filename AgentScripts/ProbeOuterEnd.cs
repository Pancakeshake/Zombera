using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Tests the candidate rule "a wall whose RUN terminates at a perimeter wall needs the -0.1 shift"
///     against the three labelled wrong/correct pairs.
/// </summary>
/// <remarks>
///     Lists every piece that qualifies, marks the ones the user actually moved, and reports whether
///     the rule selects exactly those — over-selection matters as much as under-selection, because a
///     rule that also moves a correct piece is a regression.
/// </remarks>
public static class ProbeOuterEnd
{
    private const float Cell = 3f;
    private const float FaceTol = 0.08f;
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly Pair[] Pairs =
    {
        new Pair
        {
            Label = "3x5",
            Wrong = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5_3.prefab",
            Correct = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5_3 1.prefab"
        },
        new Pair
        {
            Label = "4x6",
            Wrong = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6.prefab",
            Correct = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6 1.prefab"
        },
        new Pair
        {
            Label = "6x5",
            Wrong = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab",
            Correct = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab"
        }
    };

    public static void Run()
    {
        Sb.Clear();
        foreach (var pair in Pairs) Test(pair);
        File.WriteAllText("artifacts/probe-outerend.txt", Sb.ToString());
        Debug.Log("ProbeOuterEnd wrote artifacts/probe-outerend.txt");
    }

    private static void Test(Pair pair)
    {
        var w = 0;
        var d = 0;
        Size(pair.Label, out w, out d);
        var minX = -1.5f;
        var maxX = (w - 1) * Cell + 1.5f;
        var minZ = -1.5f;
        var maxZ = (d - 1) * Cell + 1.5f;

        var wrong = Load(pair.Wrong);
        var correct = Load(pair.Correct);
        Sb.AppendLine("==================================================");
        Sb.AppendLine(pair.Label + "   footprint x[" + minX + "," + maxX + "] z[" + minZ + "," + maxZ + "]");
        if (wrong == null || correct == null)
        {
            Sb.AppendLine("  MISSING");
            return;
        }

        var movers = new HashSet<string>();
        foreach (var kv in correct)
        {
            if (!wrong.TryGetValue(kv.Key, out var pw)) continue;
            if ((pw.Pos - kv.Value.Pos).magnitude > 0.0005f) movers.Add(kv.Key);
        }

        Sb.AppendLine("  moved by user: " + movers.Count);
        foreach (var m in movers) Sb.AppendLine("      * " + m);

        var selected = 0;
        var missed = 0;
        var extra = 0;
        Sb.AppendLine("  pieces whose RUN reaches a perimeter face:");
        foreach (var kv in correct)
        {
            var p = kv.Value;
            var lo = p.RunsX ? p.Lo : p.Lo;
            var hi = p.RunsX ? p.Hi : p.Hi;
            var loFace = p.RunsX ? minX : minZ;
            var hiFace = p.RunsX ? maxX : maxZ;

            var atLo = Mathf.Abs(lo - loFace) < FaceTol;
            var atHi = Mathf.Abs(hi - hiFace) < FaceTol;
            if (!atLo && !atHi) continue;

            selected++;
            var isMover = movers.Contains(kv.Key);
            if (isMover) missed++;
            else extra++;
            Sb.AppendLine("      " + (isMover ? "MOVED " : "kept  ") + kv.Key +
                          "  run=" + (p.RunsX ? "X" : "Z") +
                          "  span=" + F(lo) + ".." + F(hi) +
                          "  atLo=" + atLo + " atHi=" + atHi);
        }

        Sb.AppendLine("  RULE selects=" + selected + "  of which moved=" + missed + "  NOT moved (over-select)=" + extra);
        Sb.AppendLine();
    }

    private static Dictionary<string, Info> Load(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) return null;

        var map = new Dictionary<string, Info>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            map[t.name] = new Info
            {
                Pos = go.transform.InverseTransformPoint(t.position),
                RunsX = e.x >= e.z,
                Lo = e.x >= e.z ? c.x - e.x : c.z - e.z,
                Hi = e.x >= e.z ? c.x + e.x : c.z + e.z
            };
        }

        return map;
    }

    private static void Size(string label, out int w, out int d)
    {
        w = 0;
        d = 0;
        var parts = label.Split('x');
        if (parts.Length == 2)
        {
            int.TryParse(parts[0], out w);
            int.TryParse(parts[1], out d);
        }
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private struct Pair
    {
        public string Label;
        public string Wrong;
        public string Correct;
    }

    private struct Info
    {
        public Vector3 Pos;
        public bool RunsX;
        public float Lo;
        public float Hi;
    }
}
