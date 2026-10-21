// ProbeSkinTransform.cs - the exact per-vertex transform UMA applies to the garment.
//
// A flat opaque material, rendered twice (single and double sided), produced identical patchy coverage, so the
// garment is neither alpha-clipped nor back-face culled: the SKINNED GEOMETRY is in that shape. To see the
// transform rather than argue about it, bake the skinned mesh and compare every vertex with its pre-skin
// position. The BODY is measured the same way as a control: on a correct bind the body's own mapping is
// near-identity, so anything else on the garment is the defect and its sign tells us the axis and the scale.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class ProbeSkinTransformFitted
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell_Fit/UMA_Shirt_Shell_Fit/Shirt_Shell_Fit_Recipe.asset";

    private const string ReportRelative = "artifacts/uma-export/skin-transform-fitted.txt";

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";
        var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator";

        var root = new GameObject("~ProbeSkin");
        root.hideFlags = HideFlags.DontSave;
        var lines = new StringBuilder();

        void Say(string text)
        {
            lines.AppendLine(text);
            Debug.Log("[skin] " + text);
            Write(lines.ToString());
        }

        Mesh baked = null;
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
            var pre = mesh.vertices;
            var materials = renderer.sharedMaterials;

            baked = new Mesh();
            renderer.BakeMesh(baked);
            var post = baked.vertices;
            Say("pre verts=" + pre.Length + " post verts=" + post.Length);

            // submesh classification
            var isGarment = new bool[pre.Length];
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetTriangles(s);
                var used = new bool[pre.Length];
                for (var i = 0; i < indices.Length; i++) used[indices[i]] = true;
                var material = s < materials.Length && materials[s] != null ? materials[s].name : "";
                var isBody = material.IndexOf("Skin", StringComparison.OrdinalIgnoreCase) >= 0
                             || material.IndexOf("SSS", StringComparison.OrdinalIgnoreCase) >= 0;
                var count = 0;
                for (var i = 0; i < pre.Length; i++) if (used[i]) count++;
                if (isBody) continue;
                if (count != 6327) continue;
                for (var i = 0; i < pre.Length; i++) if (used[i]) isGarment[i] = true;
            }

            Report(Say, "GARMENT", pre, post, isGarment, true);
            Report(Say, "BODY   ", pre, post, isGarment, false);

            // APPLES TO APPLES: both meshes in POST-skin space. Comparing a garment's post-skin bounds with a
            // body's PRE-skin bounds was the mistake that made an ordinary DNA stretch look like a defect -
            // UMA generates the body already in its DNA pose, so the body reads 1:1 and the garment does not,
            // without anything being wrong. What matters is where they END UP relative to each other.
            TorsoBand(Say, pre, post, isGarment);

            Say("DONE_SKIN");
            return lines.ToString();
        }
        catch (Exception exception)
        {
            Say("FAILED " + exception.GetType().Name + ": " + exception.Message);
            return lines.ToString();
        }
        finally
        {
            if (baked != null) UnityEngine.Object.DestroyImmediate(baked);
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void Report(Action<string> say, string label, Vector3[] pre, Vector3[] post,
        bool[] isGarment, bool wantGarment)
    {
        // least-squares fit post.axis = a * pre.axis + b, independently per axis
        var axes = new[] { "x", "y", "z" };
        say(string.Format(CultureInfo.InvariantCulture, "{0}: pre  bounds x {1:F3}..{2:F3}  y {3:F3}..{4:F3}  z {5:F3}..{6:F3}",
            label, Min(pre, isGarment, wantGarment, 0), Max(pre, isGarment, wantGarment, 0),
            Min(pre, isGarment, wantGarment, 1), Max(pre, isGarment, wantGarment, 1),
            Min(pre, isGarment, wantGarment, 2), Max(pre, isGarment, wantGarment, 2)));
        say(string.Format(CultureInfo.InvariantCulture, "{0}: post bounds x {1:F3}..{2:F3}  y {3:F3}..{4:F3}  z {5:F3}..{6:F3}",
            label, Min(post, isGarment, wantGarment, 0), Max(post, isGarment, wantGarment, 0),
            Min(post, isGarment, wantGarment, 1), Max(post, isGarment, wantGarment, 1),
            Min(post, isGarment, wantGarment, 2), Max(post, isGarment, wantGarment, 2)));

        for (var axis = 0; axis < 3; axis++)
        {
            double n = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
            for (var i = 0; i < pre.Length; i++)
            {
                if (isGarment[i] != wantGarment) continue;
                double x = Component(pre[i], axis);
                double y = Component(post[i], axis);
                n++; sx += x; sy += y; sxx += x * x; sxy += x * y;
            }

            if (n < 3) continue;
            var denom = n * sxx - sx * sx;
            if (Math.Abs(denom) < 1e-9) continue;
            var a = (n * sxy - sx * sy) / denom;
            var b = (sy - a * sx) / n;
            say(string.Format(CultureInfo.InvariantCulture, "{0}: {1} post = {2,7:F4} * pre {3,10:F4}   (n={4})",
                label, axes[axis], a, b, (int)n));
        }
    }

    private static float Component(Vector3 v, int axis) => axis == 0 ? v.x : axis == 1 ? v.y : v.z;

    private static float Min(Vector3[] points, bool[] isGarment, bool wantGarment, int axis)
    {
        var result = float.MaxValue;
        for (var i = 0; i < points.Length; i++)
            if (isGarment[i] == wantGarment)
                result = Mathf.Min(result, Component(points[i], axis));
        return result == float.MaxValue ? 0f : result;
    }

    private static float Max(Vector3[] points, bool[] isGarment, bool wantGarment, int axis)
    {
        var result = float.MinValue;
        for (var i = 0; i < points.Length; i++)
            if (isGarment[i] == wantGarment)
                result = Mathf.Max(result, Component(points[i], axis));
        return result == float.MinValue ? 0f : result;
    }

    private static void TorsoBand(Action<string> say, Vector3[] pre, Vector3[] post, bool[] isGarment)
    {
        // The body's own torso: select by PRE z (the mesh-space height axis) and report POST placement.
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        var count = 0;
        for (var i = 0; i < pre.Length; i++)
        {
            if (isGarment[i]) continue;
            if (pre[i].z < 1.00f || pre[i].z > 1.80f) continue;
            min = Vector3.Min(min, post[i]);
            max = Vector3.Max(max, post[i]);
            count++;
        }

        if (count == 0)
        {
            say("body torso band: no vertices in pre z 1.00..1.80");
            return;
        }

        var gMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var gMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        for (var i = 0; i < pre.Length; i++)
        {
            if (!isGarment[i]) continue;
            gMin = Vector3.Min(gMin, post[i]);
            gMax = Vector3.Max(gMax, post[i]);
        }

        say(string.Format(CultureInfo.InvariantCulture,
            "POST body torso band x {0:F3}..{1:F3}  y {2:F3}..{3:F3}  z {4:F3}..{5:F3}  ({6} verts)",
            min.x, max.x, min.y, max.y, min.z, max.z, count));
        say(string.Format(CultureInfo.InvariantCulture,
            "POST garment        x {0:F3}..{1:F3}  y {2:F3}..{3:F3}  z {4:F3}..{5:F3}",
            gMin.x, gMax.x, gMin.y, gMax.y, gMin.z, gMax.z));

        var dc = (gMin + gMax) * 0.5f - (min + max) * 0.5f;
        say(string.Format(CultureInfo.InvariantCulture,
            "POST centre delta x {0:+0.0000;-0.0000}  y {1:+0.0000;-0.0000}  z {2:+0.0000;-0.0000} m",
            dc.x, dc.y, dc.z));
        say(string.Format(CultureInfo.InvariantCulture,
            "POST size   delta x {0:+0.0000;-0.0000}  y {1:+0.0000;-0.0000}  z {2:+0.0000;-0.0000} m",
            (gMax.x - gMin.x) - (max.x - min.x), (gMax.y - gMin.y) - (max.y - min.y),
            (gMax.z - gMin.z) - (max.z - min.z)));
    }

    private static void Write(string text)
    {
        var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        var path = Path.Combine(root, ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
        File.WriteAllText(path, text);
    }
}

