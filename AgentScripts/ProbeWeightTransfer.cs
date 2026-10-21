// ProbeWeightTransfer.cs
// REPLACES the garment's own skin weights with weights sampled from the body surface, and reports the armpit
// damage BEFORE and AFTER using the same measurement, so the result is a number rather than an impression.
//
// WHY THIS IS THE FIX TO TEST. Every structural suspect has been eliminated by measurement: bind poses match the
// race and match a working garment exactly, the weight indices are not permuted, the mesh is one clean shell in
// Blender, seams stay closed under pose, and the slot's own skeleton copy provably has no effect on the render.
// What remains is that the garment's weight BLEND disagrees with the body it covers - at the armpit the shirt is
// 56% arm while the body skin 3.5 cm away is 67% spine - so the arms swing the shirt away from the torso.
//
// THE METRIC. An edge-length ratio is used because it is scale-free and survives the avatar's own transform. The
// body is measured in the same frame as a control: it reads ~1.4x under the same pose, so any garment number is
// read against that rather than against an absolute threshold. "tris>2x" and "tris>5x" are the armpit damage
// counts that were 493 and 56 for the shirt as built.
//
// The transfer is deliberately simple: for each garment vertex take the k nearest BODY vertices in bind space and
// accumulate their weights, inverse-square by distance, then keep the four heaviest. Only bones the slot already
// declares can be stored, so dropped mass is reported rather than silently renormalised away.
//
// Runs as an EditorJobQueue job (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class ProbeWeightTransfer
{
    private const string JobName = "probe-weight-transfer";
    private const string ReportRelative = "artifacts/uma-fit/weight-transfer.txt";

    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset";
    private const string SlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";
    private const string Race = "HumanMale";

    /// <summary>Body vertices blended per garment vertex. Small, so a transfer cannot smear across the body.</summary>
    private const int Neighbours = 6;

    /// <summary>UMA and Unity both cap practical influence at four; more is dropped inconsistently.</summary>
    private const int MaxInfluences = 4;

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + " (report: " + ReportRelative + ")";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var root = new GameObject("~WeightTransfer") { hideFlags = HideFlags.DontSave };

        try
        {
            var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
                as UMAGeneratorBuiltin;
            if (generator == null)
                return Fail(projectRoot, sb, "no UMAGeneratorBuiltin in the open scene");

            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
            if (slot == null || slot.meshData == null) return Fail(projectRoot, sb, "no slot at " + SlotPath);

            var before = Measure(sb, root.transform, generator, "BEFORE (garment's own weights)", 0);
            if (before == null) return Fail(projectRoot, sb, "could not measure the garment before transfer");

            if (!Transfer(sb, slot, before)) return Fail(projectRoot, sb, "weight transfer aborted");

            var after = Measure(sb, root.transform, generator, "AFTER (weights transferred from body)", 1);
            if (after == null) return Fail(projectRoot, sb, "could not measure the garment after transfer");

            sb.AppendLine();
            sb.AppendLine("=== RESULT ===");
            sb.AppendLine("  worst edge ratio : " + before.Worst.ToString("F3") + "  ->  " + after.Worst.ToString("F3"));
            sb.AppendLine("  triangles >2x    : " + before.Over2 + "  ->  " + after.Over2);
            sb.AppendLine("  triangles >5x    : " + before.Over5 + "  ->  " + after.Over5);
            sb.AppendLine("  body control     : " + before.BodyWorst.ToString("F3") + "  ->  " +
                          after.BodyWorst.ToString("F3") + "  (unchanged is expected)");

            Write(projectRoot, sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private sealed class Sample
    {
        public Vector3[] bind;
        public Vector3[] posed;
        public NativeArray<byte> bonesPerVertex;
        public NativeArray<BoneWeight1> allWeights;
        public Transform[] bones;
        public int garmentStart;
        public float Worst;
        public float BodyWorst;
        public int Over2;
        public int Over5;
    }

    private static Sample Measure(
        StringBuilder sb, Transform parent, UMAGeneratorBuiltin generator, string title, int index)
    {
        var go = new GameObject("Transfer_" + index);
        go.transform.SetParent(parent, false);
        go.AddComponent<Animator>();
        var avatar = go.AddComponent<DynamicCharacterAvatar>();
        avatar.markNotReadable = false;
        avatar.keepAvatar = true;
        avatar.RecreateAnimatorOnRaceChange = false;
        UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
        UmaAnimationControllerUtility.EnsureAnimationController(avatar);

        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return null;

        avatar.ChangeRace(Race);
        avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
        avatar.BuildCharacter();
        if (avatar.umaData == null) return null;

        generator.GenerateSingleUMA(avatar.umaData, true);

        var animator = go.GetComponent<Animator>();
        if (animator != null) animator.enabled = false;

        var renderers = avatar.umaData.GetRenderers();
        var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
        if (renderer == null || renderer.sharedMesh == null) return null;

        var mesh = renderer.sharedMesh;
        var bind = mesh.vertices;

        var baked = new Mesh();
        Vector3[] posed;
        try
        {
            renderer.BakeMesh(baked);
            posed = baked.vertices;
        }
        finally
        {
            Object.DestroyImmediate(baked);
        }

        if (posed.Length != bind.Length) return null;

        var perVertex = mesh.GetBonesPerVertex();
        var weights = mesh.GetAllBoneWeights();

        var garmentStart = int.MaxValue;
        for (var s = mesh.subMeshCount - 1; s < mesh.subMeshCount; s++)
        {
            var tris = mesh.GetTriangles(s);
            for (var t = 0; t < tris.Length; t++)
                if (tris[t] < garmentStart) garmentStart = tris[t];
        }

        if (garmentStart == int.MaxValue || garmentStart == 0) return null;

        var sample = new Sample
        {
            bind = bind,
            posed = posed,
            bonesPerVertex = perVertex,
            allWeights = weights,
            bones = renderer.bones,
            garmentStart = garmentStart,
            Worst = 1f
        };

        for (var s = 0; s < mesh.subMeshCount; s++)
        {
            var tris = mesh.GetTriangles(s);
            var isBody = s != mesh.subMeshCount - 1;

            for (var t = 0; t + 2 < tris.Length; t += 3)
            {
                var a = tris[t];
                var b = tris[t + 1];
                var c = tris[t + 2];
                var ratio = Ratio(a, b, c, bind, posed);

                if (isBody)
                {
                    if (ratio > sample.BodyWorst) sample.BodyWorst = ratio;
                    continue;
                }

                if (ratio > sample.Worst) sample.Worst = ratio;
                if (ratio > 2f) sample.Over2++;
                if (ratio > 5f) sample.Over5++;
            }
        }

        sb.AppendLine("--- " + title + " ---");
        sb.AppendLine("  garment vertices=" + (bind.Length - garmentStart) + "  worst=" +
                      sample.Worst.ToString("F3") + "  >2x=" + sample.Over2 + "  >5x=" + sample.Over5 +
                      "  body worst=" + sample.BodyWorst.ToString("F3"));
        return sample;
    }

    private static bool Transfer(StringBuilder sb, SlotDataAsset slot, Sample sample)
    {
        var data = slot.meshData;
        var garmentVerts = sample.bind.Length - sample.garmentStart;
        if (data.vertexCount != garmentVerts)
        {
            sb.AppendLine("ABORT: slot has " + data.vertexCount + " verts but the worn garment has " +
                          garmentVerts + " - the order would not line up, so a transfer would corrupt it.");
            return false;
        }

        // The combined mesh is the authority on positions; confirm it agrees with the slot before writing anything.
        var mismatch = 0f;
        for (var i = 0; i < garmentVerts; i++)
        {
            var d = (sample.bind[sample.garmentStart + i] - data.vertices[i]).magnitude;
            if (d > mismatch) mismatch = d;
        }

        sb.AppendLine();
        sb.AppendLine("--- TRANSFER ---");
        sb.AppendLine("  worst slot/combined vertex position mismatch = " + mismatch.ToString("F6") + " m");
        if (mismatch > 0.01f)
        {
            sb.AppendLine("ABORT: vertex orders do not correspond; refusing to write a corrupt transfer.");
            return false;
        }

        // Bone NAME is the join between the combined mesh and the slot, because both index different lists.
        var slotNameToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var nameByHash = new Dictionary<int, string>();
        if (data.umaBones != null)
            for (var i = 0; i < data.umaBones.Length; i++)
            {
                var bone = data.umaBones[i];
                if (bone != null && !string.IsNullOrEmpty(bone.name)) nameByHash[bone.hash] = bone.name;
            }

        for (var i = 0; i < data.boneNameHashes.Length; i++)
            if (nameByHash.TryGetValue(data.boneNameHashes[i], out var name))
                slotNameToIndex[name] = i;

        sb.AppendLine("  slot can store " + slotNameToIndex.Count + " bone(s): " +
                      string.Join(", ", new List<string>(slotNameToIndex.Keys).GetRange(
                          0, Mathf.Min(8, slotNameToIndex.Count))) + ", ...");

        var newPerVertex = new byte[garmentVerts];
        var newWeights = new List<BoneWeight1>(garmentVerts * MaxInfluences);

        var droppedMass = 0f;
        var totalMass = 0f;
        var worstDistance = 0f;
        var accum = new Dictionary<string, float>(StringComparer.Ordinal);
        var nearest = new List<(float distanceSq, int vertex)>(Neighbours);

        for (var i = 0; i < garmentVerts; i++)
        {
            var target = sample.bind[sample.garmentStart + i];

            nearest.Clear();
            for (var b = 0; b < sample.garmentStart; b++)
            {
                var distanceSq = (sample.bind[b] - target).sqrMagnitude;
                if (nearest.Count < Neighbours)
                {
                    nearest.Add((distanceSq, b));
                    if (nearest.Count == Neighbours) nearest.Sort((x, y) => x.distanceSq.CompareTo(y.distanceSq));
                }
                else if (distanceSq < nearest[Neighbours - 1].distanceSq)
                {
                    nearest[Neighbours - 1] = (distanceSq, b);
                    nearest.Sort((x, y) => x.distanceSq.CompareTo(y.distanceSq));
                }
            }

            if (nearest.Count == 0) continue;
            if (Mathf.Sqrt(nearest[0].distanceSq) > worstDistance) worstDistance = Mathf.Sqrt(nearest[0].distanceSq);

            accum.Clear();
            for (var n = 0; n < nearest.Count; n++)
            {
                // Inverse-square keeps the closest body vertex dominant while still blending the falloff, which is
                // what stops the hard arm/spine boundary that tears the garment.
                var weight = 1f / (nearest[n].distanceSq + 1e-6f);
                var vertex = nearest[n].vertex;
                var offset = Offset(sample.bonesPerVertex, vertex);
                var count = sample.bonesPerVertex[vertex];

                for (var k = 0; k < count && offset + k < sample.allWeights.Length; k++)
                {
                    var boneWeight = sample.allWeights[offset + k];
                    if (boneWeight.weight <= 0f) continue;

                    var name = BoneName(sample.bones, boneWeight.boneIndex);
                    accum.TryGetValue(name, out var existing);
                    accum[name] = existing + boneWeight.weight * weight;
                }
            }

            if (accum.Count == 0) continue;

            var list = new List<KeyValuePair<string, float>>(accum);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));

            var sum = 0f;
            for (var k = 0; k < list.Count; k++) sum += list[k].Value;
            if (sum <= 0f) continue;

            var written = 0;
            var writtenMass = 0f;
            for (var k = 0; k < list.Count && written < MaxInfluences; k++)
            {
                if (!slotNameToIndex.TryGetValue(list[k].Key, out var slotIndex)) continue;

                var normalised = list[k].Value / sum;
                if (normalised <= 0.0001f) continue;

                newWeights.Add(new BoneWeight1 { boneIndex = slotIndex, weight = normalised });
                writtenMass += normalised;
                written++;
            }

            // Renormalise what survived so the vertex stays on the surface instead of shrinking toward the origin.
            if (writtenMass > 0f)
                for (var k = newWeights.Count - written; k < newWeights.Count; k++)
                {
                    var adjusted = newWeights[k];
                    adjusted.weight /= writtenMass;
                    newWeights[k] = adjusted;
                }

            newPerVertex[i] = (byte)written;
            droppedMass += 1f - writtenMass;
            totalMass += 1f;
        }

        data.ManagedBonesPerVertex = newPerVertex;
        data.ManagedBoneWeights = newWeights.ToArray();
        EditorUtility.SetDirty(slot);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(SlotPath, ImportAssetOptions.ForceUpdate);

        sb.AppendLine("  wrote " + garmentVerts + " vertices, " + newWeights.Count + " weight entries");
        sb.AppendLine("  worst distance to nearest body vertex = " + worstDistance.ToString("F4") + " m");
        sb.AppendLine("  weight mass lost to bones the slot does not declare = " +
                      (totalMass > 0f ? (100f * droppedMass / totalMass).ToString("F2") : "0") + "%");
        return true;
    }

    private static int Offset(NativeArray<byte> perVertex, int vertex)
    {
        var offset = 0;
        for (var v = 0; v < vertex; v++) offset += perVertex[v];
        return offset;
    }

    private static string BoneName(Transform[] bones, int index) =>
        bones != null && index >= 0 && index < bones.Length && bones[index] != null ? bones[index].name : "?" + index;

    private static float Ratio(int a, int b, int c, Vector3[] bind, Vector3[] posed)
    {
        var bindLongest = Mathf.Max(
            Vector3.Distance(bind[a], bind[b]),
            Mathf.Max(Vector3.Distance(bind[b], bind[c]), Vector3.Distance(bind[c], bind[a])));
        if (bindLongest < 1e-6f) return 1f;

        var posedLongest = Mathf.Max(
            Vector3.Distance(posed[a], posed[b]),
            Mathf.Max(Vector3.Distance(posed[b], posed[c]), Vector3.Distance(posed[c], posed[a])));
        return posedLongest / bindLongest;
    }

    private static EditorJobResult Fail(string projectRoot, StringBuilder sb, string error)
    {
        sb.AppendLine("FAILED: " + error);
        Write(projectRoot, sb);
        return EditorJobResult.Failure(error, sb.ToString());
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
