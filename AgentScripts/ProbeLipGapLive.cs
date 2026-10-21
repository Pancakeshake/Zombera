// ProbeLipGapLive.cs
// How far apart are the lips on a BUILT avatar, male against female? In millimetres.
//
// WHY THIS IS THE MEASUREMENT THAT ENDS IT. Everything upstream has been compared and found identical:
// DNA values, race T-pose, skeleton modifiers, and the bone-pose starting weight (zeroing it left the jaw at
// 310.651). The head slot's own mesh renders with its lips shut, and the inner mouth is fully enclosed inside
// the head. So the remaining possibility is that the lips are pulled apart by the BUILD, and the only way to
// settle that without interpreting a picture is to measure the built mesh.
//
// Bone names resolve through `SkinnedMeshRenderer.bones`, an array of Transforms - NOT through
// `meshData.boneNameHashes`, which is what made the earlier attempt at this inconclusive.
//
// The male is measured with the same code as the control. It renders with its mouth shut, so its gap is the
// number that means "closed"; anything much larger than that on the female is the parted mouth, quantified.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeLipGapLive.cs --entry ProbeLipGapLive.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeLipGapLive
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before lip gap");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== lip gap on a built avatar ===\n");
        Measure(generator, "HumanMale", log);
        Measure(generator, "HumanFemale", log);
        SceneDirtiness.ClearForTests("after lip gap");
        return log.ToString();
    }

    private static void Measure(UMAGeneratorBuiltin generator, string race, StringBuilder log)
    {
        var root = new GameObject("~LipGap");
        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "lip_" + race, race,
                new List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
            {
                log.AppendLine(race + ": build failed");
                return;
            }

            var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length == 0)
            {
                log.AppendLine(race + ": no skinned renderer");
                return;
            }

            for (var r = 0; r < renderers.Length; r++)
            {
                var mesh = renderers[r].sharedMesh;
                var bones = renderers[r].bones;
                if (mesh == null || bones == null)
                    continue;

                var upperIndex = IndexOf(bones, "LipsSuperior");
                var lowerIndex = IndexOf(bones, "LipsInferior");
                if (upperIndex < 0 || lowerIndex < 0)
                {
                    log.AppendLine(race + ": lip bones not in this renderer's bone list (bones=" + bones.Length + ")");
                    continue;
                }

                var upper = new List<Vector3>();
                var lower = new List<Vector3>();
                var weights = mesh.boneWeights;
                var vertices = mesh.vertices;

                for (var v = 0; v < vertices.Length && v < weights.Length; v++)
                {
                    var weight = weights[v];
                    if (weight.weight0 > 0.5f && weight.boneIndex0 == upperIndex) upper.Add(vertices[v]);
                    if (weight.weight0 > 0.5f && weight.boneIndex0 == lowerIndex) lower.Add(vertices[v]);
                }

                if (upper.Count == 0 || lower.Count == 0)
                {
                    log.AppendLine(race + ": renderer " + r + " upper=" + upper.Count + " lower=" + lower.Count
                                   + " (lips are not in this submesh)");
                    continue;
                }

                var best = float.MaxValue;
                for (var a = 0; a < upper.Count; a++)
                    for (var b = 0; b < lower.Count; b++)
                    {
                        var distance = Vector3.Distance(upper[a], lower[b]);
                        if (distance < best) best = distance;
                    }

                var upperMean = Mean(upper);
                var lowerMean = Mean(lower);

                log.AppendLine(race.PadRight(12) + " upper=" + upper.Count.ToString().PadLeft(4)
                               + " lower=" + lower.Count.ToString().PadLeft(4)
                               + " minGap=" + (best * 1000f).ToString("F2") + " mm"
                               + " verticalGap=" + ((upperMean.y - lowerMean.y) * 1000f).ToString("F2") + " mm");
                return;
            }
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static int IndexOf(Transform[] bones, string name)
    {
        for (var i = 0; i < bones.Length; i++)
            if (bones[i] != null && bones[i].name == name)
                return i;
        return -1;
    }

    private static Vector3 Mean(List<Vector3> points)
    {
        var total = Vector3.zero;
        for (var i = 0; i < points.Count; i++) total += points[i];
        return total / Mathf.Max(1, points.Count);
    }
}
