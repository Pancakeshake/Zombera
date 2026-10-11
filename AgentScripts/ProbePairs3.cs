using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Diffs three labelled wrong/correct pairs and reports, for every piece that differs, which way
///     the CORRECT file pulls it relative to the footprint centre.
/// </summary>
/// <remarks>
///     Also reports the line-mates: the pieces sharing the same run axis and seam. That distinguishes
///     "the whole run is offset" from "one piece is a thickness out of line with its neighbours".
/// </remarks>
public static class ProbePairs3
{
    private const float Cell = 3f;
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
        foreach (var pair in Pairs) Diff(pair);

        File.WriteAllText("artifacts/probe-pairs3.txt", Sb.ToString());
        Debug.Log("ProbePairs3 wrote artifacts/probe-pairs3.txt");
    }

    private static void Diff(Pair pair)
    {
        var w = 0;
        var d = 0;
        Size(pair.Label, out w, out d);
        var centreX = (w - 1) * Cell * 0.5f;
        var centreZ = (d - 1) * Cell * 0.5f;

        var wrong = Load(pair.Wrong, centreX, centreZ);
        var correct = Load(pair.Correct, centreX, centreZ);

        Sb.AppendLine("==================================================");
        Sb.AppendLine(pair.Label + "   centre=(" + F(centreX) + "," + F(centreZ) + ")");
        if (wrong == null || correct == null)
        {
            Sb.AppendLine("  MISSING wrong=" + (wrong != null) + " correct=" + (correct != null));
            return;
        }

        Sb.AppendLine("  pieces wrong=" + wrong.Count + " correct=" + correct.Count);

        var names = new List<string>();
        foreach (var k in wrong.Keys) names.Add(k);
        foreach (var k in correct.Keys)
        {
            if (!wrong.ContainsKey(k)) names.Add(k);
        }

        names.Sort();
        var moved = 0;
        foreach (var n in names)
        {
            var hasW = wrong.TryGetValue(n, out var pw);
            var hasC = correct.TryGetValue(n, out var pc);
            if (!hasW) { Sb.AppendLine("  ONLY-CORRECT " + n + " " + Describe(pc)); continue; }
            if (!hasC) { Sb.AppendLine("  ONLY-WRONG   " + n + " " + Describe(pw)); continue; }
            if ((pw.Pos - pc.Pos).magnitude < 0.0005f && Mathf.Abs(Mathf.DeltaAngle(pw.Yaw, pc.Yaw)) < 0.01f)
                continue;

            moved++;
            Sb.AppendLine("  MOVED " + n);
            Sb.AppendLine("     wrong   " + Describe(pw));
            Sb.AppendLine("     correct " + Describe(pc));
            Sb.AppendLine("     delta   " + (pc.Pos - pw.Pos).x.ToString("+0.####;-0.####;0") + "," +
                          (pc.Pos - pw.Pos).y.ToString("+0.####;-0.####;0") + "," +
                          (pc.Pos - pw.Pos).z.ToString("+0.####;-0.####;0"));
        }

        Sb.AppendLine("  moved=" + moved);
        AppendLineMates("  WRONG  ", wrong);
        AppendLineMates("  CORRECT", correct);
        Sb.AppendLine();
    }

    /// <summary>One line per seam: the piece count and how many distinct offsets off that seam exist.</summary>
    private static void AppendLineMates(string prefix, Dictionary<string, Info> map)
    {
        var groups = new Dictionary<string, SortedSet<int>>();
        foreach (var kv in map)
        {
            var key = (kv.Value.RunsX ? "X@" : "Z@") + Mathf.RoundToInt(kv.Value.Seam * 100f)
                .ToString(CultureInfo.InvariantCulture);
            if (!groups.TryGetValue(key, out var set)) groups[key] = set = new SortedSet<int>();
            set.Add(Mathf.RoundToInt(kv.Value.Across * 1000f));
        }

        foreach (var kv in groups)
        {
            if (kv.Value.Count < 2) continue;
            var list = new List<int>(kv.Value);
            var text = new StringBuilder();
            foreach (var v in list) text.Append(F(v / 1000f)).Append("  ");
            Sb.AppendLine(prefix + " STEPPED " + kv.Key + "  distinctOffsets=" + kv.Value.Count + "  " + text);
        }
    }

    private static string Describe(Info p) =>
        "pos=(" + F(p.Pos.x) + "," + F(p.Pos.y) + "," + F(p.Pos.z) + ")" +
        " yaw=" + p.Yaw.ToString("0.#", CultureInfo.InvariantCulture) +
        " run=" + (p.RunsX ? "X" : "Z") +
        " across=" + F(p.Across) +
        " seam=" + F(p.Seam) +
        " side=" + (p.Side > 0f ? "+" : "-") +
        " centre=" + F(p.Centre) +
        " towardCentre=" + (Mathf.Abs(p.Seam - p.Centre) < 0.001f || (p.Seam < p.Centre) == (p.Side > 0f) ? "Y" : "N");

    private static Dictionary<string, Info> Load(string path, float centreX, float centreZ)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) return null;

        var map = new Dictionary<string, Info>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var pos = go.transform.InverseTransformPoint(t.position);
            var runsX = r.bounds.size.x >= r.bounds.size.z;
            var across = runsX ? pos.z : pos.x;
            var centre = runsX ? centreZ : centreX;
            var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;

            map[t.name] = new Info
            {
                Pos = pos,
                Yaw = t.localEulerAngles.y,
                RunsX = runsX,
                Across = across,
                Seam = seam,
                Side = across - seam,
                Centre = centre
            };
        }

        return map;
    }

    private static void Size(string label, out int w, out int d)
    {
        w = 0;
        d = 0;
        foreach (var token in label.Split('x'))
        {
            if (w == 0) int.TryParse(token, out w);
            else int.TryParse(token, out d);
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
        public float Yaw;
        public bool RunsX;
        public float Across;
        public float Seam;
        public float Side;
        public float Centre;
    }
}
