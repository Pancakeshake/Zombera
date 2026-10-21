// ProbeGarmentMaterialVsWinding.cs - is the patchy garment an ALPHA problem or a WINDING problem?
//
// The worn render shows fabric only around the shoulders, the right flank and the hips, with the chest bare,
// while the geometry is provably there (delta 6327 verts, Verify PASS). Two causes remain and they need
// different fixes:
//   (a) the generated overlay's alpha punches holes - a material problem, fixable in BuildOverlay;
//   (b) the garment is wound/mirrored by the bindpose replacement, so backface culling removes the surfaces
//       facing the camera - a binding problem, fixable at export.
//
// One experiment separates them: render the garment with a flat opaque URP Lit material, once SINGLE-sided and
// once DOUBLE-sided (_Cull = 0). If double-sided fills the shirt in, the geometry is fine and the winding is
// the whole story; if both stay patchy, the geometry/placement is wrong, not the material.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class ProbeGarmentMaterialVsWinding
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const int Width = 512;
    private const int Height = 768;

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";
        var generator = Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator";

        var root = new GameObject("~ProbeWorn");
        root.hideFlags = HideFlags.DontSave;
        var cameraObject = new GameObject("~ProbeCam");
        cameraObject.hideFlags = HideFlags.DontSave;
        var lightObject = new GameObject("~ProbeLight");
        lightObject.hideFlags = HideFlags.DontSave;
        var disabled = new List<Renderer>();
        var log = new StringBuilder();

        void Say(string text)
        {
            log.AppendLine(text);
            Debug.Log("[probe] " + text);
        }

        Material flatSingle = null;
        Material flatDouble = null;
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

            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (renderer.transform.IsChildOf(root.transform) || !renderer.enabled) continue;
                renderer.enabled = false;
                disabled.Add(renderer);
            }

            foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skinned.updateWhenOffscreen = true;

            var renderer0 = avatar.umaData.GetRenderers()[0];
            var mesh = renderer0.sharedMesh;
            var vertices = mesh.vertices;
            var materials = renderer0.sharedMaterials;

            // index of the garment submesh: the one that is not body/eye and has the garment's vertex count
            var garmentSubmesh = -1;
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetTriangles(s);
                var used = new bool[vertices.Length];
                for (var i = 0; i < indices.Length; i++) used[indices[i]] = true;
                var material = s < materials.Length && materials[s] != null ? materials[s].name : "";
                var isBody = material.IndexOf("Skin", System.StringComparison.OrdinalIgnoreCase) >= 0
                             || material.IndexOf("SSS", System.StringComparison.OrdinalIgnoreCase) >= 0;
                var count = 0;
                for (var i = 0; i < vertices.Length; i++) if (used[i]) count++;
                if (!isBody && count == 6327) garmentSubmesh = s;
                Say("submesh " + s + " material=" + material + " verts=" + count
                    + (count == 6327 && !isBody ? "   <- garment" : ""));
            }

            if (garmentSubmesh < 0) return "garment submesh not found";

            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return "URP Lit shader not found";

            flatSingle = new Material(shader) { name = "~FlatSingle" };
            flatSingle.SetColor("_BaseColor", new Color(0.85f, 0.25f, 0.25f, 1f));
            flatSingle.SetFloat("_Cull", 2f); // Back

            flatDouble = new Material(shader) { name = "~FlatDouble" };
            flatDouble.SetColor("_BaseColor", new Color(0.25f, 0.75f, 0.35f, 1f));
            flatDouble.SetFloat("_Cull", 0f); // Off - both faces

            // frame from the RENDERER's world bounds, the way the shipping preview job does
            var worldBounds = renderer0.bounds;
            Say("renderer world bounds center=" + worldBounds.center + " size=" + worldBounds.size);

            var original = renderer0.sharedMaterials;
            var swapped = (Material[])original.Clone();
            swapped[garmentSubmesh] = flatSingle;
            renderer0.sharedMaterials = swapped;
            var path1 = Render(worldBounds, cameraObject, lightObject, "flat-single-sided");
            Say("wrote " + path1);

            swapped[garmentSubmesh] = flatDouble;
            renderer0.sharedMaterials = swapped;
            var path2 = Render(worldBounds, cameraObject, lightObject, "flat-double-sided");
            Say("wrote " + path2);

            renderer0.sharedMaterials = original;
            Say("DONE_PROBE");
            return log.ToString();
        }
        finally
        {
            foreach (var renderer in disabled)
                if (renderer != null)
                    renderer.enabled = true;
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(cameraObject);
            Object.DestroyImmediate(lightObject);
            if (flatSingle != null) Object.DestroyImmediate(flatSingle);
            if (flatDouble != null) Object.DestroyImmediate(flatDouble);
        }
    }

    private static string Render(Bounds bounds, GameObject cameraObject, GameObject lightObject, string label)
    {
        var radius = Mathf.Max(bounds.extents.magnitude, 0.25f);
        var camera = cameraObject.GetComponent<Camera>();
        if (camera == null)
        {
            camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f, 1f);
            camera.fieldOfView = 32f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 200f;
        }

        // UMA avatars face +Z and stand along +Y in world space: this is the orientation the shipping job uses
        cameraObject.transform.position = bounds.center + new Vector3(0f, 0.30f, 1f).normalized * (radius * 3.1f);
        cameraObject.transform.LookAt(bounds.center);

        var sun = lightObject.GetComponent<Light>();
        if (sun == null)
        {
            sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.2f;
            sun.color = new Color(1f, 0.97f, 0.92f);
        }

        lightObject.transform.position = bounds.center + new Vector3(-1.2f, 2f, -1.6f) * radius;
        lightObject.transform.LookAt(bounds.center);

        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();

            var rootDir = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
            var directory = Path.Combine(rootDir, "artifacts/uma-export/probe");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, label + ".png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            return path;
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(texture);
        }
    }
}
