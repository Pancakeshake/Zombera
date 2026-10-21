// ProbeBoneTransforms.cs - WHY the worn mesh differs from the authored mesh: per-bone, not per-mesh.
//
// A skinned vertex is  sum(w_i * M_i * v)  with  M_i = bone_i.localToWorld * bindpose_i^-1.  If every M_i
// were identity the worn mesh would BE the authored mesh. So the difference is entirely inside those M_i, and
// each one can be decomposed: how far the bone moved from its bind position, how far it rotated, and - the
// decisive part - whether it SCALED. A pure rotation is a pose and a garment should follow it; a scale means
// UMA is rebuilding the skeleton at different proportions than the mesh was authored against, and no exported
// transform can reproduce the authored mesh.
//
// Reported for the garment's own influence bones and, as a control, for the body's.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class ProbeBoneTransforms
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const string ReportRelative = "artifacts/uma-export/bone-transforms.txt";

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";
        var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator";

        var root = new GameObject("~ProbeBones");
        root.hideFlags = HideFlags.DontSave;
        var lines = new StringBuilder();

        void Say(string text)
        {
            lines.AppendLine(text);
            Debug.Log("[bones] " + text);
            Write(lines.ToString());
        }

        try
        {
            root.AddComponent<Animator>();
            var avatar = root.AddComponent<DynamicCharacterAvatar>();
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;
            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);
            avatar.ChangeRace("HumanMale");
            avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
            avatar.BuildCharacter();
            if (avatar.umaData == null) return "umaData null";
            generator.GenerateSingleUMA(avatar.umaData, true);
            var animator = root.GetComponent<Animator>();
            if (animator != null) animator.enabled = false;

            var renderer = avatar.umaData.GetRenderers()[0];
            var mesh = renderer.sharedMesh;
            var bones = renderer.bones;
            var bindposes = mesh.bindposes;
            Say("bones=" + bones.Length + " bindposes=" + bindposes.Length);

            var rows = new List<string>();
            var scaled = 0;
            var translated = 0;
            var rotated = 0;
            var worstScale = 0f;
            var worstScaleBone = "";

            for (var i = 0; i < bones.Length && i < bindposes.Length; i++)
            {
                if (bones[i] == null) continue;
                var skin = bones[i].localToWorldMatrix * bindposes[i].inverse;

                // decompose the 3x3: column lengths are the axis scales, and the rotation is what is left
                var m = skin;
                var sx = new Vector3(m.m00, m.m10, m.m20).magnitude;
                var sy = new Vector3(m.m01, m.m11, m.m21).magnitude;
                var sz = new Vector3(m.m02, m.m12, m.m22).magnitude;
                var scaleDev = Mathf.Max(Mathf.Abs(sx - 1f), Mathf.Max(Mathf.Abs(sy - 1f), Mathf.Abs(sz - 1f)));

                var translation = new Vector3(m.m03, m.m13, m.m23).magnitude;
                var det = m.determinant;

                var rotIdentity = Quaternion.identity;
                var rot = Quaternion.LookRotation(
                    new Vector3(m.m02, m.m12, m.m22), new Vector3(m.m01, m.m11, m.m21));
                var angle = Quaternion.Angle(rotIdentity, rot);

                if (scaleDev > 0.01f) scaled++;
                if (translation > 0.01f) translated++;
                if (angle > 5f) rotated++;
                if (scaleDev > worstScale)
                {
                    worstScale = scaleDev;
                    worstScaleBone = bones[i].name;
                }

                if (scaleDev > 0.02f || translation > 0.02f || angle > 10f)
                    rows.Add(string.Format(CultureInfo.InvariantCulture,
                        "{0,-24} scale=({1:F3},{2:F3},{3:F3}) move={4:F3} rot={5:F1} deg det={6:F3}",
                        bones[i].name, sx, sy, sz, translation, angle, det));
            }

            rows.Sort();
            for (var i = 0; i < rows.Count && i < 40; i++) Say(rows[i]);

            Say("SUMMARY of " + bones.Length + " bones: scaled=" + scaled + " (>1%), moved=" + translated
                + " (>1cm), rotated=" + rotated + " (>5 deg)");
            Say("worst scale deviation " + worstScale.ToString("F3") + " on " + worstScaleBone);
            Say("DONE_BONES");
            return lines.ToString();
        }
        catch (Exception exception)
        {
            Say("FAILED " + exception.GetType().Name + ": " + exception.Message);
            return lines.ToString();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void Write(string text)
    {
        var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        var path = Path.Combine(root, ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
        File.WriteAllText(path, text);
    }
}
