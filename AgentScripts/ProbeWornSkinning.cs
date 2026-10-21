// ProbeWornSkinning.cs
// Build a dressed avatar and evaluate its skinning ON THE CPU, then report the vertices that end up
// furthest out along X together with the bones that drive them. That is the sleeve question answered by
// measurement: if the sleeve tips are driven by arm bones they are following the arm, and if they are
// driven by torso bones the slot's weights have been re-indexed during the merge.
//
// WHY. The produced MaleHoodie_RT slot and UMA's stock MaleHoodie slot are functionally identical - same
// vertices, same 31 bone name hashes, identical umaBones rest transforms, identical bind poses to 1e-6,
// equivalent weights per bone, bones = null on both - yet the stock hoodie renders fitted and ours renders
// with the sleeves stuck out. Every asset-side field has been compared, so what is left is the RUNTIME
// merge: the slot lists the same 31 bones in a DIFFERENT ORDER, and if the merge indexes bones by position
// rather than by name hash, the garment's weights land on the wrong bones.
//
// Read-only apart from the temporary preview objects it destroys on the way out.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeWornSkinning.cs --entry ProbeWornSkinning.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeWornSkinning
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";
    private const string Race = "HumanMale";

    private const string MineRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_Recipe.asset";

    private const string StockRecipe = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset";

    private const string MineSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_slot.asset";

    private const string StockSlot = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Slot.asset";

    public static string Run()
    {
        var report = new StringBuilder();

        report.AppendLine("--- slot bone hash ORDER (position 0..30) ---");
        ReportOrder(report, "mine ", MineSlot);
        ReportOrder(report, "stock", StockSlot);

        SceneDirtiness.ClearForTests("before skinning probe");
        if (SceneManager.GetActiveScene().name != SceneName)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
        {
            return report.AppendLine("no UMAGeneratorBuiltin").ToString();
        }

        Probe(report, generator, "MINE ", MineRecipe);
        Probe(report, generator, "STOCK", StockRecipe);
        return report.ToString();
    }

    private static void ReportOrder(StringBuilder report, string label, string slotPath)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(slotPath);
        if (slot == null || slot.meshData == null)
        {
            report.AppendLine(label + ": <missing>");
            return;
        }

        var hashes = slot.meshData.boneNameHashes;
        report.AppendLine(label + ": " + string.Join(", ", hashes.Select(h => h.ToString())));
    }

    private static void Probe(StringBuilder report, UMAGeneratorBuiltin generator, string label, string recipePath)
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath);
        if (recipe == null)
        {
            report.AppendLine();
            report.AppendLine(label + ": no recipe at " + recipePath);
            return;
        }

        report.AppendLine();
        report.AppendLine("================ " + label + " " + recipe.name + " ================");

        var root = new GameObject("~SkinProbe" + label.Trim());
        root.hideFlags = HideFlags.DontSave;
        try
        {
            var avatar = UmaDressedAvatar.Build(root.transform, "Probe" + label.Trim(), Race, recipe, generator);
            var skin = avatar != null ? avatar.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            if (skin == null || skin.sharedMesh == null)
            {
                report.AppendLine("  avatar build produced no skinned mesh");
                return;
            }

            var mesh = skin.sharedMesh;
            report.AppendLine("  mesh verts=" + mesh.vertexCount
                              + " bones=" + skin.bones.Length
                              + " bindposes=" + mesh.bindposes.Length);

            var vertices = mesh.vertices;
            var poses = mesh.bindposes;
            var bones = skin.bones;
            var weights = mesh.GetAllBoneWeights();
            var perVertex = mesh.GetBonesPerVertex();

            var offsets = new int[vertices.Length + 1];
            var cursor = 0;
            for (var v = 0; v < vertices.Length; v++)
            {
                offsets[v] = cursor;
                cursor += perVertex[v];
            }

            offsets[vertices.Length] = cursor;

            var skinMatrices = new Matrix4x4[poses.Length];
            for (var i = 0; i < poses.Length; i++)
            {
                skinMatrices[i] = bones[i] != null ? bones[i].localToWorldMatrix * poses[i] : Matrix4x4.identity;
            }

            var skinned = new Vector3[vertices.Length];
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (var v = 0; v < vertices.Length; v++)
            {
                var sum = Vector3.zero;
                var total = 0f;
                for (var k = 0; k < perVertex[v]; k++)
                {
                    var weight = weights[offsets[v] + k];
                    if (weight.boneIndex >= skinMatrices.Length)
                    {
                        continue;
                    }

                    sum += skinMatrices[weight.boneIndex].MultiplyPoint3x4(vertices[v]) * weight.weight;
                    total += weight.weight;
                }

                skinned[v] = total > 1e-6f ? sum / total : vertices[v];
                min = Vector3.Min(min, skinned[v]);
                max = Vector3.Max(max, skinned[v]);
            }

            report.AppendLine("  CPU-skinned world bounds min=" + min.ToString("F3")
                              + " max=" + max.ToString("F3")
                              + " size=" + (max - min).ToString("F3"));

            // Which bones own the vertices that end up furthest out along X, and how much mass each bone has.
            var massByBone = new Dictionary<string, float>();
            for (var v = 0; v < vertices.Length; v++)
            {
                for (var k = 0; k < perVertex[v]; k++)
                {
                    var weight = weights[offsets[v] + k];
                    var name = weight.boneIndex < bones.Length && bones[weight.boneIndex] != null
                        ? bones[weight.boneIndex].name
                        : "<null>";
                    massByBone.TryGetValue(name, out var existing);
                    massByBone[name] = existing + weight.weight;
                }
            }

            report.AppendLine("  outermost skinned vertices (|x| largest), authored -> skinned, and their bones:");
            foreach (var index in Enumerable.Range(0, vertices.Length)
                         .OrderByDescending(i => Mathf.Abs(skinned[i].x))
                         .Take(8))
            {
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "    v{0,-5} authored=({1,7:F3},{2,7:F3},{3,7:F3}) -> skinned=({4,7:F3},{5,7:F3},{6,7:F3})",
                    index, vertices[index].x, vertices[index].y, vertices[index].z,
                    skinned[index].x, skinned[index].y, skinned[index].z));

                for (var k = 0; k < perVertex[index]; k++)
                {
                    var weight = weights[offsets[index] + k];
                    report.AppendLine("         " + (weight.boneIndex < bones.Length && bones[weight.boneIndex] != null
                        ? bones[weight.boneIndex].name
                        : "<null>").PadRight(26) + " w=" + weight.weight.ToString("F3"));
                }
            }

            report.AppendLine("  total influence mass on the arm chain:");
            foreach (var pair in massByBone.Where(p => p.Key.Contains("Arm") || p.Key.Contains("Hand")
                                                       || p.Key.Contains("Shoulder") || p.Key.Contains("Spine"))
                         .OrderByDescending(p => p.Value))
            {
                report.AppendLine("    " + pair.Key.PadRight(26) + pair.Value.ToString("F1"));
            }

            ReportBone(report, "the merged skin", bones, poses, "RightForeArmTwistAdjust");
            ReportBone(report, "the merged skin", bones, poses, "Spine1Adjust");

            report.AppendLine("  authored-x range of vertices dominated (>0.5) by each side's bones:");
            foreach (var boneName in new[]
                     {
                         "LeftArmAdjust", "RightArmAdjust", "LeftForeArmTwistAdjust", "RightForeArmTwistAdjust",
                         "LeftShoulderAdjust", "RightShoulderAdjust", "LeftHand", "RightHand"
                     })
            {
                var minX = float.MaxValue;
                var maxX = float.MinValue;
                var count = 0;
                for (var v = 0; v < vertices.Length; v++)
                {
                    for (var k = 0; k < perVertex[v]; k++)
                    {
                        var weight = weights[offsets[v] + k];
                        if (weight.weight <= 0.5f || weight.boneIndex >= bones.Length ||
                            bones[weight.boneIndex] == null || bones[weight.boneIndex].name != boneName)
                        {
                            continue;
                        }

                        minX = Mathf.Min(minX, vertices[v].x);
                        maxX = Mathf.Max(maxX, vertices[v].x);
                        count++;
                        break;
                    }
                }

                report.AppendLine("    " + boneName.PadRight(26)
                                  + (count > 0
                                      ? "n=" + count + "  authored x " + minX.ToString("F3")
                                        + " .. " + maxX.ToString("F3")
                                      : "n=0"));
            }
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    ///     The only two inputs to a vertex's final position are `bone.localToWorldMatrix` and the bone's
    ///     bind pose. Printing both for one bone across the two avatars says which of them differs.
    /// </summary>
    private static void ReportBone(StringBuilder report, string label, Transform[] bones, Matrix4x4[] poses,
        string boneName)
    {
        for (var i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null || bones[i].name != boneName)
            {
                continue;
            }

            var world = bones[i].localToWorldMatrix;
            var pose = i < poses.Length ? poses[i] : Matrix4x4.identity;
            var skin = world * pose;
            report.AppendLine("  BONE '" + boneName + "' at index " + i + " (" + label + ")");
            report.AppendLine("    bone localPosition=" + bones[i].localPosition.ToString("F4")
                              + " worldPosition=" + bones[i].position.ToString("F4")
                              + " lossyScale=" + bones[i].lossyScale.ToString("F4"));
            report.AppendLine("    bindpose translation=" + pose.GetColumn(3).ToString("F4"));
            report.AppendLine("    skinMatrix translation=" + skin.GetColumn(3).ToString("F4"));
            report.AppendLine("    skinMatrix * (0.6,0,1.25) = "
                              + skin.MultiplyPoint3x4(new Vector3(0.6f, 0f, 1.25f)).ToString("F4"));
            return;
        }

        report.AppendLine("  BONE '" + boneName + "' NOT FOUND in " + label);
    }
}
