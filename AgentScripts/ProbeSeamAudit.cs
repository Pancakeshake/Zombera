using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Audits every generated residential building for interior-wall seam consistency.
/// </summary>
/// <remarks>
///     Two questions per building:
///     1. Does every piece pull 0.05 toward the footprint centre on its thickness axis (+ at a tie)?
///     2. Do two COLLINEAR pieces on ONE seam ever sit at different across values? That is a full
///        wall-thickness step between runs that should butt, and it is what reads as a crease.
/// </remarks>
public static class ProbeSeamAudit
{
    private const float Cell = 3f;
    private const float Eps = 1e-3f;

    private static readonly List<string> Files = new List<string>();
    private static readonly StringBuilder Sb = new StringBuilder();

    private static int _files;
    private static int _pieces;
    private static int _mismatch;
    private static int _disagreements;

    public static void Run()
    {
        Files.Clear();
        Sb.Clear();
        _files = _pieces = _mismatch = _disagreements = 0;

        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        foreach (var f in Directory.GetFiles(root, "*.prefab", SearchOption.AllDirectories))
        {
            var p = f.Replace('\\', '/');
            if (p.Contains("Proxy")) continue;
            Files.Add(p);
        }

        Files.Sort();
        foreach (var path in Files) Audit(path);

        Sb.AppendLine();
        Sb.AppendLine("TOTALS  files=" + _files + "  pieces=" + _pieces +
                      "  ruleMismatches=" + _mismatch + "  sameSeamDisagreements=" + _disagreements);
        File.WriteAllText("artifacts/probe-seamaudit.txt", Sb.ToString());
        Debug.Log("ProbeSeamAudit: files=" + _files + " pieces=" + _pieces +
                  " mismatches=" + _mismatch + " disagreements=" + _disagreements);
    }

    private static void Audit(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null)
        {
            Sb.AppendLine("MISSING " + path);
            return;
        }

        var pieces = new List<Transform>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("IntWall_")) pieces.Add(t);
        }

        if (pieces.Count == 0)
        {
            Sb.AppendLine("---- " + Path.GetFileNameWithoutExtension(path) + " ---- (no interior pieces)");
            return;
        }

        _files++;
        // The footprint centre comes from the grid, NOT from the renderer bounds: props and porches
        // skew the bounds (a 4x4 measured 4.097 on X), which silently turns every real tie into a
        // false mismatch.
        var measured = BoundsCentre(go, out var nameW, out var nameD);
        var centre = new Vector3((nameW - 1) * Cell * 0.5f, 0f, (nameD - 1) * Cell * 0.5f);
        Sb.AppendLine("---- " + Path.GetFileNameWithoutExtension(path) + " ----");
        Sb.AppendLine("  pieces=" + pieces.Count +
                      "  nameCentre=(" + centre.x.ToString("0.###") + "," + centre.z.ToString("0.###") + ")" +
                      "  boundsCentre=(" + measured.x.ToString("0.###") + "," + measured.z.ToString("0.###") + ")");

        var rows = new List<Piece>();
        foreach (var t in pieces)
        {
            var p = Describe(go.transform, t);
            if (p == null) continue;
            rows.Add(p);
            _pieces++;

            // Below the centre the pull is +, above it is -, and on the centre seam either is legal.
            var centreHere = centreOn(p.RunAlongX, centre);
            var seamMinusCentre = p.Seam - centreHere;
            var isTie = Mathf.Abs(seamMinusCentre) < Eps;
            var towardCentre = isTie || (seamMinusCentre < 0f) == (p.Side > 0f);
            if (towardCentre) continue;

            _mismatch++;
            Sb.AppendLine("  MISMATCH " + p.Name + "  across=" + p.Across.ToString("0.####") +
                          " seam=" + p.Seam.ToString("0.####") +
                          " centre=" + centreHere.ToString("0.####") +
                          " side=" + (p.Side > 0f ? "+" : "-"));
        }

        {
            var ties = 0;
            var plus = 0;
            foreach (var r in rows)
            {
                if (Mathf.Abs(r.Seam - centreOn(r.RunAlongX, centre)) >= Eps) continue;
                ties++;
                if (r.Side > 0f) plus++;
            }

            if (ties > 0) Sb.AppendLine("  ties=" + ties + " onPlusSide=" + plus);
        }

        ReportDisagreements(rows);
    }

    private static void ReportDisagreements(List<Piece> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        for (var j = i + 1; j < rows.Count; j++)
        {
            var a = rows[i];
            var b = rows[j];
            if (a.RunAlongX != b.RunAlongX) continue;
            if (Mathf.Abs(a.Seam - b.Seam) > Eps) continue;
            if (Mathf.Abs(a.Across - b.Across) < Eps) continue;

            _disagreements++;
            Sb.AppendLine("  DISAGREE seam " + a.Seam.ToString("0.####") + " run " +
                          (a.RunAlongX ? "X" : "Z") + ": " +
                          a.Name + "@" + a.Across.ToString("0.####") + "  vs  " +
                          b.Name + "@" + b.Across.ToString("0.####") +
                          "   step=" + Mathf.Abs(a.Across - b.Across).ToString("0.####"));
        }
    }

    private static float centreOn(bool runAlongX, Vector3 c) => runAlongX ? c.z : c.x;

    private static Piece Describe(Transform root, Transform t)
    {
        var r = t.GetComponentInChildren<Renderer>();
        if (r == null) return null;

        var lp = root.InverseTransformPoint(t.position);
        var size = r.bounds.size;
        var runAlongX = size.x >= size.z;
        var across = runAlongX ? lp.z : lp.x;
        var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;

        return new Piece
        {
            Name = t.name,
            RunAlongX = runAlongX,
            Across = across,
            Seam = seam,
            Side = across - seam
        };
    }

    private static Vector3 BoundsCentre(GameObject go, out int nameW, out int nameD)
    {
        var rs = go.GetComponentsInChildren<Renderer>(true);
        var has = false;
        var b = new Bounds();
        foreach (var r in rs)
        {
            if (r is ParticleSystemRenderer) continue;
            if (!has)
            {
                b = r.bounds;
                has = true;
            }
            else b.Encapsulate(r.bounds);
        }

        GetSize(go.name, out nameW, out nameD);
        return has ? b.center : Vector3.zero;
    }

    private static void GetSize(string name, out int w, out int d)
    {
        w = 0;
        d = 0;
        foreach (var token in name.Split('_'))
        {
            var parts = token.Split('x');
            if (parts.Length != 2) continue;
            if (!LeadingInt(parts[0], out var a)) continue;
            // "Residential_1_Bedroom_6x5 1" — a Windows copy suffix. Parse the leading digits instead
            // of failing, which would leave the centre at (0,0) and turn every tie into a mismatch.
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

    private sealed class Piece
    {
        public string Name;
        public bool RunAlongX;
        public float Across;
        public float Seam;
        public float Side;
    }
}
