// RenderShirtShellAxes.cs - six labelled axis views, with the camera's up vector matched to the character.
//
// THE BUG THIS FIXES IS MINE. The avatar stands along +Z in this scene (body world bounds z 0.002..1.995,
// depth on y, identity root rotation), so "front" is along +-Y and a camera placed along +-Z is above or below
// the head. The earlier solo render used Camera.LookAt's default up (world +Y) and directions along Z, which
// produced views that were impossible to interpret - and I read them as a garment defect.
//
// Here every view sets up = +Z explicitly, so a view from -Y really is the front elevation of an upright
// figure, and each file is labelled with the direction that produced it.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class RenderShirtShellAxes
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const int Width = 560;
    private const int Height = 840;

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";
        var generator = Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator";

        var root = new GameObject("~AxesWorn");
        root.hideFlags = HideFlags.DontSave;
        var cameraObject = new GameObject("~AxesCam");
        cameraObject.hideFlags = HideFlags.DontSave;
        var lightObject = new GameObject("~AxesLight");
        lightObject.hideFlags = HideFlags.DontSave;
        var disabled = new List<Renderer>();
        var log = new StringBuilder();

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

            var renderers = avatar.umaData.GetRenderers();
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            log.AppendLine("bounds center=" + bounds.center + " size=" + bounds.size);

            var views = new (string Name, Vector3 Eye)[]
            {
                ("minusY", new Vector3(0f, -1f, 0f)),
                ("plusY", new Vector3(0f, 1f, 0f)),
                ("plusX", new Vector3(1f, 0f, 0f)),
                ("minusX", new Vector3(-1f, 0f, 0f))
            };

            foreach (var view in views)
            {
                var path = Render(bounds, cameraObject, lightObject, view.Name, view.Eye);
                log.AppendLine("wrote " + path);
            }

            log.AppendLine("DONE_AXES");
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
        }
    }

    private static string Render(Bounds bounds, GameObject cameraObject, GameObject lightObject,
        string view, Vector3 eye)
    {
        var radius = Mathf.Max(bounds.extents.magnitude, 0.25f);
        var camera = cameraObject.GetComponent<Camera>();
        if (camera == null)
        {
            camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f, 1f);
            camera.fieldOfView = 30f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 200f;
        }

        cameraObject.transform.position = bounds.center + eye.normalized * (radius * 3.0f);
        // up = +Z, because this character stands along Z; the default (+Y) rolls the figure 90 degrees
        cameraObject.transform.LookAt(bounds.center, Vector3.forward);

        var sun = lightObject.GetComponent<Light>();
        if (sun == null)
        {
            sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.2f;
            sun.color = new Color(1f, 0.97f, 0.92f);
        }

        lightObject.transform.position = bounds.center + new Vector3(-1.2f, -2f, -1.6f) * radius;
        lightObject.transform.LookAt(bounds.center, Vector3.forward);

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
            var directory = Path.Combine(rootDir, "artifacts/uma-export/axes");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "axis-" + view + ".png");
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
