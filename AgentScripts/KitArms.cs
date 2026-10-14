// For every modular kit prefab, measures WHICH END THE ARM IS ON, from the height profile across the run axis.
//
// WHY HEIGHT AND NOT THE SOCKETS. A socket name says where a socket is; it says nothing about which end of a sofa
// the piece belongs to. The ARM is the tall side panel, and it is the only thing that makes an End an end — so
// the piece's own geometry is asked directly: how tall is the geometry at its -X extreme against its +X extreme.
//
// The viewer stands in FRONT of a sofa (the pieces face local -Z), so with +Y up the viewer's LEFT is +X.
// A LEFT-hand end therefore has its arm at +X, and a RIGHT-hand end at -X.
//
// Read-only. Writes artifacts/kit-arms.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class KitArms
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

    private static readonly string[] Kinds =
    {
        "Left_End", "Right_End", "RunPiece", "Left_Corner", "Right_Corner", "Ottoman",
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);
        report.AppendLine("KIT ARMS — which end of each piece the tall side panel is on, from its own vertices.");
        report.AppendLine("  the pieces face local -Z, so a viewer in front has +X on their LEFT:");
        report.AppendLine("  expect Left_* arm at +X, Right_* arm at -X.");
        report.AppendLine();

        var wrong = 0;
        var total = 0;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            var kind = Match(name);
            if (kind == null)
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            if (!Profile(prefab, out var minX, out var maxX, out var lowEnd, out var highEnd, out var top))
                continue;

            total++;
            var armAtHighX = highEnd > lowEnd + 0.02f;
            var armAtLowX = lowEnd > highEnd + 0.02f;
            var side = armAtHighX ? "+X (the viewer's LEFT)" : armAtLowX ? "-X (the viewer's RIGHT)"
                                                                       : "neither — no arm, an open piece";

            var wantsHigh = kind.StartsWith("Left", System.StringComparison.Ordinal);
            var wantsLow = kind.StartsWith("Right", System.StringComparison.Ordinal);
            var agrees = (!wantsHigh || armAtHighX) && (!wantsLow || armAtLowX);
            var flat = !armAtHighX && !armAtLowX;

            if (!agrees && !flat)
                wrong++;

            report.AppendLine($"  {name,-40} x[{minX:F3},{maxX:F3}]  top {top:F3}");
            report.AppendLine($"      low-end top {lowEnd:F3}   high-end top {highEnd:F3}   -> arm at {side}" +
                              (flat ? string.Empty : agrees ? "   ok" : "   !! NAME SAYS THE OTHER END"));
        }

        report.AppendLine();
        report.AppendLine($"  {total} piece(s); {wrong} whose arm is on the OPPOSITE end to their name.");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/kit-arms.txt", report.ToString());
        return $"wrote artifacts/kit-arms.txt ({total} pieces, {wrong} disagreeing)";
    }

    private static string Match(string name)
    {
        for (var i = 0; i < Kinds.Length; i++)
            if (name.StartsWith(Kinds[i], System.StringComparison.Ordinal))
                return Kinds[i];

        return null;
    }

    /// <summary>
    ///     The highest point in each third of the run axis, in the prefab root's own frame.
    /// </summary>
    /// <remarks>
    ///     A THIRD OF THE PIECE, NOT A SLICE AT THE EXTREME. The arm is a panel with thickness, and sampling only
    ///     the outermost vertices finds the arm's outer skin on one side and empty seat on the other, which reads
    ///     as an arm at both ends on a symmetric piece. A third is wide enough to contain the panel and narrow
    ///     enough to exclude the seat.
    /// </remarks>
    private static bool Profile(
        GameObject prefab, out float minX, out float maxX, out float lowEnd, out float highEnd, out float top)
    {
        minX = float.MaxValue;
        maxX = float.MinValue;
        lowEnd = float.MinValue;
        highEnd = float.MinValue;
        top = float.MinValue;

        var toRoot = prefab.transform.worldToLocalMatrix;
        var any = false;
        var points = new List<Vector3>(4096);

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var matrix = toRoot * filter.transform.localToWorldMatrix;
            var vertices = mesh.vertices;

            for (var i = 0; i < vertices.Length; i++)
            {
                var v = matrix.MultiplyPoint3x4(vertices[i]);
                points.Add(v);
                minX = Mathf.Min(minX, v.x);
                maxX = Mathf.Max(maxX, v.x);
                top = Mathf.Max(top, v.y);
                any = true;
            }
        }

        if (!any || maxX - minX < 0.05f)
            return false;

        var third = (maxX - minX) / 3f;

        for (var i = 0; i < points.Count; i++)
        {
            var v = points[i];
            if (v.x <= minX + third)
                lowEnd = Mathf.Max(lowEnd, v.y);
            else if (v.x >= maxX - third)
                highEnd = Mathf.Max(highEnd, v.y);
        }

        return true;
    }
}
