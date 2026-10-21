// READ-ONLY probe #2 for the FitMesh plan review. Settles:
//   C.  What space are body-slot vertices in?  Compare, per slot:
//         A) p = sum w_i * bindPoses[i].inverse * v      (plan's formula)
//         B) p = sum w_i * bindPoses[i]         * v      (other convention)
//       against the raw vertex v.  Whichever is ~0 error tells us the semantics of bindPoses.
//   D.  Do the LEGACY boneWeights[] and the ManagedBoneWeights[] agree? (plan reads the legacy one)
//   E.  Do slot bindposes agree across slots per bone hash? (plan unions them / uses "the race's")
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class FitMeshReviewProbe2
{
    private const string OutFile = "artifacts/fit-review-probe2.txt";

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

        // cross-slot bindpose agreement per hash
        var firstHashSlot = new Dictionary<int, string>();
        var hashDisagreements = new Dictionary<int, int>();

        var slots = new List<SlotDataAsset>();
        for (var i = 0; i < recipe.slotDataList.Length; i++)
        {
            var a = recipe.slotDataList[i] != null ? recipe.slotDataList[i].asset : null;
            if (a != null && a.meshData != null) slots.Add(a);
        }

        foreach (var asset in slots)
        {
            var d = asset.meshData;
            var hashes = d.boneNameHashes;
            var bps = d.bindPoses;
            var n = Mathf.Min(hashes.Length, bps.Length);
            for (var b = 0; b < n; b++)
            {
                if (!firstHashSlot.ContainsKey(hashes[b])) firstHashSlot[hashes[b]] = asset.slotName;
            }
        }

        foreach (var asset in slots)
        {
            var d = asset.meshData;
            var hashes = d.boneNameHashes;
            var bps = d.bindPoses;
            var n = Mathf.Min(hashes.Length, bps.Length);
            for (var b = 0; b < n; b++)
            {
                var h = hashes[b];
                // find the first slot's matrix for this hash and compare
                foreach (var other in slots)
                {
                    if (other.slotName != firstHashSlot[h]) continue;
                    var oh = other.meshData.boneNameHashes;
                    var ob = other.meshData.bindPoses;
                    for (var k = 0; k < Mathf.Min(oh.Length, ob.Length); k++)
                    {
                        if (oh[k] != h) continue;
                        var delta = MaxDelta(ob[k], bps[b]);
                        if (delta > 0.0001f)
                        {
                            int c;
                            hashDisagreements.TryGetValue(h, out c);
                            hashDisagreements[h] = c + 1;
                        }
                        break;
                    }
                    break;
                }
            }
        }

        sb.AppendLine("[E] bones whose bindpose DISAGREES across slots by >1e-4 : " + hashDisagreements.Count +
                      " of " + firstHashSlot.Count);
        foreach (var pair in hashDisagreements)
            sb.AppendLine("      hash " + pair.Key + " (" + NameOf(slots, pair.Key) + ")");

        sb.AppendLine();
        sb.AppendLine("[C] space test, per slot:  errA = |sum w*bp^-1*v - v|   errB = |sum w*bp*v - v|   errRaw = |sum w*v - v|");
        sb.AppendLine("    (errA ~ 0 means bindPoses[i] IS world-to-local / inverse-bind and the vertices are already in the rest space)");

        foreach (var asset in slots)
        {
            var d = asset.meshData;
            var verts = d.vertices;
            var hashes = d.boneNameHashes;
            var bps = d.bindPoses;
            var mw = d.ManagedBoneWeights;
            var bpv = d.ManagedBonesPerVertex;
            if (mw == null || bpv == null || mw.Length == 0) continue;

            float worstA = 0f, worstB = 0f, worstRaw = 0f, worstSumErr = 0f;
            var wi = 0;
            var n = Mathf.Min(verts.Length, bpv.Length);
            for (var v = 0; v < n; v++)
            {
                var perV = bpv[v];
                var pa = Vector3.zero;
                var pb = Vector3.zero;
                var pr = Vector3.zero;
                var wsum = 0f;
                for (var k = 0; k < perV; k++)
                {
                    var bw = mw[wi + k];
                    if (bw.boneIndex < 0 || bw.boneIndex >= bps.Length) continue;
                    var bp = bps[bw.boneIndex];
                    pa += bp.inverse.MultiplyPoint3x4(verts[v]) * bw.weight;
                    pb += bp.MultiplyPoint3x4(verts[v]) * bw.weight;
                    pr += verts[v] * bw.weight;
                    wsum += bw.weight;
                }
                wi += perV;
                if (wsum <= 0.0001f) continue;
                var ea = (pa / wsum - verts[v]).magnitude;
                var eb = (pb / wsum - verts[v]).magnitude;
                var er = (pr / wsum - verts[v]).magnitude;
                if (ea > worstA) worstA = ea;
                if (eb > worstB) worstB = eb;
                if (er > worstRaw) worstRaw = er;
                var se = Mathf.Abs(wsum - 1f);
                if (se > worstSumErr) worstSumErr = se;
            }

            sb.AppendLine("    " + asset.slotName.PadRight(20) + " verts=" + n +
                          "  errA(bp^-1)=" + worstA.ToString("F6") +
                          "  errB(bp)=" + worstB.ToString("F6") +
                          "  errRaw=" + worstRaw.ToString("F6") +
                          "  maxWeightSumErr=" + worstSumErr.ToString("F6"));
        }

        sb.AppendLine();
        sb.AppendLine("[D] LEGACY boneWeights[] vs ManagedBoneWeights[] agreement, per slot:");
        foreach (var asset in slots)
        {
            var d = asset.meshData;
            var legacy = d.boneWeights;
            var mw = d.ManagedBoneWeights;
            var bpv = d.ManagedBonesPerVertex;
            if (legacy == null || mw == null || bpv == null) continue;

            var worst = 0f;
            var worstVert = -1;
            var sumLegacyWorst = 0f;
            var sumManagedWorst = 0f;
            var wi = 0;
            var n = Mathf.Min(d.vertices.Length, bpv.Length);
            for (var v = 0; v < n; v++)
            {
                var perV = bpv[v];
                var a = new List<KeyValuePair<int, float>>();
                for (var k = 0; k < perV; k++)
                {
                    var bw = mw[wi + k];
                    if (bw.weight > 0f) a.Add(new KeyValuePair<int, float>(bw.boneIndex, bw.weight));
                }
                wi += perV;

                var lg = legacy[v];
                var b = new List<KeyValuePair<int, float>>();
                if (lg.weight0 > 0f) b.Add(new KeyValuePair<int, float>(lg.boneIndex0, lg.weight0));
                if (lg.weight1 > 0f) b.Add(new KeyValuePair<int, float>(lg.boneIndex1, lg.weight1));
                if (lg.weight2 > 0f) b.Add(new KeyValuePair<int, float>(lg.boneIndex2, lg.weight2));
                if (lg.weight3 > 0f) b.Add(new KeyValuePair<int, float>(lg.boneIndex3, lg.weight3));

                var sl = 0f;
                for (var i = 0; i < b.Count; i++) sl += b[i].Value;
                var sm = 0f;
                for (var i = 0; i < a.Count; i++) sm += a[i].Value;
                if (Mathf.Abs(sl - 1f) > sumLegacyWorst) sumLegacyWorst = Mathf.Abs(sl - 1f);
                if (Mathf.Abs(sm - 1f) > sumManagedWorst) sumManagedWorst = Mathf.Abs(sm - 1f);

                if (a.Count != b.Count)
                {
                    if (worst < 1f)
                    {
                        worst = 1f;
                        worstVert = v;
                    }
                    continue;
                }
                for (var i = 0; i < a.Count; i++)
                {
                    if (a[i].Key != b[i].Key)
                    {
                        worst = 1f;
                        worstVert = v;
                        break;
                    }
                    var dw = Mathf.Abs(a[i].Value - b[i].Value);
                    if (dw > worst)
                    {
                        worst = dw;
                        worstVert = v;
                    }
                }
            }

            sb.AppendLine("    " + asset.slotName.PadRight(20) +
                          " maxWeightDiff=" + worst.ToString("F6") + " (vert " + worstVert + ")" +
                          "  legacySumErr=" + sumLegacyWorst.ToString("F6") +
                          "  managedSumErr=" + sumManagedWorst.ToString("F6"));
        }

        // A concrete worked example on the eyes slot (2 bones) so the semantics are eyeball-checkable.
        sb.AppendLine();
        sb.AppendLine("[C2] worked example, MaleEyes/FemaleEyes first vertex:");
        foreach (var asset in slots)
        {
            if (asset.slotName.IndexOf("Eyes", StringComparison.OrdinalIgnoreCase) < 0) continue;
            var d = asset.meshData;
            var v0 = d.vertices[0];
            sb.AppendLine("    slot=" + asset.slotName + " v[0]=" + v0);
            for (var b = 0; b < Mathf.Min(d.boneNameHashes.Length, d.bindPoses.Length); b++)
            {
                var bp = d.bindPoses[b];
                sb.AppendLine("      bone[" + b + "] hash=" + d.boneNameHashes[b] +
                              "  bp.t=" + bp.GetColumn(3) +
                              "  bp^-1*v=" + bp.inverse.MultiplyPoint3x4(v0) +
                              "  bp*v=" + bp.MultiplyPoint3x4(v0));
            }
            break;
        }
    }

    private static string NameOf(List<SlotDataAsset> slots, int hash)
    {
        foreach (var s in slots)
        {
            var ub = s.meshData.umaBones;
            if (ub == null) continue;
            for (var i = 0; i < ub.Length; i++)
                if (ub[i] != null && ub[i].hash == hash) return ub[i].name;
        }
        return "?";
    }

    private static float MaxDelta(Matrix4x4 a, Matrix4x4 b)
    {
        var worst = 0f;
        for (var c = 0; c < 4; c++)
            for (var r = 0; r < 4; r++)
            {
                var dd = Mathf.Abs(a[r, c] - b[r, c]);
                if (dd > worst) worst = dd;
            }
        return worst;
    }
}
