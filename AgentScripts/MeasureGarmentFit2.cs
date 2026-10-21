// MeasureGarmentFit2.cs - the garment against the BODY's torso band, in world space, with the frame reported.
//
// The first pass compared against the whole body and filtered its torso band on world y - but in this scene the
// character stands along +Z (body z 0.002..1.995, depth y -0.197..0.193), so a y-band selected nothing and the
// comparison silently did not happen. Height bands must use z here, and the avatar's own transform is printed
// so the frame is never assumed again.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class MeasureGarmentFit2
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const string ReportRelative = "artifacts/uma-export/garment-fit-measure2.txt";

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";
        var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator";

        var root = new GameObject("~MeasureWorn2");
        root.hideFlags = HideFlags.DontSave;
        var lines = new StringBuilder();

        void Say(string text)
        {
            lines.AppendLine(text);
            Debug.Log("[fit2] " + text);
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

            Say("avatar root pos=" + root.transform.position + " rot=" + root.transform.rotation.eulerAngles
                + " scale=" + root.transform.lossyScale);

            var renderers = avatar.umaData.GetRenderers();
            var renderer = renderers[0];
            Say("renderer pos=" + renderer.transform.position + " rot=" + renderer.transform.rotation.eulerAngles
                + " scale=" + renderer.transform.lossyScale);

            var mesh = renderer.sharedMesh;
            var vertices = mesh.vertices;
            var materials = renderer.sharedMaterials;
            Say("mesh verts=" + mesh.vertexCount + " submeshes=" + mesh.subMeshCount);

            // classify submeshes by material: the body carries the skin material, the garment carries its own
            var bodyVerts = new System.Collections.Generic.List<Vector3>();
            var garmentVerts = new System.Collections.Generic.List<Vector3>();
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetTriangles(s);
                var used = new bool[vertices.Length];
                for (var i = 0; i < indices.Length; i++) used[indices[i]] = true;
                var material = s < materials.Length && materials[s] != null ? materials[s].name : "";
                var target = material.IndexOf("Skin", StringComparison.OrdinalIgnoreCase) >= 0
                             || material.IndexOf("SSS", StringComparison.OrdinalIgnoreCase) >= 0
                    ? bodyVerts
                    : null;
                if (target == null) continue;
                for (var i = 0; i < vertices.Length; i++)
                    if (used[i])
                        target.Add(renderer.transform.TransformPoint(vertices[i]));
            }

            // the garment is the submesh whose vertex count equals the slot's
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetTriangles(s);
                var used = new bool[vertices.Length];
                for (var i = 0; i < indices.Length; i++) used[indices[i]] = true;
                var count = 0;
                for (var i = 0; i < vertices.Length; i++) if (used[i]) count++;
                if (count != 6327) continue;
                for (var i = 0; i < vertices.Length; i++)
                    if (used[i])
                        garmentVerts.Add(renderer.transform.TransformPoint(vertices[i]));
            }

            Say("body verts=" + bodyVerts.Count + "  garment verts=" + garmentVerts.Count);
            if (bodyVerts.Count == 0 || garmentVerts.Count == 0)
                return "could not separate body from garment";

            // torso band from the BODY, in the height axis of this scene (z)
            var bandLow = 1.00f;
            var bandHigh = 1.80f;
            var torsoMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var torsoMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var torsoCount = 0;
            foreach (var v in bodyVerts)
            {
                if (v.z < bandLow || v.z > bandHigh) continue;
                torsoMin = Vector3.Min(torsoMin, v);
                torsoMax = Vector3.Max(torsoMax, v);
                torsoCount++;
            }

            var gMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var gMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var v in garmentVerts)
            {
                gMin = Vector3.Min(gMin, v);
                gMax = Vector3.Max(gMax, v);
            }

            Say(string.Format(CultureInfo.InvariantCulture,
                "body torso band z {0:F2}..{1:F2} ({2} verts): x {3:F3}..{4:F3}  y {5:F3}..{6:F3}  z {7:F3}..{8:F3}",
                bandLow, bandHigh, torsoCount, torsoMin.x, torsoMax.x, torsoMin.y, torsoMax.y,
                torsoMin.z, torsoMax.z));
            Say(string.Format(CultureInfo.InvariantCulture,
                "garment                : x {0:F3}..{1:F3}  y {2:F3}..{3:F3}  z {4:F3}..{5:F3}",
                gMin.x, gMax.x, gMin.y, gMax.y, gMin.z, gMax.z));

            var torsoCentre = (torsoMin + torsoMax) * 0.5f;
            var garmentCentre = (gMin + gMax) * 0.5f;
            var delta = garmentCentre - torsoCentre;
            Say(string.Format(CultureInfo.InvariantCulture,
                "CENTRE DELTA garment-body: x {0:+0.000;-0.000}  y {1:+0.000;-0.000}  z {2:+0.000;-0.000} m",
                delta.x, delta.y, delta.z));
            Say(string.Format(CultureInfo.InvariantCulture,
                "SIZE DELTA                x {0:+0.000;-0.000}  y {1:+0.000;-0.000}  z {2:+0.000;-0.000} m",
                (gMax.x - gMin.x) - (torsoMax.x - torsoMin.x),
                (gMax.y - gMin.y) - (torsoMax.y - torsoMin.y),
                (gMax.z - gMin.z) - (torsoMax.z - torsoMin.z)));

            Say("DONE_FIT2");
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
