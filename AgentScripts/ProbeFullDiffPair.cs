using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Full-hierarchy diff of a labelled wrong/correct pair, with the geometry of each changed piece.
/// </summary>
/// <remarks>
///     Paths come from AgentScripts/pair-paths.txt (line 1 label, line 2 path, line 3 label, line 4
///     path) so a new pair needs no code change. For every changed interior piece it reports the run
///     axis, the seam, the offset off that seam, and whether the seam coincides with the footprint
///     centre on that axis — a centre seam is the tie the pull rule resolves to -0.05.
/// </remarks>
public static class ProbeFullDiffPair
{
    private const float Cell = 3f;
    private const float Eps = 1e-4f;
    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var wrong = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6_2 1.prefab";
        var correct = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6_2.prefab";

        var cfg = "AgentScripts/pair-paths.txt";
        if (File.Exists(cfg))
        {
            var lines = File.ReadAllLines(cfg);
            for (var i = 0; i + 1 < lines.Length; i++)
            {
                if (lines[i].Trim() == "Wrong") wrong = lines[i + 1].Trim();
                if (lines[i].Trim() == "Correct") correct = lines[i + 1].Trim();
            }
        }

        Sb.AppendLine("WRONG   " + wrong);
        Sb.AppendLine("CORRECT " + correct);

        var a = Map(wrong, out var wa, out var da);
        var b = Map(correct, out var wb, out var db);
        if (a == null || b == null)
        {
            Sb.AppendLine("MISSING wrong=" + (a != null) + " correct=" + (b != null));
            Flush();
            return;
        }

        // Footprint from whichever name parses a WxH token.
        var w = wa != 0 ? wa : wb;
        var d = da != 0 ? da : db;
        var centreX = (w - 1) * Cell * 0.5f;
        var centreZ = (d - 1) * Cell * 0.5f;
        Sb.AppendLine("footprint " + w + "x" + d + "  centreX=" + F(centreX) + "  centreZ=" + F(centreZ));
        Sb.AppendLine("objects wrong=" + a.Count + " correct=" + b.Count);
        Sb.AppendLine();

        var paths = new List<string>();
        foreach (var k in a.Keys) paths.Add(k);
        foreach (var k in b.Keys)
        {
            if (!a.ContainsKey(k)) paths.Add(k);
        }

        paths.Sort();

        var onlyWrong = 0;
        var onlyCorrect = 0;
        var changed = 0;
        foreach (var p in paths)
        {
            var hasA = a.TryGetValue(p, out var ea);
            var hasB = b.TryGetValue(p, out var eb);
            if (hasA && !hasB)
            {
                onlyWrong++;
                Sb.AppendLine("ONLY-WRONG   " + p);
                continue;
            }

            if (!hasA && hasB)
            {
                onlyCorrect++;
                Sb.AppendLine("ONLY-CORRECT " + p);
                continue;
            }

            var dp = ea.LocalPos - eb.LocalPos;
            var ds = ea.LocalScale - eb.LocalScale;
            if (dp.magnitude < 0.0005f && ds.magnitude < 0.0005f &&
                Mathf.Abs(Mathf.DeltaAngle(ea.Yaw, eb.Yaw)) < 0.05f) continue;

            changed++;
            Sb.AppendLine("DIFF " + p);
            Sb.AppendLine("     wrong   pos=(" + F(ea.LocalPos.x) + "," + F(ea.LocalPos.y) + "," +
                          F(ea.LocalPos.z) + ")");
            Sb.AppendLine("     correct pos=(" + F(eb.LocalPos.x) + "," + F(eb.LocalPos.y) + "," +
                          F(eb.LocalPos.z) + ")");
            if (ds.magnitude > 0.0005f)
                Sb.AppendLine("     scale d=(" + F(ds.x) + "," + F(ds.y) + "," + F(ds.z) + ")");

            if (!Path.GetFileName(p).StartsWith("IntWall_")) continue;
            Sb.AppendLine("     wrong   " + Classify(ea, centreX, centreZ));
            Sb.AppendLine("     correct " + Classify(eb, centreX, centreZ));
            AppendSeamMates(Sb, p, eb, b, centreX, centreZ);
        }

        Sb.AppendLine();
        Sb.AppendLine("SUMMARY onlyWrong=" + onlyWrong + " onlyCorrect=" + onlyCorrect +
                      " changed=" + changed);
        Flush();
    }

    /// <summary>Run axis, seam, offset off that seam, and whether that seam is the centre line.</summary>
    private static string Classify(Entry e, float centreX, float centreZ)
    {
        var runsX = e.Size.x >= e.Size.z;
        var across = runsX ? e.LocalPos.z : e.LocalPos.x;
        var centre = runsX ? centreZ : centreX;
        var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;

        return "run=" + (runsX ? "X" : "Z") +
               " thicknessAxis=" + (runsX ? "Z" : "X") +
               " across=" + F(across) +
               " seam=" + F(seam) +
               " offset=" + F(across - seam) +
               " centreOnAxis=" + F(centre) +
               " " + (Mathf.Abs(seam - centre) < Eps ? "TIE" : "notTie");
    }

    /// <summary>
    ///     Every other piece in the CORRECT file sharing this piece's run axis and seam, with offsets —
    ///     so it is visible whether the whole seam moved or just this one piece.
    /// </summary>
    private static void AppendSeamMates(StringBuilder sb, string changedPath, Entry changed,
        Dictionary<string, Entry> correct, float centreX, float centreZ)
    {
        var runsX = changed.Size.x >= changed.Size.z;
        var across = runsX ? changed.LocalPos.z : changed.LocalPos.x;
        var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;

        sb.AppendLine("     seam-mates in the CORRECT file (run=" + (runsX ? "X" : "Z") +
                      " seam=" + F(seam) + "):");
        var n = 0;
        foreach (var kv in correct)
        {
            if (!Path.GetFileName(kv.Key).StartsWith("IntWall_")) continue;
            if (kv.Key == changedPath) continue;

            var e = kv.Value;
            if ((e.Size.x >= e.Size.z) != runsX) continue;
            var x = runsX ? e.LocalPos.z : e.LocalPos.x;
            var s = Mathf.Round((x - 1.5f) / Cell) * Cell + 1.5f;
            if (Mathf.Abs(s - seam) > Eps) continue;

            n++;
            var along = runsX ? e.LocalPos.x : e.LocalPos.z;
            sb.AppendLine("       offset=" + F(x - s) + "  along=" + F(along) + "  " +
                          Path.GetFileName(kv.Key));
        }

        if (n == 0) sb.AppendLine("       (none — this piece is alone on its seam)");
    }

    private static void Flush()
    {
        File.WriteAllText("artifacts/probe-fulldiffpair.txt", Sb.ToString());
        Debug.Log("ProbeFullDiffPair wrote artifacts/probe-fulldiffpair.txt");
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static Dictionary<string, Entry> Map(string assetPath, out int w, out int d)
    {
        w = 0;
        d = 0;
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        if (go == null) return null;

        Size(go.name, ref w, ref d);

        var map = new Dictionary<string, Entry>();
        var root = go.transform;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var rend = t.GetComponentInChildren<Renderer>();
            map[NodePath(t, root)] = new Entry
            {
                LocalPos = t.localPosition,
                Yaw = t.localEulerAngles.y,
                LocalScale = t.localScale,
                Size = rend != null ? rend.bounds.size : Vector3.zero
            };
        }

        return map;
    }

    private static void Size(string name, ref int w, ref int d)
    {
        foreach (var token in name.Split('_'))
        {
            var parts = token.Split('x');
            if (parts.Length != 2) continue;
            if (!LeadingInt(parts[0], out var a)) continue;
            if (!LeadingInt(parts[1], out var b)) continue;
            w = a;
            d = b;
            return;
        }
    }

    private static bool LeadingInt(string s, out int value)
    {
        value = 0;
        var digits = 0;
        while (digits < s.Length && char.IsDigit(s[digits])) digits++;
        return digits > 0 && int.TryParse(s.Substring(0, digits), out value);
    }

    private static string NodePath(Transform t, Transform root)
    {
        if (t == root) return "(root)";

        var name = t.name;
        var p = t.parent;
        while (p != null && p != root)
        {
            name = p.name + "/" + name;
            p = p.parent;
        }

        return name;
    }

    private struct Entry
    {
        public Vector3 LocalPos;
        public float Yaw;
        public Vector3 LocalScale;
        public Vector3 Size;
    }
}
