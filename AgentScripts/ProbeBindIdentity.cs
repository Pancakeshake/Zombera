// ProbeBindIdentity.cs - is the skeleton at the mesh's bind pose, and does a STOCK garment look different?
//
// THE METRIC, derived rather than guessed: a skinned vertex lands at
//     renderer.localToWorld * (bone.localToWorld * bindpose^-1) * v_mesh
// so the skeleton is at the mesh's bind pose exactly when
//     K = renderer.worldToLocal * bone.localToWorld * bindpose^-1 == identity
// for every bone. The first version of this probe forgot the renderer factor and therefore reported a 0.95
// scale and 3.5 m moves for every bone on a perfectly correct avatar - the avatar's own transform showing up
// as if it were a defect.
//
// THE CONTROL IS THE POINT. UMA's own MaleShirt1 goes through the same path. If the stock garment's K is
// identity and ours is not, the difference is ours and provable; if both are non-identity, the metric is still
// wrong and no conclusion may be drawn from it.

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

public static class ProbeBindIdentity
{
    private const string OurRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const string FittedRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell_Fit/UMA_Shirt_Shell_Fit/Shirt_Shell_Fit_Recipe.asset";

    private const string StockRecipe =
        "Assets/UMA/Content/Example/HumanMale/Recipes/WardrobeRecipes/MaleShirt1.asset";

    private const string ReportRelative = "artifacts/uma-export/bind-identity.txt";

    public static string Run()
    {
        var lines = new StringBuilder();
        void Say(string text)
        {
            lines.AppendLine(text);
            Debug.Log("[bind] " + text);
            Write(lines.ToString());
        }

        // bare body as the floor: no garment at all
        Measure(Say, "BARE  ", "HumanMale", null);
        Measure(Say, "STOCK ", "HumanMale", StockRecipe);
        Measure(Say, "OURS  ", "HumanMale", OurRecipe);
        Measure(Say, "FITTED", "HumanMale", FittedRecipe);

        Say("DONE_BIND");
        return lines.ToString();
    }

    private static void Measure(Action<string> say, string label, string race, string recipePath)
    {
        var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null)
        {
            say(label + ": no generator");
            return;
        }

        var root = new GameObject("~BindProbe");
        root.hideFlags = HideFlags.DontSave;
        try
        {
            root.AddComponent<Animator>();
            var avatar = root.AddComponent<DynamicCharacterAvatar>();
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;
            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);
            avatar.ChangeRace(race);

            if (!string.IsNullOrEmpty(recipePath))
            {
                var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath);
                if (recipe == null)
                {
                    say(label + ": recipe missing " + recipePath);
                    return;
                }

                avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
            }

            avatar.BuildCharacter();
            if (avatar.umaData == null)
            {
                say(label + ": umaData null");
                return;
            }

            generator.GenerateSingleUMA(avatar.umaData, true);
            var animator = root.GetComponent<Animator>();
            if (animator != null) animator.enabled = false;

            var renderer = avatar.umaData.GetRenderers()[0];
            var mesh = renderer.sharedMesh;
            var bones = renderer.bones;
            var bindposes = mesh.bindposes;
            var worldToLocal = renderer.transform.worldToLocalMatrix;

            var worstScale = 0f;
            var worstMove = 0f;
            var scaled = 0;
            for (var i = 0; i < bones.Length && i < bindposes.Length; i++)
            {
                if (bones[i] == null) continue;
                var k = worldToLocal * bones[i].localToWorldMatrix * bindposes[i].inverse;

                var sx = new Vector3(k.m00, k.m10, k.m20).magnitude;
                var sy = new Vector3(k.m01, k.m11, k.m21).magnitude;
                var sz = new Vector3(k.m02, k.m12, k.m22).magnitude;
                var scaleDev = Mathf.Max(Mathf.Abs(sx - 1f), Mathf.Max(Mathf.Abs(sy - 1f), Mathf.Abs(sz - 1f)));
                var move = new Vector3(k.m03, k.m13, k.m23).magnitude;

                if (scaleDev > 0.01f) scaled++;
                worstScale = Mathf.Max(worstScale, scaleDev);
                worstMove = Mathf.Max(worstMove, move);
            }

            say(string.Format(CultureInfo.InvariantCulture,
                "{0}: bones={1} verts={2} submeshes={3}  worst |K scale-1|={4:F4}  worst |K move|={5:F4} m  "
                + "bones scaled>1%: {6}/{7}",
                label, bones.Length, mesh.vertexCount, mesh.subMeshCount, worstScale, worstMove, scaled,
                bones.Length));
        }
        catch (Exception exception)
        {
            say(label + ": FAILED " + exception.GetType().Name + ": " + exception.Message);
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
