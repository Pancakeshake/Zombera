// MeasureSlotFit.cs
// Measure a garment SLOT against UMA's OWN body slots, in UMA slot space, in Unity.
//
// WHY THIS EXISTS. Every fit number this project has used so far was measured in Blender against the
// body object sitting in Master_with_UMA.blend. That body is not the mesh Unity actually wears: the
// garment fits it correctly in Blender and then, in Unity, has its back buried inside the body while
// its chest stands clear. Two references cannot both be right, and the one that matters is the one
// being worn. So measure against the race's base-recipe body slots instead.
//
// THE CONTROL IS THE POINT. MaleHoodie is UMA's own shipped garment and renders correctly, so it is
// measured with the same code against the same body. If the hoodie comes out mostly outside and the
// shirt does not, the shirt is the outlier. If both come out the same, the measurement is what is
// wrong and this approach needs rethinking - which is worth knowing before acting on the number.
//
// HOW THE DISTANCE IS COMPUTED. Nearest body VERTEX first (brute force - 6190 x 6336 squared
// distances, cheap), then refine to the exact nearest point on the triangles incident to that vertex.
// Nearest-vertex alone is not good enough to report: this project already measured it overstating
// clearance by an order of magnitude (0.0183 m reported vs 0.0015 m actual) because body vertices are
// far sparser than the body surface. The refine step gives a surface distance with no spatial index.
//
// Sign comes from the closest triangle's own normal: positive is outside the body, negative inside.
//
// Run:
//   unity command run_script --file AgentScripts/MeasureSlotFit.cs --entry MeasureSlotFit.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class MeasureSlotFit
{
    private const string Race = "HumanMale";
    private const string BodySlotFolder = "Assets/UMA/Content/Core/HumanMale/Slots/Body";
    private const string ShirtSlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_slot.asset";
    private const string HoodieSlotPath = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Slot.asset";
    private const string RtHoodieSlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_slot.asset";
    private const string ReportPath = "artifacts/probes/garment-fit.txt";

    public static string Run()
    {
        var report = new StringBuilder();

        if (!UmaRaceSkeleton.TryLoad(Race, out var skeleton, out var reason))
            return "refused: " + reason;

        var bodyNames = new HashSet<string>(skeleton.BodySlotNames);
        var body = LoadBody(bodyNames, report);
        if (body == null)
            return report.AppendLine("refused: no body geometry").ToString();

        report.AppendLine("race=" + Race + " baseRecipeSlots=" + bodyNames.Count
                          + " bodySlotsLoaded=" + body.SlotNames.Count
                          + " verts=" + body.Positions.Length + " tris=" + body.Triangles.Length / 3);
        report.AppendLine("bodySlots=" + string.Join(", ", body.SlotNames));
        report.AppendLine();

        Measure(ShirtSlotPath, "Shirt_Shell", body, report);
        YawSweep(ShirtSlotPath, "Shirt_Shell", body, report);
        ScaleSweep(ShirtSlotPath, "Shirt_Shell", body, report);
        Measure(HoodieSlotPath, "MaleHoodie (stock control)", body, report);
        Measure(RtHoodieSlotPath, "MaleHoodie_RT (ours)", body, report);

        var text = report.ToString();
        WriteReport(text);
        return text;
    }

    // ------------------------------------------------------------------ body

    private sealed class Body
    {
        public Vector3[] Positions;
        public int[] Triangles;
        public int[][] VertexTriangles;
        public List<string> SlotNames = new();
    }

    private static Body LoadBody(HashSet<string> baseSlotNames, StringBuilder report)
    {
        var guids = AssetDatabase.FindAssets("t:SlotDataAsset", new[] { BodySlotFolder });
        var positions = new List<Vector3>();
        var triangles = new List<int>();
        var slotNames = new List<string>();

        for (var g = 0; g < guids.Length; g++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[g]);
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
            if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
                continue;
            if (!baseSlotNames.Contains(slot.slotName))
                continue;

            var data = slot.meshData;
            var offset = positions.Count;
            var added = 0;
            if (data.submeshes != null)
            {
                for (var s = 0; s < data.submeshes.Length; s++)
                {
                    var tris = data.submeshes[s].getBaseTriangles();
                    if (tris != null)
                        added += tris.Length;
                }
            }

            if (added == 0)
                continue;

            slotNames.Add(slot.slotName);
            positions.AddRange(data.vertices);
            for (var s = 0; s < data.submeshes.Length; s++)
            {
                var tris = data.submeshes[s].getBaseTriangles();
                if (tris == null)
                    continue;
                for (var i = 0; i < tris.Length; i++)
                    triangles.Add(tris[i] + offset);
            }

            report.AppendLine("  body slot '" + slot.slotName + "' verts=" + data.vertices.Length
                              + " tris=" + (added / 3));
        }

        if (triangles.Count == 0)
            return null;

        var body = new Body
        {
            Positions = positions.ToArray(),
            Triangles = triangles.ToArray(),
            SlotNames = slotNames
        };

        body.VertexTriangles = new int[body.Positions.Length][];
        var counts = new int[body.Positions.Length];
        for (var t = 0; t < body.Triangles.Length; t += 3)
        {
            counts[body.Triangles[t]]++;
            counts[body.Triangles[t + 1]]++;
            counts[body.Triangles[t + 2]]++;
        }

        for (var v = 0; v < counts.Length; v++)
            body.VertexTriangles[v] = new int[counts[v]];

        var filled = new int[body.Positions.Length];
        for (var t = 0; t < body.Triangles.Length; t += 3)
        {
            for (var k = 0; k < 3; k++)
            {
                var v = body.Triangles[t + k];
                body.VertexTriangles[v][filled[v]++] = t;
            }
        }

        return body;
    }

    // ------------------------------------------------------------------ measurement

    private static void Measure(string slotPath, string label, Body body, StringBuilder report)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(slotPath);
        if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
        {
            report.AppendLine(label + ": MISSING slot " + slotPath);
            return;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var signed = SignedDistances(slot.meshData.vertices, body);
        watch.Stop();

        if (signed.Count == 0)
        {
            report.AppendLine(label + ": no samples");
            return;
        }

        var sorted = new List<float>(signed);
        sorted.Sort();
        report.AppendLine(label + "   (" + watch.ElapsedMilliseconds + " ms)");
        report.AppendLine("  all       : " + Describe(sorted));

        var centre = Mean(slot.meshData.vertices);
        var low = new List<float>();
        var high = new List<float>();
        for (var i = 0; i < sorted.Count; i++)
            (slot.meshData.vertices[i].z < centre.z ? low : high).Add(sorted[i]);
        low.Sort();
        high.Sort();
        report.AppendLine("  low_z half: " + Describe(low));
        report.AppendLine("  high_z half: " + Describe(high));
        report.AppendLine();
    }

    /// <summary>
    ///     Measure the garment in both yaw states against the SAME body.
    ///     <para>
    ///     This is the cell that was missing. The Blender fit numbers are taken BEFORE the 180 degree yaw
    ///     the exporter applies, and the slot Unity wears is the YAWED one - so comparing "Blender says
    ///     23% inside" with "Unity says 44% inside" compared two things at once and could not tell a wrong
    ///     yaw from a wrong body. Rotating the slot in place isolates the yaw: same body, same vertices,
    ///     only the rotation differs. Whichever state measures better against the body that actually wears
    ///     it is the one to ship.
    ///     </para>
    /// </summary>
    private static void YawSweep(string slotPath, string label, Body body, StringBuilder report)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(slotPath);
        if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
            return;

        var verts = slot.meshData.vertices;
        var centre = Mean(verts);
        var yaws = new[] { 0f, 180f };
        report.AppendLine(label + " yaw sweep (about its own centre, against the same body):");
        for (var y = 0; y < yaws.Length; y++)
        {
            var rotation = Quaternion.Euler(0f, yaws[y], 0f);
            var rotated = new Vector3[verts.Length];
            for (var i = 0; i < verts.Length; i++)
                rotated[i] = centre + rotation * (verts[i] - centre);
            var sorted = SignedDistances(rotated, body);
            sorted.Sort();
            report.AppendLine("  yaw " + yaws[y].ToString("F0").PadLeft(3)
                              + " : " + Describe(sorted));
        }

        report.AppendLine("  NOTE: the slot as stored is the YAWED export, so the 'yaw 180' line is what"
                          + " Unity actually wears and 'yaw 0' is the un-yawed master.");

        report.AppendLine();
    }

    /// <summary>
    ///     Re-measure the garment at a few uniform scales about its own centre.
    ///     <para>
    ///     This separates "the garment is the wrong SIZE" from "the garment is in the wrong PLACE", which
    ///     need different fixes and look identical in a render. If a scale raises the outside fraction
    ///     sharply, the master was authored against a body that is smaller than UMA's and the content
    ///     needs scaling; if no scale helps, the error is a translation or a shape mismatch and inflating
    ///     it would only make a worse garment.
    ///     </para>
    /// </summary>
    private static void ScaleSweep(string slotPath, string label, Body body, StringBuilder report)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(slotPath);
        if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
            return;

        var verts = slot.meshData.vertices;
        var centre = Mean(verts);
        var scales = new[] { 1.0f, 1.05f, 1.1f, 1.15f, 1.2f, 1.3f };
        report.AppendLine(label + " uniform scale sweep (about its own centre):");
        for (var s = 0; s < scales.Length; s++)
        {
            var scaled = new Vector3[verts.Length];
            for (var i = 0; i < verts.Length; i++)
                scaled[i] = centre + (verts[i] - centre) * scales[s];
            var sorted = SignedDistances(scaled, body);
            sorted.Sort();
            report.AppendLine("  x" + scales[s].ToString("F2") + " : " + Describe(sorted));
        }

        report.AppendLine();
    }

    private static string Describe(List<float> ordered)
    {
        if (ordered.Count == 0)
            return "none";
        var at = new System.Func<double, float>(p =>
            ordered[Mathf.Clamp((int)(ordered.Count * p), 0, ordered.Count - 1)]);
        var inside = 0;
        for (var i = 0; i < ordered.Count; i++)
            if (ordered[i] < 0f) inside++;
        return "median=" + (at(0.5) * 1000f).ToString("F1") + " mm"
               + "  p05=" + (at(0.05) * 1000f).ToString("F1")
               + "  p95=" + (at(0.95) * 1000f).ToString("F1")
               + "  min=" + (ordered[0] * 1000f).ToString("F1")
               + "  max=" + (ordered[ordered.Count - 1] * 1000f).ToString("F1")
               + "  inside=" + (100f * inside / ordered.Count).ToString("F1") + "%";
    }

    private static Vector3 Mean(Vector3[] points)
    {
        var sum = Vector3.zero;
        for (var i = 0; i < points.Length; i++)
            sum += points[i];
        return sum / points.Length;
    }

    /// <summary>Signed distance from each garment vertex to the body SURFACE, in metres.</summary>
    private static List<float> SignedDistances(Vector3[] garment, Body body)
    {
        var result = new List<float>(garment.Length);
        for (var g = 0; g < garment.Length; g++)
        {
            var point = garment[g];

            var nearest = 0;
            var best = float.MaxValue;
            for (var v = 0; v < body.Positions.Length; v++)
            {
                var d = (body.Positions[v] - point).sqrMagnitude;
                if (d >= best)
                    continue;
                best = d;
                nearest = v;
            }

            var closest = body.Positions[nearest];
            var closestNormal = Vector3.up;
            var bestSurface = float.MaxValue;
            var incident = body.VertexTriangles[nearest];
            for (var i = 0; i < incident.Length; i++)
            {
                var t = incident[i];
                var a = body.Positions[body.Triangles[t]];
                var b = body.Positions[body.Triangles[t + 1]];
                var c = body.Positions[body.Triangles[t + 2]];
                var candidate = ClosestPointOnTriangle(point, a, b, c);
                var d = (candidate - point).sqrMagnitude;
                if (d >= bestSurface)
                    continue;
                bestSurface = d;
                closest = candidate;
                closestNormal = Vector3.Cross(b - a, c - a).normalized;
            }

            result.Add(Vector3.Dot(point - closest, closestNormal));
        }

        return result;
    }

    /// <summary>Closest point on triangle abc to point p (Ericson, Real-Time Collision Detection).</summary>
    private static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        var d1 = Vector3.Dot(ab, ap);
        var d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f)
            return a;

        var bp = p - b;
        var d3 = Vector3.Dot(ab, bp);
        var d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3)
            return b;

        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            return a + ab * (d1 / (d1 - d3));

        var cp = p - c;
        var d5 = Vector3.Dot(ab, cp);
        var d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6)
            return c;

        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            return a + ac * (d2 / (d2 - d6));

        var va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));

        var denominator = 1f / (va + vb + vc);
        var v = vb * denominator;
        var w = vc * denominator;
        return a + ab * v + ac * w;
    }

    private static void WriteReport(string text)
    {
        var root = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(root))
            return;
        var absolute = Path.Combine(root, ReportPath.Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(absolute);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(absolute, text);
    }
}
