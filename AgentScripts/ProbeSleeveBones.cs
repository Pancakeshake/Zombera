// ProbeSleeveBones.cs
// Histogram of which body bone owns the surface nearest each fitted-garment vertex. Sleeve alignment classified ZERO
// vertices as sleeve on a shirt that plainly has sleeves, so this prints the actual correspondence instead of
// guessing at it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class ProbeSleeveBones
{
    private const string JobName = "probe-sleeve-bones";
    private const string AlignedPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_Test_TShirt_FittedAligned.asset";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName;
    }

    private static EditorJobResult Run()
    {
        if (EditorApplication.isPlaying)
            return EditorJobResult.Failure("refused: in play mode.");

        if (!UmaBodyReference.TryLoad("HumanMale", out var body, out var bodyReason) || body == null)
            return EditorJobResult.Failure("body: " + bodyReason);

        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(AlignedPath);
        if (mesh == null) return EditorJobResult.Failure("no mesh at " + AlignedPath);

        if (!UmaRaceBonePose.TryLoad("HumanMale", out var pose, out var poseReason))
            return EditorJobResult.Failure("pose: " + poseReason);

        var query = UmaBodySurfaceQuery.Build(body);
        var vertices = mesh.vertices;

        var counts = new Dictionary<string, int>();
        var byX = new Dictionary<string, int>();

        for (var i = 0; i < vertices.Length; i++)
        {
            if (!query.TryClosest(vertices[i], out var hit)) continue;

            var bone = DominantBoneNear(body, hit);
            var name = pose.TryGetName(bone, out var resolved) ? resolved : ("#" + bone);

            counts.TryGetValue(name, out var existing);
            counts[name] = existing + 1;

            var side = vertices[i].x < 0f ? "L" : "R";
            var key = side + " " + name;
            byX.TryGetValue(key, out var existingKey);
            byX[key] = existingKey + 1;
        }

        var rows = new List<KeyValuePair<string, int>>(counts);
        rows.Sort((a, b) => b.Value.CompareTo(a.Value));

        var sb = new StringBuilder();
        sb.AppendLine("garment verts = " + vertices.Length);
        sb.AppendLine("--- dominant bone of the nearest body surface ---");
        var shown = 0;
        foreach (var row in rows)
        {
            sb.AppendLine("  " + row.Key.PadRight(24) + row.Value);
            if (++shown >= 24) break;
        }

        var armKeys = new List<KeyValuePair<string, int>>();
        foreach (var row in byX)
            if (row.Key.Contains("Arm", StringComparison.OrdinalIgnoreCase))
                armKeys.Add(row);

        armKeys.Sort((a, b) => b.Value.CompareTo(a.Value));
        sb.AppendLine("--- arm-owned (side + bone) ---");
        foreach (var row in armKeys) sb.AppendLine("  " + row.Key.PadRight(26) + row.Value);

        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts", "uma-fit", "sleeve-bones.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
        return EditorJobResult.Success(sb.ToString());
    }

    private static int DominantBoneNear(UmaBodyReference body, BodySurfaceHit hit)
    {
        var triangle = hit.Triangle * 3;
        if (triangle < 0 || triangle + 2 >= body.Triangles.Length) return -1;

        var bestVertex = body.Triangles[triangle];
        var bestDistance = float.MaxValue;

        for (var corner = 0; corner < 3; corner++)
        {
            var vertex = body.Triangles[triangle + corner];
            var distance = (body.Vertices[vertex] - hit.Point).sqrMagnitude;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            bestVertex = vertex;
        }

        var offset = body.InfluenceOffset[bestVertex];
        var count = body.InfluenceCount[bestVertex];
        var best = -1;
        var bestWeight = -1f;

        for (var i = 0; i < count; i++)
        {
            var weight = body.InfluenceWeight[offset + i];
            if (weight <= bestWeight) continue;
            bestWeight = weight;
            best = body.InfluenceBoneHash[offset + i];
        }

        return best;
    }
}
