// READ-ONLY probe #3: (a) which parent hash is unresolved in umaBones (is it 'Global'?),
// (b) compares the RAW body surface bounds with the bounds produced by the plan's formula
//     p = sum w_i * raceBindPoses[hash_i].inverse * v  -- i.e. what FitMesh would grid up.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class FitMeshReviewProbe3
{
    private const string OutFile = "artifacts/fit-review-probe3.txt";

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
        var recipe = new UMAData.UMARecipe();
        race.baseRaceRecipe.Load(recipe, UMAContextBase.Instance);

        var globalHash = UMAUtils.StringToHash("Global");
        sb.AppendLine("StringToHash(\"Global\") = " + globalHash +
                      "   StringToHash(\"Position\") = " + UMAUtils.StringToHash("Position"));

        var rawHas = false;
        var raw = new Bounds();
        var warpedHas = false;
        var warped = new Bounds();
        var perSlotRaw = new StringBuilder();
        var perSlotWarp = new StringBuilder();

        for (var i = 0; i < recipe.slotDataList.Length; i++)
        {
            var asset = recipe.slotDataList[i] != null ? recipe.slotDataList[i].asset : null;
            if (asset == null || asset.meshData == null) continue;
            var d = asset.meshData;
            var hashes = d.boneNameHashes;
            var bps = d.bindPoses;
            var mw = d.ManagedBoneWeights;
            var bpv = d.ManagedBonesPerVertex;
            if (hashes == null || bps == null || mw == null || bpv == null) continue;

            // (a) unresolved parents in this slot's umaBones
            if (d.umaBones != null)
            {
                var known = new HashSet<int>();
                for (var b = 0; b < d.umaBones.Length; b++)
                    if (d.umaBones[b] != null) known.Add(d.umaBones[b].hash);
                var unresolved = new List<int>();
                for (var b = 0; b < d.umaBones.Length; b++)
                {
                    if (d.umaBones[b] == null) continue;
                    if (!known.Contains(d.umaBones[b].parent)) unresolved.Add(d.umaBones[b].parent);
                }

                sb.AppendLine("  " + asset.slotName.PadRight(20) + " umaBones=" + d.umaBones.Length +
                              " unresolvedParentHashes=" + unresolved.Count +
                              "  [0]=" + (unresolved.Count > 0 ? unresolved[0].ToString() : "-") +
                              " isGlobalHash=" + (unresolved.Count > 0 && unresolved[0] == globalHash) +
                              " isPositionHash=" + (unresolved.Count > 0 &&
                                                    unresolved[0] == UMAUtils.StringToHash("Position")) +
                              " rootBoneHashIsGlobal=" + (d.rootBoneHash == globalHash));
            }

            // (b) bounds: raw vs plan-warped
            var verts = d.vertices;
            var wi = 0;
            var n = Mathf.Min(verts.Length, bpv.Length);
            var slotRawHas = false;
            var slotRaw = new Bounds();
            var slotWarpHas = false;
            var slotWarp = new Bounds();
            for (var v = 0; v < n; v++)
            {
                var perV = bpv[v];
                var p = Vector3.zero;
                var wsum = 0f;
                for (var k = 0; k < perV; k++)
                {
                    var bw = mw[wi + k];
                    if (bw.boneIndex < 0 || bw.boneIndex >= bps.Length) continue;
                    p += bps[bw.boneIndex].inverse.MultiplyPoint3x4(verts[v]) * bw.weight;
                    wsum += bw.weight;
                }
                wi += perV;

                var rawPoint = verts[v];
                if (!slotRawHas)
                {
                    slotRaw = new Bounds(rawPoint, Vector3.zero);
                    slotRawHas = true;
                }
                else
                {
                    slotRaw.Encapsulate(rawPoint);
                }

                if (wsum <= 0.0001f) continue;
                var wp = p / wsum;
                if (!slotWarpHas)
                {
                    slotWarp = new Bounds(wp, Vector3.zero);
                    slotWarpHas = true;
                }
                else
                {
                    slotWarp.Encapsulate(wp);
                }
            }

            Append(ref rawHas, ref raw, slotRaw, slotRawHas);
            Append(ref warpedHas, ref warped, slotWarp, slotWarpHas);
            perSlotRaw.AppendLine("      " + asset.slotName.PadRight(20) + " raw    " + slotRaw);
            perSlotWarp.AppendLine("      " + asset.slotName.PadRight(20) + " warped " + slotWarp);
        }

        sb.AppendLine();
        sb.AppendLine("[C-bound] what the plan's grid would actually cover:");
        sb.AppendLine("  RAW body (all slots, slot-local rest space):");
        sb.AppendLine("    " + raw);
        sb.AppendLine("  PLAN-WARPED body (sum w * bindPose^-1 * v):");
        sb.AppendLine("    " + warped);
        sb.AppendLine("  per-slot RAW:");
        sb.Append(perSlotRaw);
        sb.AppendLine("  per-slot WARPED:");
        sb.Append(perSlotWarp);
    }

    private static void Append(ref bool has, ref Bounds acc, Bounds b, bool bHas)
    {
        if (!bHas) return;
        if (!has)
        {
            acc = b;
            has = true;
        }
        else
        {
            acc.Encapsulate(b.min);
            acc.Encapsulate(b.max);
        }
    }
}
