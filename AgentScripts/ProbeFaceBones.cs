// ProbeFaceBones.cs
// Which FACE BONE moves during the build, and by how much? A live-vs-T-pose diff.
//
// ESTABLISHED. A bare female - no garments at all - renders with the mouth open, so this is not a garment, and
// the earlier "closed" captures were a contaminated origin stack. The head slot's own mesh has a closed
// 2.16 mm lip seam, so something DEFORMS it during the build.
//
// The head is weighted to 40 bones, among them the face `*Adjust` bones, and the female DNA converter carries
// 95 skeleton modifiers - several of them `Position`/`Scale` on `LipsSuperiorAdjust`, `LipsInferiorAdjust`,
// `MandibleAdjust` and the lip corners. The male head renders shut, so the difference is almost certainly that
// the female head is skinned to bones the male head is not, and those bones are moved by DNA that both races
// share.
//
// So: build a bare female, and for every face bone print the live local position / rotation / scale next to
// the value the race T-pose stores for it. Identity means the bone is at rest; a large delta names the bone
// that is pulling the lips apart.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeFaceBones.cs --entry ProbeFaceBones.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeFaceBones
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private const string FemaleRacePath =
        "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset";

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before face bone diff");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin";

        var log = new StringBuilder("=== live face bones vs the race T-pose ===\n");

        var tpose = TPose();
        log.AppendLine("tpose bones=" + (tpose != null ? tpose.Count : 0));

        var root = new GameObject("~FaceBones");
        root.transform.position = new Vector3(80f, 0f, 0f);
        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "faceBones", "HumanFemale",
                new List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
                return log.AppendLine("build failed").ToString();

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (!IsFaceBone(t.name))
                    continue;

                var livePos = t.localPosition;
                var liveScale = t.localScale;
                var line = new StringBuilder("  " + t.name.PadRight(26));
                line.Append("pos=").Append(Mm(livePos)).Append("  scale=").Append(Scale(liveScale));

                if (tpose != null && tpose.TryGetValue(t.name, out var rest))
                {
                    var dPos = (livePos - rest.position) * 1000f;
                    var dScale = liveScale - rest.scale;
                    line.Append("   dPos=(").Append(dPos.x.ToString("F3")).Append(", ")
                        .Append(dPos.y.ToString("F3")).Append(", ").Append(dPos.z.ToString("F3")).Append(") mm");
                    line.Append("  dScale=(").Append(dScale.x.ToString("F4")).Append(", ")
                        .Append(dScale.y.ToString("F4")).Append(", ").Append(dScale.z.ToString("F4")).Append(")");
                }
                else
                {
                    line.Append("   (not in the T-pose)");
                }

                log.AppendLine(line.ToString());
            }
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        SceneDirtiness.ClearForTests("after face bone diff");
        return log.ToString();
    }

    private static bool IsFaceBone(string name)
    {
        var lowered = name.ToLowerInvariant();
        return lowered.Contains("lip") || lowered.Contains("mandible") || lowered.Contains("jaw")
               || lowered.Contains("mouth") || lowered.Contains("tongue") || lowered.Contains("cheek");
    }

    private static string Mm(Vector3 value)
    {
        return "(" + (value.x * 1000f).ToString("F2") + ", " + (value.y * 1000f).ToString("F2") + ", "
               + (value.z * 1000f).ToString("F2") + ") mm";
    }

    private static string Scale(Vector3 value)
    {
        return "(" + value.x.ToString("F4") + ", " + value.y.ToString("F4") + ", " + value.z.ToString("F4") + ")";
    }

    private static Dictionary<string, SkeletonBone> TPose()
    {
        var result = new Dictionary<string, SkeletonBone>();
        var race = AssetDatabase.LoadAssetAtPath<RaceData>(FemaleRacePath);
        if (race == null || race.TPose == null)
            return result;

        race.TPose.DeSerialize();
        if (race.TPose.boneInfo == null)
            return result;

        for (var i = 0; i < race.TPose.boneInfo.Length; i++)
        {
            var bone = race.TPose.boneInfo[i];
            if (!string.IsNullOrEmpty(bone.name) && !result.ContainsKey(bone.name))
                result[bone.name] = bone;
        }

        return result;
    }
}
