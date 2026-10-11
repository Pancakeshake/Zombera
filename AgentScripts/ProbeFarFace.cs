using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Tests the far-face rule across every interior piece in every residential prefab: each END of a
///     wall should sit on the FAR face of the perpendicular wall it meets, not its near face.
/// </summary>
/// <remarks>
///     Per end the wanted shift is (farFace - endCoordinate). If both ends of a piece want the same
///     shift, the rule is self-consistent for that piece and the shift can be applied along the run
///     without opening a gap at the other end. If the two ends disagree, the piece is reported and
///     skipped — that disagreement count is the honest measure of how safe the rule is.
/// </remarks>
public static class ProbeFarFace
{
    private const float Cell = 3f;
    private const float Eps = 0.0002f;
    private const float MaxShift = 0.15f;

    private static readonly StringBuilder Sb = new StringBuilder();
    private static int _files;
    private static int _pieces;
    private static int _agreeMove;
    private static int _disagree;
    private static int _noNeighbour;
    private static int _doorSkipped;
    private static readonly List<float> Shifts = new List<float>();

    public static void Run()
    {
        Sb.Clear();
        _files = _pieces = _agreeMove = _disagree = _noNeighbour = _doorSkipped = 0;
        Shifts.Clear();

        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        var files = new List<string>();
        foreach (var f in Directory.GetFiles(root, "*.prefab", SearchOption.AllDirectories))
        {
            var p = f.Replace('\\', '/');
            if (!p.Contains("Proxy")) files.Add(p);
        }

        files.Sort();
        foreach (var p in files) Audit(p);

        Sb.AppendLine();
        Sb.AppendLine("TOTALS files=" + _files + " pieces=" + _pieces);
        Sb.AppendLine("  agree and need a shift = " + _agreeMove);
        Sb.AppendLine("  ends disagree (skip)   = " + _disagree);
        Sb.AppendLine("  no perpendicular neighbour = " + _noNeighbour);
        Sb.AppendLine("  door/frame reported separately = " + _doorSkipped);
        Sb.AppendLine("  shift magnitudes seen:");
        var hist = new Dictionary<int, int>();
        foreach (var s in Shifts)
        {
            var k = Mathf.RoundToInt(s * 1000f);
            if (!hist.ContainsKey(k)) hist[k] = 0;
            hist[k]++;
        }

        var keys = new List<int>(hist.Keys);
        keys.Sort();
        foreach (var k in keys) Sb.AppendLine("    " + (k / 1000f).ToString("0.###") + " m  x" + hist[k]);

        File.WriteAllText("artifacts/probe-farface.txt", Sb.ToString());
        Debug.Log("ProbeFarFace move=" + _agreeMove + " disagree=" + _disagree + " none=" + _noNeighbour);
    }

    private static void Audit(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) return;

        var all = new List<P>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            var runsX = e.x >= e.z;
            all.Add(new P
            {
                Name = t.name,
                IsDoor = t.name.IndexOf("Door", System.StringComparison.Ordinal) >= 0,
                RunsX = runsX,
                RunLo = runsX ? c.x - e.x : c.z - e.z,
                RunHi = runsX ? c.x + e.x : c.z + e.z,
                AcrossLo = runsX ? c.z - e.z : c.x - e.x,
                AcrossHi = runsX ? c.z + e.z : c.x + e.x
            });
        }

        if (all.Count == 0) return;
        _files++;

        var local = new StringBuilder();
        foreach (var p in all)
        {
            _pieces++;
            var wantLo = Want(p, p.RunLo, all);
            var wantHi = Want(p, p.RunHi, all);

            if (float.IsNaN(wantLo) && float.IsNaN(wantHi))
            {
                _noNeighbour++;
                continue;
            }

            // A missing neighbour imposes no constraint; take the other end's answer.
            var lo = float.IsNaN(wantLo) ? wantHi : wantLo;
            var hi = float.IsNaN(wantHi) ? wantLo : wantHi;

            if (Mathf.Abs(lo) < Eps && Mathf.Abs(hi) < Eps) continue;   // already buried

            if (Mathf.Abs(lo - hi) > Eps)
            {
                _disagree++;
                local.AppendLine("  DISAGREE " + p.Name + "  lo wants " + F(lo) + "  hi wants " + F(hi));
                continue;
            }

            if (Mathf.Abs(lo) > MaxShift)
            {
                _disagree++;
                local.AppendLine("  TOO-BIG " + p.Name + "  wants " + F(lo));
                continue;
            }

            _agreeMove++;
            if (p.IsDoor) _doorSkipped++;
            Shifts.Add(lo);
        }

        if (local.Length > 0)
        {
            Sb.AppendLine("---- " + Path.GetFileNameWithoutExtension(path) + " ----");
            Sb.Append(local);
        }
    }

    /// <summary>Wanted shift for one end, or NaN when no perpendicular wall meets it.</summary>
    /// <remarks>
    ///     For a perpendicular neighbour q, its THICKNESS axis is p's RUN axis. So the band the end must
    ///     fall inside is q's ACROSS band, and the transverse overlap to check is p's ACROSS band
    ///     against q's RUN span. An earlier version compared across-to-across and rejected every real
    ///     neighbour, which is why it reported zero actionable pieces.
    /// </remarks>
    private static float Want(P p, float end, List<P> all)
    {
        var best = float.NaN;
        foreach (var q in all)
        {
            if (ReferenceEquals(q, p) || q.RunsX == p.RunsX) continue;

            if (end < q.AcrossLo - Eps || end > q.AcrossHi + Eps) continue;

            var overlapLo = Mathf.Max(p.AcrossLo, q.RunLo);
            var overlapHi = Mathf.Min(p.AcrossHi, q.RunHi);
            if (overlapHi - overlapLo <= 0.0001f) continue;

            var near = Mathf.Min(q.AcrossLo, q.AcrossHi);
            var far = Mathf.Max(q.AcrossLo, q.AcrossHi);
            if (Mathf.Abs(end - far) < Mathf.Abs(end - near)) return 0f;   // already on the far face

            best = far - end;
        }

        return best;
    }

    private static string F(float v) => v.ToString("+0.####;-0.####;0", CultureInfo.InvariantCulture);

    private sealed class P
    {
        public string Name;
        public bool IsDoor;
        public bool RunsX;
        public float RunLo;
        public float RunHi;
        public float AcrossLo;
        public float AcrossHi;
    }
}
