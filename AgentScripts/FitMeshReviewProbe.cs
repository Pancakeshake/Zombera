// READ-ONLY probe for the FitMesh plan review.
// Answers, from the real assets:
//   A. RaceData.TPose -> DeSerialize -> bone names (does it contain Global/Hips/... ?)
//   B. base-recipe slot UMAMeshData shape: boneWeights (legacy) vs ManagedBoneWeights/BonesPerVertex,
//      umaBones populated?, parent = hash or index?
//   C. Is "skin at rest with the RACE bindposes" an identity on body slots?
//   D. Do the 12 ValidateRig bone names carry ANY body vertex?
//   E. What does a region fragment ("Head", "Arm", "Spine", "UpLeg", "Shoulder") actually match,
//      and how many verts / what bounds does that region have?
// Writes artifacts/fit-review-probe.txt and returns a short summary.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class FitMeshReviewProbe
{
    private const string OutFile = "artifacts/fit-review-probe.txt";
    private const float BindTolerance = 0.0001f;

    private static readonly string[] Required =
    {
        "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
        "LeftShoulder", "LeftArm", "RightShoulder", "RightArm", "LeftUpLeg", "RightUpLeg"
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var outPath = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));

        try
        {
            ProbeRace(sb, "HumanMale", "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset");
            ProbeRace(sb, "HumanFemale", "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset");
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? ".");
        File.WriteAllText(outPath, sb.ToString());
        return "wrote " + OutFile + " (" + sb.Length + " chars)";
    }

    private static void ProbeRace(StringBuilder sb, string raceName, string racePath)
    {
        sb.AppendLine("======================================================================");
        sb.AppendLine("RACE " + raceName + "  (" + racePath + ")");
        sb.AppendLine("======================================================================");

        var race = AssetDatabase.LoadAssetAtPath<RaceData>(racePath);
        if (race == null)
        {
            sb.AppendLine("  RACE ASSET MISSING");
            return;
        }

        // ---- A. TPose
        var tp = race.TPose;
        sb.AppendLine("[A] TPose asset = " + (tp == null ? "(null)" : AssetDatabase.GetAssetPath(tp)));
        if (tp != null)
        {
            tp.DeSerialize();
            var bones = tp.boneInfo ?? Array.Empty<SkeletonBone>();
            var humans = tp.humanInfo ?? Array.Empty<HumanBone>();
            sb.AppendLine("    serializedChunk bytes = " + (tp.serializedChunk == null ? -1 : tp.serializedChunk.Length));
            sb.AppendLine("    boneInfo.Length = " + bones.Length + "  humanInfo.Length = " + humans.Length);
            var names = new HashSet<string>();
            for (var i = 0; i < bones.Length; i++) names.Add(bones[i].name);
            sb.AppendLine("    contains 'Global' = " + names.Contains("Global") + ", 'Hips' = " + names.Contains("Hips"));
            var missingFromTpose = new List<string>();
            for (var i = 0; i < Required.Length; i++)
                if (!names.Contains(Required[i])) missingFromTpose.Add(Required[i]);
            sb.AppendLine("    required-12 present in TPose: " + (missingFromTpose.Count == 0
                ? "ALL 12"
                : "MISSING " + string.Join(",", missingFromTpose)));
            sb.AppendLine("    first 8 boneInfo names: ");
            for (var i = 0; i < Mathf.Min(8, bones.Length); i++)
                sb.AppendLine("       [" + i + "] " + bones[i].name + " localPos=" + bones[i].position);
        }

        // ---- B/C/D/E: base recipe slots
        if (race.baseRaceRecipe == null)
        {
            sb.AppendLine("[B] baseRaceRecipe is NULL");
            return;
        }

        var recipe = new UMAData.UMARecipe();
        race.baseRaceRecipe.Load(recipe, UMAContextBase.Instance);

        var raceBindByHash = new Dictionary<int, Matrix4x4>();
        var nameByHash = new Dictionary<int, string>();
        var weightedHashSeen = new HashSet<int>();
        var allSlotNames = new List<string>();

        // per-bone dominant-vertex accumulation, in the mesh's own space
        var dominantBoundsByHash = new Dictionary<int, Bounds>();
        var vertexTotal = 0;
        var worstRestDeviation = 0f;
        var worstRestDeviationSlot = "(none)";
        var legacyBoneWeightsSlots = 0;
        var managedBoneWeightsSlots = 0;

        sb.AppendLine();
        sb.AppendLine("[B] base recipe slot list: " + recipe.slotDataList.Length + " entries");

        for (var s = 0; s < recipe.slotDataList.Length; s++)
        {
            var entry = recipe.slotDataList[s];
            var asset = entry != null ? entry.asset : null;
            if (asset == null)
            {
                sb.AppendLine("    [" + s + "] (null slot)");
                continue;
            }

            allSlotNames.Add(asset.slotName);
            var d = asset.meshData;
            if (d == null)
            {
                sb.AppendLine("    [" + s + "] " + asset.slotName + " -> meshData NULL");
                continue;
            }

            var hashes = d.boneNameHashes ?? Array.Empty<int>();
            var bindPoses = d.bindPoses ?? Array.Empty<Matrix4x4>();
            var umaBones = d.umaBones ?? Array.Empty<UMATransform>();
            var mw = d.ManagedBoneWeights;
            var bpv = d.ManagedBonesPerVertex;
            var legacy = d.boneWeights;

            if (legacy != null && legacy.Length > 0) legacyBoneWeightsSlots++;
            if (mw != null && mw.Length > 0) managedBoneWeightsSlots++;

            sb.AppendLine("    [" + s + "] " + asset.slotName);
            sb.AppendLine("         verts=" + d.vertexCount + " submeshes=" + d.subMeshCount +
                          " rootBoneName='" + d.RootBoneName + "' rootBoneHash=" + d.rootBoneHash);
            sb.AppendLine("         boneNameHashes=" + hashes.Length + " bindPoses=" + bindPoses.Length +
                          " umaBones=" + umaBones.Length + " umaBoneCount=" + d.umaBoneCount);
            sb.AppendLine("         LEGACY boneWeights(UMABoneWeight[]) = " +
                          (legacy == null ? "null" : legacy.Length.ToString()) +
                          "   ManagedBoneWeights(BoneWeight1[]) = " + (mw == null ? "null" : mw.Length.ToString()) +
                          "   ManagedBonesPerVertex(byte[]) = " + (bpv == null ? "null" : bpv.Length.ToString()));

            // name lookup + race bindpose union
            for (var b = 0; b < umaBones.Length; b++)
            {
                if (umaBones[b] == null) continue;
                if (!nameByHash.ContainsKey(umaBones[b].hash)) nameByHash[umaBones[b].hash] = umaBones[b].name;
            }
            var count = Mathf.Min(hashes.Length, bindPoses.Length);
            for (var b = 0; b < count; b++)
                if (!raceBindByHash.ContainsKey(hashes[b])) raceBindByHash[hashes[b]] = bindPoses[b];

            // parent field: hash or index? sample a few
            if (umaBones.Length > 0)
            {
                var foundIndexLike = 0;
                var foundHashLike = 0;
                for (var b = 0; b < umaBones.Length; b++)
                {
                    var t = umaBones[b];
                    if (t == null) continue;
                    if (t.parent >= 0 && t.parent < umaBones.Length && umaBones[t.parent] != null &&
                        umaBones[t.parent].hash != t.parent) foundIndexLike++;
                    if (nameByHash.ContainsKey(t.parent)) foundHashLike++;
                }
                sb.AppendLine("         parent field: looks-like-INDEX=" + foundIndexLike +
                              "  looks-like-HASH(of a known bone)=" + foundHashLike);
                var sorted = true;
                for (var b = 1; b < umaBones.Length; b++)
                    if (umaBones[b] != null && umaBones[b - 1] != null && umaBones[b - 1].hash > umaBones[b].hash)
                    {
                        sorted = false;
                        break;
                    }
                sb.AppendLine("         umaBones sorted ascending by hash = " + sorted);
            }

            if (mw == null || bpv == null || mw.Length == 0 || bpv.Length == 0)
            {
                sb.AppendLine("         !! no usable weights on this slot (skipping rest/region math)");
                continue;
            }

            // ---- C: is skinning-at-rest with the RACE bindposes an identity?
            var verts = d.vertices;
            var wi = 0;
            var slotWorst = 0f;
            var n = Mathf.Min(verts.Length, bpv.Length);
            for (var v = 0; v < n; v++)
            {
                var perV = bpv[v];
                var p = Vector3.zero;
                var wsum = 0f;
                var bestW = -1f;
                var bestHash = 0;
                for (var k = 0; k < perV; k++)
                {
                    var bw = mw[wi + k];
                    if (bw.boneIndex < 0 || bw.boneIndex >= hashes.Length) continue;
                    var hash = hashes[bw.boneIndex];
                    Matrix4x4 bp;
                    if (raceBindByHash.TryGetValue(hash, out bp))
                    {
                        var q = bp.inverse.MultiplyPoint3x4(verts[v]);
                        p += q * bw.weight;
                        wsum += bw.weight;
                        if (bw.weight > bestW)
                        {
                            bestW = bw.weight;
                            bestHash = hash;
                        }
                    }
                    else
                    {
                        p += verts[v] * bw.weight;
                        wsum += bw.weight;
                        if (bw.weight > bestW)
                        {
                            bestW = bw.weight;
                            bestHash = hash;
                        }
                    }
                }
                wi += perV;

                if (wsum > 0.0001f)
                {
                    var dev = (p / wsum - verts[v]).magnitude;
                    if (dev > slotWorst) slotWorst = dev;
                    if (dev > worstRestDeviation)
                    {
                        worstRestDeviation = dev;
                        worstRestDeviationSlot = asset.slotName;
                    }
                }

                if (bestHash != 0)
                {
                    if (!weightedHashSeen.Contains(bestHash)) weightedHashSeen.Add(bestHash);
                    Bounds bnd;
                    if (dominantBoundsByHash.TryGetValue(bestHash, out bnd)) bnd.Encapsulate(verts[v]);
                    else
                    {
                        bnd = new Bounds(verts[v], Vector3.zero);
                    }
                    dominantBoundsByHash[bestHash] = bnd;
                }

                vertexTotal++;
            }
            sb.AppendLine("         rest-skin deviation (race bindposes vs raw vertex), worst on this slot = " +
                          slotWorst.ToString("F6"));
        }

        sb.AppendLine();
        sb.AppendLine("[B2] legacy boneWeights slots = " + legacyBoneWeightsSlots +
                      "   Managed weight slots = " + managedBoneWeightsSlots);
        sb.AppendLine("     body vertices counted = " + vertexTotal);
        sb.AppendLine("     race bindposes by hash = " + raceBindByHash.Count +
                      "   bones that actually carry weight = " + weightedHashSeen.Count);
        sb.AppendLine("     worst 'skin at rest' deviation over the whole body = " +
                      worstRestDeviation.ToString("F6") + "  (slot " + worstRestDeviationSlot + ")");

        // ---- D: do the required 12 carry any vertex?
        sb.AppendLine();
        sb.AppendLine("[D] required-12 vs the RACE's weighted bone set (base recipe):");
        for (var i = 0; i < Required.Length; i++)
        {
            var h = UMAUtils.StringToHash(Required[i]);
            var inRace = raceBindByHash.ContainsKey(h);
            var carriesWeight = weightedHashSeen.Contains(h);
            var verts = 0;
            Bounds b;
            var hasBounds = dominantBoundsByHash.TryGetValue(h, out b);
            sb.AppendLine("     " + Required[i].PadRight(16) + " inRaceBindPoses=" + inRace +
                          "  carriesBodyWeight=" + carriesWeight +
                          "  dominantBounds=" + (hasBounds ? b.ToString() : "(none)"));
        }

        // ---- E: fragments
        sb.AppendLine();
        sb.AppendLine("[E] name-fragment regions against the race's REAL bone list (" + nameByHash.Count + " names):");
        var fragments = new[] { "Hips", "LowerBack", "Spine", "Neck", "Head", "Shoulder", "Arm", "UpLeg", "Leg", "Hand", "Foot" };
        for (var f = 0; f < fragments.Length; f++)
        {
            var frag = fragments[f];
            var matched = new List<string>();
            var weightedMatched = new List<string>();
            foreach (var pair in nameByHash)
            {
                if (pair.Value.IndexOf(frag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                matched.Add(pair.Value);
                if (weightedHashSeen.Contains(pair.Key)) weightedMatched.Add(pair.Value);
            }

            var regionHasBounds = false;
            var region = new Bounds();
            foreach (var pair in nameByHash)
            {
                if (pair.Value.IndexOf(frag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                Bounds b;
                if (!dominantBoundsByHash.TryGetValue(pair.Key, out b)) continue;
                if (!regionHasBounds)
                {
                    region = b;
                    regionHasBounds = true;
                }
                else
                {
                    region.Encapsulate(b.min);
                    region.Encapsulate(b.max);
                }
            }

            sb.AppendLine("     '" + frag + "' matches " + matched.Count + " name(s), " + weightedMatched.Count +
                          " of them carry weight; regionBounds=" + (regionHasBounds ? region.ToString() : "(EMPTY)"));
            if (matched.Count <= 12)
                sb.AppendLine("         matched: " + string.Join(",", matched));
        }

        // how many of the 12 ValidateRig names exist as NAMES in the race bone list at all
        var nameList = new HashSet<string>();
        foreach (var pair in nameByHash) nameList.Add(pair.Value);
        sb.AppendLine();
        sb.AppendLine("     base-recipe bone NAME list contains " + nameList.Count + " distinct names; sample of the first 30:");
        var sortedNames = new List<string>(nameList);
        sortedNames.Sort(StringComparer.Ordinal);
        sb.AppendLine("     " + string.Join(", ", sortedNames.GetRange(0, Mathf.Min(30, sortedNames.Count))));
        sb.AppendLine("     slot names: " + string.Join(", ", allSlotNames));
    }
}
