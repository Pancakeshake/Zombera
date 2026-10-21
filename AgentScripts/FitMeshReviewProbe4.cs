// READ-ONLY probe #4: can the skeleton hierarchy (parentage + local TRS) be built from ONE source?
// Compare RaceData.TPose.boneInfo (after DeSerialize) with the base-recipe slots' umaBones[]:
//   - which names are in each
//   - do the local TRS values agree?
//   - is the TPose list depth-first pre-order (recoverable parentage) or flat?
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class FitMeshReviewProbe4
{
    private const string OutFile = "artifacts/fit-review-probe4.txt";

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var outPath = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            Probe(sb, "HumanMale", "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset");
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION " + ex);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? ".");
        File.WriteAllText(outPath, sb.ToString());
        return "wrote " + OutFile + " (" + sb.Length + " chars)";
    }

    private static void Probe(StringBuilder sb, string label, string racePath)
    {
        sb.AppendLine("=== " + label + " ===");
        var race = AssetDatabase.LoadAssetAtPath<RaceData>(racePath);
        var tp = race.TPose;
        tp.DeSerialize();
        var bones = tp.boneInfo;

        var tposeByName = new Dictionary<string, SkeletonBone>();
        var tposeOrder = new List<string>();
        for (var i = 0; i < bones.Length; i++)
        {
            if (!tposeByName.ContainsKey(bones[i].name)) tposeByName[bones[i].name] = bones[i];
            tposeOrder.Add(bones[i].name);
        }

        sb.AppendLine("TPose boneInfo = " + bones.Length + " (order preserved as read from the chunk)");
        sb.AppendLine("TPose order[0..12] = " + string.Join(", ", tposeOrder.GetRange(0, Mathf.Min(13, tposeOrder.Count))));

        var recipe = new UMAData.UMARecipe();
        race.baseRaceRecipe.Load(recipe, UMAContextBase.Instance);

        var umaByName = new Dictionary<string, UMATransform>();
        var weightedNames = new HashSet<string>();
        for (var i = 0; i < recipe.slotDataList.Length; i++)
        {
            var a = recipe.slotDataList[i] != null ? recipe.slotDataList[i].asset : null;
            if (a == null || a.meshData == null) continue;
            var ub = a.meshData.umaBones;
            if (ub != null)
                for (var b = 0; b < ub.Length; b++)
                    if (ub[b] != null && !umaByName.ContainsKey(ub[b].name)) umaByName[ub[b].name] = ub[b];

            // names that actually carry weight (index -> boneNameHashes)
            var hashes = a.meshData.boneNameHashes;
            if (hashes != null)
                for (var h = 0; h < hashes.Length; h++) weightedNames.Add(h.ToString() + ":" + hashes[h]);
        }

        sb.AppendLine("umaBones union across slots = " + umaByName.Count + " distinct names");

        var onlyTpose = new List<string>();
        foreach (var pair in tposeByName)
            if (!umaByName.ContainsKey(pair.Key)) onlyTpose.Add(pair.Key);
        var onlyUma = new List<string>();
        foreach (var pair in umaByName)
            if (!tposeByName.ContainsKey(pair.Key)) onlyUma.Add(pair.Key);

        sb.AppendLine("names ONLY in TPose (" + onlyTpose.Count + "): " + string.Join(", ", onlyTpose));
        sb.AppendLine("names ONLY in umaBones (" + onlyUma.Count + "): " + string.Join(", ", onlyUma));

        // Compare local TRS for shared names
        var worstPos = 0f;
        var worstRot = 0f;
        var worstScale = 0f;
        string worstPosName = "-";
        foreach (var pair in umaByName)
        {
            SkeletonBone sbT;
            if (!tposeByName.TryGetValue(pair.Key, out sbT)) continue;
            var u = pair.Value;
            var dp = (sbT.position - u.position).magnitude;
            if (dp > worstPos)
            {
                worstPos = dp;
                worstPosName = pair.Key;
            }
            var dr = Quaternion.Angle(sbT.rotation, u.rotation);
            if (dr > worstRot) worstRot = dr;
            var ds = (sbT.scale - u.scale).magnitude;
            if (ds > worstScale) worstScale = ds;
        }

        sb.AppendLine("local TRS disagreement over shared names: worstPos=" + worstPos.ToString("F6") +
                      " ('" + worstPosName + "')  worstRotDeg=" + worstRot.ToString("F4") +
                      "  worstScaleDelta=" + worstScale.ToString("F6"));

        // Are the TPose local positions usable as a hierarchy? Show a chain.
        sb.AppendLine();
        sb.AppendLine("chain sample (umaBones parent hashes resolved to names):");
        var chain = new[] { "Hips", "SpineAdjust", "Spine1Adjust", "NeckAdjust", "HeadAdjust", "LeftArmAdjust", "LeftUpLegAdjust" };
        for (var c = 0; c < chain.Length; c++)
        {
            UMATransform u;
            if (!umaByName.TryGetValue(chain[c], out u))
            {
                sb.AppendLine("   " + chain[c] + " : NOT in umaBones");
                continue;
            }

            var parentName = "?(" + u.parent + ")";
            foreach (var p in umaByName)
                if (p.Value.hash == u.parent)
                {
                    parentName = p.Key;
                    break;
                }

            UMATransform pu;
            sb.AppendLine("   " + chain[c].PadRight(16) + " pos=" + u.position + "  rot=" + u.rotation.eulerAngles +
                          "  scale=" + u.scale + "  parent=" + parentName);
            if (umaByName.TryGetValue(chain[c] + "x", out pu)) { }
        }

        sb.AppendLine();
        sb.AppendLine("TPose entries for the same chain (local TRS as stored):");
        for (var c = 0; c < chain.Length; c++)
        {
            SkeletonBone b;
            if (!tposeByName.TryGetValue(chain[c], out b))
            {
                sb.AppendLine("   " + chain[c] + " : NOT in TPose");
                continue;
            }
            sb.AppendLine("   " + chain[c].PadRight(16) + " pos=" + b.position + "  rot=" + b.rotation.eulerAngles +
                          "  scale=" + b.scale);
        }
    }
}
