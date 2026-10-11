using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Diffs the two 6x5 prefabs the user labelled: one wrong, one correct.
/// </summary>
/// <remarks>
///     Piece-for-piece, because the two share a footprint and (if one is a copy of the other) a layout.
///     Reports the union of piece names with both placements and the delta, so the difference is exact
///     rather than inferred — and reports it even when the difference is buried inside another wall,
///     which is precisely what cannot be seen by eye.
/// </remarks>
public static class ProbePairDiff
{
    private const string Wrong =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab";

    private const string Right =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var a = Load(Wrong);
        var b = Load(Right);
        if (a == null || b == null)
        {
            Sb.AppendLine("MISSING  wrong=" + (a != null) + "  correct=" + (b != null));
            Flush();
            return;
        }

        Sb.AppendLine("WRONG   " + Path.GetFileName(Wrong) + "  pieces=" + a.Count);
        Sb.AppendLine("CORRECT " + Path.GetFileName(Right) + "  pieces=" + b.Count);
        Sb.AppendLine();

        var names = new List<string>();
        foreach (var k in a.Keys) names.Add(k);
        foreach (var k in b.Keys)
        {
            if (!a.ContainsKey(k)) names.Add(k);
        }

        names.Sort();

        var onlyWrong = 0;
        var onlyRight = 0;
        var moved = 0;
        var same = 0;

        Sb.AppendLine("name | wrong(x,y,z) | correct(x,y,z) | delta");
        foreach (var n in names)
        {
            var hasA = a.TryGetValue(n, out var pa);
            var hasB = b.TryGetValue(n, out var pb);
            if (hasA && !hasB)
            {
                onlyWrong++;
                Sb.AppendLine("ONLY-WRONG  " + n + "  at " + P(pa));
                continue;
            }

            if (!hasA && hasB)
            {
                onlyRight++;
                Sb.AppendLine("ONLY-CORRECT " + n + "  at " + P(pb));
                continue;
            }

            var d = pa.Pos - pb.Pos;
            var rot = Mathf.DeltaAngle(pa.Yaw, pb.Yaw);
            if (d.magnitude < 0.0005f && Mathf.Abs(rot) < 0.01f)
            {
                same++;
                continue;
            }

            moved++;
            Sb.AppendLine("MOVED " + n + " | " + P(pa) + " | " + P(pb) + " | " +
                          d.x.ToString("+0.####;-0.####;0") + "," +
                          d.y.ToString("+0.####;-0.####;0") + "," +
                          d.z.ToString("+0.####;-0.####;0") +
                          "  yawDelta=" + rot.ToString("+0.#;-0.#;0"));
        }

        Sb.AppendLine();
        Sb.AppendLine("SUMMARY onlyWrong=" + onlyWrong + " onlyCorrect=" + onlyRight +
                      " moved=" + moved + " identical=" + same);
        Flush();
    }

    private static void Flush()
    {
        File.WriteAllText("artifacts/probe-pairdiff.txt", Sb.ToString());
        Debug.Log("ProbePairDiff wrote artifacts/probe-pairdiff.txt");
    }

    private static string P(Piece p) =>
        "(" + p.Pos.x.ToString("0.####", CultureInfo.InvariantCulture) + "," +
        p.Pos.y.ToString("0.####", CultureInfo.InvariantCulture) + "," +
        p.Pos.z.ToString("0.####", CultureInfo.InvariantCulture) + ")";

    private static Dictionary<string, Piece> Load(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) return null;

        var map = new Dictionary<string, Piece>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            map[t.name] = new Piece
            {
                Pos = go.transform.InverseTransformPoint(t.position),
                Yaw = t.localEulerAngles.y
            };
        }

        return map;
    }

    private struct Piece
    {
        public Vector3 Pos;
        public float Yaw;
    }
}
