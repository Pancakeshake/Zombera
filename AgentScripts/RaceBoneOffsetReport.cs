// RaceBoneOffsetReport.cs
// Is our garment displaced from UMA's race skeleton by a single uniform vector, or is it something else?
//
// WHY THIS MEASUREMENT AND NOT ANOTHER RENDER. Every variant so far - Shirt_Shell, the _Uma rebuilt-rig
// exports, and the fitted one - fails the same way: the garment reads as sitting too high, with the lower
// body buried. A uniform translation would produce exactly that, and a uniform translation is the one
// failure mode this project has already hit once (the reference body in uma_work.blend sat 31 mm forward
// and needed an --offset).
//
// WHY IN UNITY. A Blender FBX-to-FBX comparison is confounded: the race body imports at object scale 0.01
// and our garment at 1.0, so any import-orientation difference lands in the numbers. Here both sides are
// expressed in the SAME space on purpose:
//
//   * garment: each bone's rest position taken from the mesh's own BINDPOSES, i.e. bind[i].inverse
//     translation, which is the bone's position in MESH-LOCAL space (metres) - not the node transform,
//     which carries a harmless x100 for a garment.
//   * race   : UmaRaceBonePose.TryGetOrigin, which is UMA's own record of the race skeleton in slot space.
//
// The garment's BINDPOSES ARE USED, NOT THE SLOT'S. UmaAlignBindPosesStage already replaced the slot's
// bindposes with the race's (worstBindPoseDelta after = 0.000000), so reading the slot would compare the
// race against itself and always report zero.
//
// Run:
//   unity command run_script --file AgentScripts/RaceBoneOffsetReport.cs --entry RaceBoneOffsetReport.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RaceBoneOffsetReport
{
    private const string RaceName = "HumanMale";

    /// <summary>The item's imported MODEL, i.e. the FBX as Ingest imported it, before any alignment.</summary>
    private const string ModelPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/Model/Shirt_Shell.fbx";

    /// <summary>Under this spread the deltas are one translation; above it they are not.</summary>
    private const float UniformSpreadMetres = 0.05f;

    public static string Run()
    {
        var report = new StringBuilder();

        if (!UmaRaceBonePose.TryLoad(RaceName, out var pose, out var reason))
            return "refused: UmaRaceBonePose.TryLoad(" + RaceName + "): " + reason;

        var race = new Dictionary<string, Vector3>();
        var hashes = pose.Hashes;
        for (var i = 0; i < hashes.Count; i++)
        {
            if (!pose.TryGetName(hashes[i], out var boneName) || boneName == null)
                continue;
            if (!pose.TryGetOrigin(hashes[i], out var origin))
                continue;
            if (!race.ContainsKey(boneName))
                race[boneName] = origin;
        }

        report.AppendLine("race=" + RaceName + " poseBones=" + pose.BoneCount + " named=" + race.Count);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (prefab == null)
            return report + "\nrefused: model prefab not found: " + ModelPath;

        var renderer = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (renderer == null)
            return report + "\nrefused: no SkinnedMeshRenderer in " + ModelPath;

        var mesh = renderer.sharedMesh;
        var bones = renderer.bones;
        var bindposes = mesh.bindposes;
        report.AppendLine("garment bones=" + bones.Length + " bindposes=" + bindposes.Length +
                          " verts=" + mesh.vertexCount);

        var garment = new Dictionary<string, Vector3>();
        var count = Mathf.Min(bones.Length, bindposes.Length);
        for (var i = 0; i < count; i++)
        {
            if (bones[i] == null)
                continue;
            // bindpose maps mesh space -> bone space, so its INVERSE translation is the bone's rest
            // position in mesh-local space - the same space the vertices live in.
            var position = bindposes[i].inverse.GetColumn(3);
            garment[bones[i].name] = new Vector3(position.x, position.y, position.z);
        }

        var shared = new List<string>();
        foreach (var pair in garment)
        {
            if (race.ContainsKey(pair.Key))
                shared.Add(pair.Key);
        }

        report.AppendLine("shared bone names=" + shared.Count);
        if (shared.Count == 0)
            return report + "\nrefused: no shared bone names - cannot compare";

        var deltas = new List<KeyValuePair<string, Vector3>>(shared.Count);
        for (var i = 0; i < shared.Count; i++)
        {
            var name = shared[i];
            deltas.Add(new KeyValuePair<string, Vector3>(name, garment[name] - race[name]));
        }

        deltas.Sort((a, b) => b.Value.magnitude.CompareTo(a.Value.magnitude));

        var sum = Vector3.zero;
        for (var i = 0; i < deltas.Count; i++)
            sum += deltas[i].Value;

        var mean = sum / deltas.Count;
        var worst = deltas[0];
        var best = deltas[deltas.Count - 1];
        var median = deltas[deltas.Count / 2];

        report.AppendLine();
        report.AppendLine("delta (garment - race), metres:");
        report.AppendLine("  worst   " + worst.Value.magnitude.ToString("F4") + "  (" + worst.Key + ")");
        report.AppendLine("  median  " + median.Value.magnitude.ToString("F4") + "  (" + median.Key + ")");
        report.AppendLine("  best    " + best.Value.magnitude.ToString("F4") + "  (" + best.Key + ")");
        report.AppendLine("  mean vector = (" + mean.x.ToString("F4") + ", " + mean.y.ToString("F4") +
                          ", " + mean.z.ToString("F4") + ")");

        // The decisive number: how far the individual deltas scatter around their own mean. A pure
        // translation has ~0 spread; a pose or scale difference scatters.
        var spread = 0f;
        for (var i = 0; i < deltas.Count; i++)
        {
            var residual = (deltas[i].Value - mean).magnitude;
            if (residual > spread)
                spread = residual;
        }

        report.AppendLine("  worst residual around the mean = " + spread.ToString("F4") + " m");
        report.AppendLine();
        report.AppendLine(spread < UniformSpreadMetres
            ? "VERDICT: UNIFORM - the garment is displaced by a single translation of (" +
              mean.x.ToString("F4") + ", " + mean.y.ToString("F4") + ", " + mean.z.ToString("F4") +
              ") m. Apply the NEGATIVE of this in Blender and re-export."
            : "VERDICT: NOT UNIFORM - residual " + spread.ToString("F4") + " m >= " +
              UniformSpreadMetres.ToString("F2") + " m. A translation cannot explain this; the hypothesis is dead.");

        report.AppendLine();
        report.AppendLine("worst 12 bones:");
        for (var i = 0; i < deltas.Count && i < 12; i++)
        {
            var d = deltas[i].Value;
            report.AppendLine("    " + deltas[i].Key.PadRight(26) +
                              " d=(" + d.x.ToString("F3") + ", " + d.y.ToString("F3") + ", " +
                              d.z.ToString("F3") + ")  |d|=" + d.magnitude.ToString("F3"));
        }

        // A scale difference hides inside a translation test: if |delta| grows with distance from the
        // origin, the garment is the wrong SIZE, not the wrong place.
        var near = 0f;
        var nearCount = 0;
        var far = 0f;
        var farCount = 0;
        for (var i = 0; i < deltas.Count; i++)
        {
            var name = deltas[i].Key;
            var radius = race[name].magnitude;
            var magnitude = deltas[i].Value.magnitude;
            if (radius < 0.4f)
            {
                near += magnitude;
                nearCount++;
            }
            else if (radius > 1.2f)
            {
                far += magnitude;
                farCount++;
            }
        }

        if (nearCount > 0 && farCount > 0)
        {
            var nearMean = near / nearCount;
            var farMean = far / farCount;
            report.AppendLine();
            report.AppendLine("scale probe: mean |delta| near the origin (r<0.4) = " + nearMean.ToString("F4") +
                              " over " + nearCount + " bones; far (r>1.2) = " + farMean.ToString("F4") +
                              " over " + farCount + " bones; ratio = " + (farMean / nearMean).ToString("F3"));
            report.AppendLine("  (ratio ~1.0 means no scale difference; a ratio that tracks the radius does not)");
        }

        return report.ToString();
    }
}
