using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Lists, for each labelled pair and each wall line, the sign of every piece's 0.05 offset off its
///     seam in both files — so the pieces that flipped can be compared directly with the ones that did
///     not, instead of being reasoned about from a single example.
/// </summary>
public static class ProbeSignAudit
{
    private const float Cell = 3f;
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly Pair[] Pairs =
    {
        new Pair
        {
            Label = "3x5 (w=3 d=5)",
            Wrong = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5_3.prefab",
            Correct = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5_3 1.prefab"
        },
        new Pair
        {
            Label = "4x6 (w=4 d=6)",
            Wrong = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6.prefab",
            Correct = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6 1.prefab"
        },
        new Pair
        {
            Label = "6x5 (w=6 d=5)",
            Wrong = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab",
            Correct = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab"
        }
    };

    public static void Run()
    {
        Sb.Clear();
        foreach (var pair in Pairs) Diff(pair);
        File.WriteAllText("artifacts/probe-signaudit.txt", Sb.ToString());
        Debug.Log("ProbeSignAudit wrote artifacts/probe-signaudit.txt");
    }

    private static void Diff(Pair pair)
    {
        var w = 0;
        var d = 0;
        var parts = pair.Label.Split(' ')[0].Split('x');
        int.TryParse(parts[0].TrimStart('('), out w);
        int.TryParse(parts[1], out d);

        var minX = -1.5f;
        var maxX = (w - 1) * Cell + 1.5f;
        var minZ = -1.5f;
        var maxZ = (d - 1) * Cell + 1.5f;

        var wrong = Load(pair.Wrong);
        var correct = Load(pair.Correct);
        Sb.AppendLine("==================================================");
        Sb.AppendLine(pair.Label);
        if (wrong == null || correct == null)
        {
            Sb.AppendLine("  MISSING");
            return;
        }

        var rows = new List<Row>();
        foreach (var kv in correct)
        {
            var c = kv.Value;
            var sign = c.Side > 0f ? "+" : "-";
            var other = "-";
            var flipped = "no";
            if (wrong.TryGetValue(kv.Key, out var pw))
            {
                other = pw.Side > 0f ? "+" : "-";
                if (other != sign) flipped = "FLIP";
            }
            else flipped = "NEW";

            rows.Add(new Row
            {
                Name = kv.Key,
                RunsX = c.RunsX,
                Seam = c.Seam,
                SignWrong = other,
                SignCorrect = sign,
                Flipped = flipped,
                SpanLo = c.Lo,
                SpanHi = c.Hi,
                AtFace = c.RunsX
                    ? (Mathf.Abs(c.Lo - minX) < 0.08f || Mathf.Abs(c.Hi - maxX) < 0.08f)
                    : (Mathf.Abs(c.Lo - minZ) < 0.08f || Mathf.Abs(c.Hi - maxZ) < 0.08f)
            });
        }

        rows.Sort((a, b) =>
        {
            var c = a.RunsX.CompareTo(b.RunsX);
            if (c != 0) return c;
            c = a.Seam.CompareTo(b.Seam);
            return c != 0 ? c : a.SpanLo.CompareTo(b.SpanLo);
        });

        Sb.AppendLine("run | seam | span | wrong | correct | flip | atFace | name");
        foreach (var r in rows)
            Sb.AppendLine((r.RunsX ? "X" : "Z") + " | " + F(r.Seam) + " | " + F(r.SpanLo) + ".." +
                          F(r.SpanHi) + " | " + r.SignWrong + " | " + r.SignCorrect + " | " +
                          r.Flipped + " | " + (r.AtFace ? "Y" : "n") + " | " + r.Name);

        // Line-by-line: how many pieces share each seam and how many flipped.
        Sb.AppendLine("  per-line summary:");
        var lines = new Dictionary<string, int[]>();
        foreach (var r in rows)
        {
            var key = (r.RunsX ? "X@" : "Z@") + F(r.Seam);
            if (!lines.TryGetValue(key, out var v)) lines[key] = v = new int[2];
            v[0]++;
            if (r.Flipped == "FLIP") v[1]++;
        }

        foreach (var kv in lines)
            Sb.AppendLine("    " + kv.Key + "  pieces=" + kv.Value[0] + "  flipped=" + kv.Value[1]);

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

            var pos = go.transform.InverseTransformPoint(t.position);
            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            var runsX = e.x >= e.z;
            var across = runsX ? pos.z : pos.x;
            var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;

            map[t.name] = new Info
            {
                RunsX = runsX,
                Seam = seam,
                Side = across - seam,
                Lo = runsX ? c.x - e.x : c.z - e.z,
                Hi = runsX ? c.x + e.x : c.z + e.z
            };
        }

        return map;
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
        public bool RunsX;
        public float Seam;
        public float Side;
        public float Lo;
        public float Hi;
    }

    private struct Row
    {
        public string Name;
        public bool RunsX;
        public float Seam;
        public string SignWrong;
        public string SignCorrect;
        public string Flipped;
        public float SpanLo;
        public float SpanHi;
        public bool AtFace;
    }
}
