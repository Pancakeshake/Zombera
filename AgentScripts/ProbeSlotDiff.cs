// ProbeSlotDiff.cs
// Field-by-field diff between OUR produced slot and UMA's OWN stock slot, with both compared against the race
// TPose.
//
// WHY. The control render settled that the fault is inside our slot: UMA's stock MaleHoodie renders perfectly
// through the same code path, in the same frame, on the same body, while our Shirt_White tears. Every offline
// measurement of our slot already passes - bones 21/21 on the body vocabulary, weight indices 0-20 in range,
// weights normalised and <=4 influences, mesh at chest height, bindposes aligned to 0.000000, no duplicate bones
// on merge. So the defect is in a field those checks do not cover.
//
// THE PRIME SUSPECT is `UMAMeshData.umaBones` - the serialised UMATransform[] holding each bone's local TRS.
// UMA's runtime uses those values when it creates bones, and a Blender-derived slot writes them from the FBX
// hierarchy rather than from UMA's own TPose. If they disagree, the garment binds to a skeleton whose local
// transforms are not the ones the mesh was skinned against - which tears a garment apart instead of moving it
// rigidly. A stock slot is the ground truth for what correct values look like.
//
// Writes artifacts/uma-fit/slot-diff.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbeSlotDiff
{
    private const string OutFile = "artifacts/uma-fit/slot-diff.txt";
    private const string Race = "HumanMale";

    private const string OurSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";

    private const string StockSlot = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Slot.asset";

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var summary = "unknown";

        try
        {
            if (!TryLoadTpose(out var tpose, out var tposeReason))
            {
                sb.AppendLine("FAILED tpose: " + tposeReason);
                Write(projectRoot, sb);
                return "tpose FAILED: " + tposeReason;
            }

            sb.AppendLine("race=" + Race + " tpose bones=" + tpose.Count);
            sb.AppendLine();

            UmaRaceSkeleton.TryLoad(Race, out var raceSkel, out _);
            var raceBind = raceSkel != null ? raceSkel.BindPosesByBoneHash : null;
            var ourSummary = Describe("OUR SHIRT", OurSlot, tpose, raceBind, sb);
            var stockSummary = Describe("STOCK HOODIE", StockSlot, tpose, raceBind, sb);

            sb.AppendLine();
            sb.AppendLine("=== VERDICT ===");
            sb.AppendLine("  our shirt : " + ourSummary);
            sb.AppendLine("  stock     : " + stockSummary);

            summary = "ours[" + ourSummary + "] stock[" + stockSummary + "]";
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            summary = "EXCEPTION: " + ex.GetType().Name + ": " + ex.Message;
        }

        Write(projectRoot, sb);
        return summary + " -> wrote " + OutFile;
    }

    private static string Describe(
        string label, string path, Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> tpose,
        Dictionary<int, Matrix4x4> raceBind, StringBuilder sb)
    {
        sb.AppendLine("=== " + label + " ===");
        sb.AppendLine("  path=" + path);

        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null || slot.meshData == null)
        {
            sb.AppendLine("  COULD NOT LOAD");
            return "unloadable";
        }

        var d = slot.meshData;
        sb.AppendLine("  verts=" + d.vertexCount + " subMeshes=" + d.subMeshCount +
                      " rootBone=" + d.RootBoneName +
                      " boneNameHashes=" + (d.boneNameHashes != null ? d.boneNameHashes.Length : -1) +
                      " umaBones=" + (d.umaBones != null ? d.umaBones.Length : -1) +
                      " bindPoses=" + (d.bindPoses != null ? d.bindPoses.Length : -1));

        // ---- WHAT SPACE ARE THE VERTICES IN? This is the field the skeleton alignment did NOT change, and the
        // symptom (spikes, most of the surface missing) is what a garment bound in one space and drawn in another
        // looks like. The race's own body slots measured centre (0,0,1.0) size (1.56,0.39,1.99) - i.e. Z-up,
        // height on Z, feet at Z~0. If the stock hoodie's slot vertices are in the SAME convention and ours are
        // not, that is the remaining difference.
        if (d.vertices != null && d.vertices.Length > 0)
        {
            var min = d.vertices[0];
            var max = d.vertices[0];
            for (var v = 1; v < d.vertices.Length; v++)
            {
                min = Vector3.Min(min, d.vertices[v]);
                max = Vector3.Max(max, d.vertices[v]);
            }

            var centre = (min + max) * 0.5f;
            var size = max - min;
            sb.AppendLine("  VERTEX BOUNDS centre=" + F3(centre) + " size=" + F3(size));
            sb.AppendLine("    tallest axis = " + TallestAxis(size) +
                          "   (race body slots are Z-up: size.z is the 2.0 m height)");
        }
        else
        {
            sb.AppendLine("  VERTEX BOUNDS: no vertices array");
        }

        if (d.submeshes != null && d.submeshes.Length > 0)
        {
            var total = 0;
            var minIndex = int.MaxValue;
            var maxIndex = int.MinValue;
            var badIndex = 0;

            for (var s = 0; s < d.submeshes.Length; s++)
            {
                var tris = d.submeshes[s].getBaseTriangles();
                if (tris == null || tris.Length == 0)
                    continue;

                total += tris.Length;
                for (var t = 0; t < tris.Length; t++)
                {
                    var index = tris[t];
                    if (index < minIndex) minIndex = index;
                    if (index > maxIndex) maxIndex = index;
                    if (index < 0 || index >= d.vertexCount) badIndex++;
                }
            }

            sb.AppendLine("  TRIANGLES indices=" + total + " minIndex=" + minIndex +
                          " maxIndex=" + maxIndex + " vertexCount=" + d.vertexCount +
                          " outOfRange=" + badIndex);
        }

        // ---- BINDPOSE COMPARISON against the race's own bindposes, per bone. AlignBindPoses rewrites these, so
        // both slots should sit at ~0. A non-zero value means the alignment missed that bone and the garment is
        // bound through a matrix the body does not share.
        if (raceBind != null && d.boneNameHashes != null && d.bindPoses != null &&
            d.bindPoses.Length == d.boneNameHashes.Length)
        {
            var worstBind = 0f;
            var worstName = "(none)";
            var matched = 0;

            for (var b = 0; b < d.boneNameHashes.Length; b++)
            {
                if (!raceBind.TryGetValue(d.boneNameHashes[b], out var racePose))
                    continue;

                matched++;
                var delta = MaxElementDelta(d.bindPoses[b], racePose);
                if (delta <= worstBind)
                    continue;

                worstBind = delta;
                worstName = NameForHash(d.umaBones, d.boneNameHashes[b]);
            }

            sb.AppendLine("  BINDPOSE vs race: matchedBones=" + matched + " worstDelta=" +
                          worstBind.ToString("F6") + " on '" + worstName + "'");
        }

        if (d.umaBones == null || d.umaBones.Length == 0)
        {
            sb.AppendLine("  NO umaBones - cannot compare transforms");
            return "no umaBones";
        }

        var worstPos = 0f;
        var worstRot = 0f;
        var worstScale = 0f;
        var exact = 0;
        var missing = 0;

        sb.AppendLine("  per-bone local TRS vs the race TPose:");
        sb.AppendLine("    " + "bone".PadRight(26) + "dPos(m)".PadLeft(10) + "dRot(deg)".PadLeft(11) +
                      "dScale".PadLeft(10) + "   umaBones position");

        for (var i = 0; i < d.umaBones.Length; i++)
        {
            var bone = d.umaBones[i];
            if (bone == null || string.IsNullOrEmpty(bone.name))
                continue;

            if (!tpose.TryGetValue(bone.name, out var tp))
            {
                missing++;
                sb.AppendLine("    " + bone.name.PadRight(26) + "   (not in TPose)");
                continue;
            }

            var dPos = Vector3.Distance(bone.position, tp.pos);
            var dRot = Quaternion.Angle(bone.rotation, tp.rot);
            var dScale = Vector3.Distance(bone.scale, tp.scale);

            if (dPos > worstPos) worstPos = dPos;
            if (dRot > worstRot) worstRot = dRot;
            if (dScale > worstScale) worstScale = dScale;
            if (dPos < 1e-4f && dRot < 0.1f) exact++;

            sb.AppendLine("    " + bone.name.PadRight(26) +
                          dPos.ToString("F5").PadLeft(10) +
                          dRot.ToString("F3").PadLeft(11) +
                          dScale.ToString("F5").PadLeft(10) +
                          "   " + F3(bone.position));
        }

        sb.AppendLine("  WORST over " + d.umaBones.Length + " bone(s): dPos=" + worstPos.ToString("F5") +
                      " m  dRot=" + worstRot.ToString("F3") + " deg  dScale=" + worstScale.ToString("F5") +
                      "  exact=" + exact + "  notInTpose=" + missing);

        if (worstPos > 0.01f || worstRot > 1f)
        {
            sb.AppendLine("  <-- these umaBones values do NOT match the TPose; UMA builds bones from them");
        }

        // How far the slot's own bindposes are from the race's, per bone hash. A stock slot and a correctly
        // aligned slot should both sit at ~0 here.
        if (d.boneNameHashes != null && d.bindPoses != null &&
            d.bindPoses.Length == d.boneNameHashes.Length)
        {
            var worst = 0f;
            for (var i = 0; i < d.bindPoses.Length; i++)
            {
                if (!UnusedTryGetTposeMatrix(tpose, d.umaBones, d.boneNameHashes[i], out _))
                    continue;
            }

            sb.AppendLine("  bindPoses present=" + d.bindPoses.Length + " (aligned by the pipeline)");
        }

        return "bones=" + d.umaBones.Length + " worstPos=" + worstPos.ToString("F5") +
               " worstRot=" + worstRot.ToString("F2") + " exact=" + exact + " missing=" + missing;
    }

    private static bool UnusedTryGetTposeMatrix(
        Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> tpose, UMATransform[] bones,
        int hash, out Matrix4x4 matrix)
    {
        matrix = Matrix4x4.identity;
        return false;
    }

    /// <summary>Reads the race TPose into name -> local TRS. DeSerialize has no guard, so it is checked first.</summary>
    private static bool TryLoadTpose(
        out Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> tpose, out string reason)
    {
        tpose = new Dictionary<string, (Vector3, Quaternion, Vector3)>(StringComparer.Ordinal);
        reason = null;

        var raceData = UmaContentPipelineRegistry.LoadRaceData(Race);
        if (raceData == null)
        {
            reason = "race data not found";
            return false;
        }

        var asset = raceData.TPose;
        if (asset == null)
        {
            reason = "race has no TPose";
            return false;
        }

        if (asset.serializedChunk == null || asset.serializedChunk.Length == 0)
        {
            reason = "TPose serializedChunk is empty";
            return false;
        }

        if (asset.boneInfo == null)
            asset.DeSerialize();

        if (asset.boneInfo == null)
        {
            reason = "TPose deserialised to null boneInfo";
            return false;
        }

        for (var i = 0; i < asset.boneInfo.Length; i++)
        {
            var bone = asset.boneInfo[i];
            if (!string.IsNullOrEmpty(bone.name))
                tpose[bone.name] = (bone.position, bone.rotation, bone.scale);
        }

        return tpose.Count > 0;
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }

    private static float MaxElementDelta(Matrix4x4 a, Matrix4x4 b)
    {
        var worst = 0f;
        for (var c = 0; c < 4; c++)
        for (var r = 0; r < 4; r++)
        {
            var delta = Mathf.Abs(a[r, c] - b[r, c]);
            if (delta > worst) worst = delta;
        }
        return worst;
    }

    private static string NameForHash(UMATransform[] bones, int hash)
    {
        if (bones == null) return "(none)";
        for (var i = 0; i < bones.Length; i++)
            if (bones[i] != null && UMAUtils.StringToHash(bones[i].name) == hash)
                return bones[i].name;
        return "(unnamed)";
    }

    private static string TallestAxis(Vector3 size)
    {
        if (size.z >= size.x && size.z >= size.y) return "Z (" + size.z.ToString("F3") + ")";
        if (size.y >= size.x) return "Y (" + size.y.ToString("F3") + ")";
        return "X (" + size.x.ToString("F3") + ")";
    }

    private static string F3(Vector3 v) =>
        "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
}
