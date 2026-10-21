// ProbeFitDisplacement.cs
// Compares the mesh handed to the fit with the mesh it produced, per vertex, and reports the largest displacements and the
// longest resulting edge.
//
// WHY. After the facet refinement the fit's own chord pass reports "26 -> 0", yet the acceptance gate then measures 24
// chords on facets whose median edge is 130 mm - facets that did not exist when the mesh went in, because the refinement
// had capped every edge at 60 mm. So the fit itself is spreading vertices apart by up to 110 mm, and the next step is to
// find out where rather than guess which pass did it.
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeFitDisplacement
{
    private const string Before = "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_Test_TShirt_Fitted.asset";
    private const string After = "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_Test_TShirt_FittedAligned.asset";

    public static string Run()
    {
        var before = AssetDatabase.LoadAssetAtPath<Mesh>(Before);
        var after = AssetDatabase.LoadAssetAtPath<Mesh>(After);
        if (before == null) return "missing " + Before;
        if (after == null) return "missing " + After;

        var a = before.vertices;
        var b = after.vertices;
        var text = new StringBuilder();
        text.AppendLine("before: " + a.Length + " verts, " + (before.triangles.Length / 3) + " tris");
        text.AppendLine("after : " + b.Length + " verts, " + (after.triangles.Length / 3) + " tris");

        if (a.Length != b.Length)
        {
            text.AppendLine("VERTEX COUNT CHANGED - cannot compare per index.");
            return text.ToString();
        }

        var moved = 0;
        var maxMove = 0f;
        var maxAt = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var distance = Vector3.Distance(a[i], b[i]);
            if (distance > 1e-5f) moved++;
            if (distance <= maxMove) continue;
            maxMove = distance;
            maxAt = i;
        }

        text.AppendLine("moved " + moved + " of " + a.Length + " vert(s); largest " +
                        (maxMove * 1000f).ToString("F1") + " mm at index " + maxAt + " " +
                        P(a[maxAt]) + " -> " + P(b[maxAt]));

        var tris = after.triangles;
        var longest = 0f;
        var longestA = 0;
        var longestB = 0;
        for (var t = 0; t + 2 < tris.Length; t += 3)
        for (var e = 0; e < 3; e++)
        {
            var from = tris[t + e];
            var to = tris[t + (e + 1) % 3];
            var length = Vector3.Distance(b[from], b[to]);
            if (length <= longest) continue;
            longest = length;
            longestA = from;
            longestB = to;
        }

        text.AppendLine("longest edge after fit: " + (longest * 1000f).ToString("F1") + " mm between " +
                        P(b[longestA]) + " and " + P(b[longestB]));
        text.AppendLine("  their pre-fit positions: " + P(a[longestA]) + " and " + P(a[longestB]));
        text.AppendLine("  moves: " + (Vector3.Distance(a[longestA], b[longestA]) * 1000f).ToString("F1") +
                        " mm and " + (Vector3.Distance(a[longestB], b[longestB]) * 1000f).ToString("F1") + " mm");

        // The ten largest moves, so a pass that flings vertices is visible as a position rather than as a count.
        var moves = new System.Collections.Generic.List<(int Index, float Distance)>(a.Length);
        for (var i = 0; i < a.Length; i++) moves.Add((i, Vector3.Distance(a[i], b[i])));
        moves.Sort((x, y) => y.Distance.CompareTo(x.Distance));

        text.AppendLine("top moves:");
        for (var k = 0; k < 10 && k < moves.Count; k++)
        {
            var index = moves[k].Index;
            text.AppendLine("  " + (moves[k].Distance * 1000f).ToString("F1") + " mm  " + P(a[index]) + " -> " +
                            P(b[index]));
        }

        return text.ToString();
    }

    private static string P(Vector3 p) =>
        "(" + p.x.ToString("F3") + ", " + p.y.ToString("F3") + ", " + p.z.ToString("F3") + ")";
}
