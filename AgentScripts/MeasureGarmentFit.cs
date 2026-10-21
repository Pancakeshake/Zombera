// MeasureGarmentFit.cs - how far, and in which direction, is the worn garment actually off the body?
//
// The Blender-side facts are settled: the mesh is a closed, consistently wound shell that sits 3.7 mm off the
// body in the blend. The slot's own vertices are also in the right place (z 0.971..1.744 against the race
// torso's 1.056..1.736). So the displacement, if there is one, is introduced when the mesh is SKINNED - and
// that has to be measured on a built avatar in world space, per submesh, or it stays an argument.
//
// Reports, for the dressed avatar: the garment submesh's world bounds and the body's torso band, so the
// offset is a number with a sign rather than "it looks sunk".

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class MeasureGarmentFit
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const string ReportRelative = "artifacts/uma-export/garment-fit-measure.txt";

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";

        var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator in the open scene";

        var root = new GameObject("~MeasureWorn");
        root.hideFlags = HideFlags.DontSave;
        var lines = new StringBuilder();

        void Say(string text)
        {
            lines.AppendLine(text);
            Debug.Log("[fit] " + text);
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

            var renderers = avatar.umaData.GetRenderers();
            Say("renderers=" + renderers.Length);

            for (var r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                var mesh = renderer.sharedMesh;
                if (mesh == null) continue;

                var materials = renderer.sharedMaterials;
                Say("renderer[" + r + "] name=" + renderer.name + " submeshes=" + mesh.subMeshCount
                    + " verts=" + mesh.vertexCount);

                var vertices = mesh.vertices;
                for (var s = 0; s < mesh.subMeshCount; s++)
                {
                    var indices = mesh.GetTriangles(s);
                    var used = new bool[vertices.Length];
                    for (var i = 0; i < indices.Length; i++) used[indices[i]] = true;

                    var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    var count = 0;
                    for (var i = 0; i < vertices.Length; i++)
                    {
                        if (!used[i]) continue;
                        var world = renderer.transform.TransformPoint(vertices[i]);
                        min = Vector3.Min(min, world);
                        max = Vector3.Max(max, world);
                        count++;
                    }

                    var material = s < materials.Length && materials[s] != null ? materials[s].name : "(none)";
                    Say(string.Format(CultureInfo.InvariantCulture,
                        "  submesh[{0}] material={1,-28} verts={2,5}  x {3:F3}..{4:F3}  y {5:F3}..{6:F3}  z {7:F3}..{8:F3}",
                        s, material, count, min.x, max.x, min.y, max.y, min.z, max.z));

                    if (material.IndexOf("Skin", StringComparison.OrdinalIgnoreCase) >= 0
                        || material.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0)
                        TorsoBand(mesh, renderer, used, min, max);
                }
            }

            Say("DONE_FIT");
            Write(lines.ToString());
            return lines.ToString();
        }
        catch (Exception exception)
        {
            Say("FAILED " + exception.GetType().Name + ": " + exception.Message);
            Write(lines.ToString());
            return lines.ToString();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void TorsoBand(Mesh mesh, SkinnedMeshRenderer renderer, bool[] used, Vector3 min, Vector3 max)
    {
        // A body bound covers head and legs, so it cannot be compared with a torso garment directly. Restrict
        // to the height band the garment claims and report that band on its own.
        var vertices = mesh.vertices;
        var lowMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        var lowMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        for (var i = 0; i < vertices.Length; i++)
        {
            if (!used[i]) continue;
            var world = renderer.transform.TransformPoint(vertices[i]);
            if (world.y < 1.0f || world.y > 1.80f) continue;
            lowMin = Vector3.Min(lowMin, world);
            lowMax = Vector3.Max(lowMax, world);
        }

        Debug.Log(string.Format(CultureInfo.InvariantCulture,
            "[fit] body torso band (y 1.00..1.80): x {0:F3}..{1:F3} y {2:F3}..{3:F3} z {4:F3}..{5:F3}",
            lowMin.x, lowMax.x, lowMin.y, lowMax.y, lowMin.z, lowMax.z));
    }

    private static void Write(string text)
    {
        var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        var path = Path.Combine(root, ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
        File.WriteAllText(path, text);
    }
}
