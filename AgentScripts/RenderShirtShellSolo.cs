// RenderShirtShellSolo.cs
// ONE dressed avatar, alone in the frame, four views. This exists because the shipped preview is ambiguous:
// UmaWornPreviewJob also spawns a stock avatar at (0,0,1.6) and disables only the bare one, so the stock body
// stands between the camera and the worn subject. docs/uma-content-pipeline.md section 16 records that exact
// confusion ("the 'bare' shot came back with the garment draped over it") and this removes it: every other
// renderer in the scene is disabled for the duration, so what is in the frame is only the garment under test.
//
// Runs as a queued job: building a UMA avatar and rendering must not happen inside a tool call (AGENTS.md 9).

using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class RenderShirtShellSolo
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const int Width = 640;
    private const int Height = 900;

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null)
            return "no UMAWardrobeRecipe at " + RecipePath;

        var generator = Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null)
            return "no UMAGeneratorBuiltin in the open scene";

        var root = new GameObject("~SoloWorn");
        root.hideFlags = HideFlags.DontSave;
        var cameraObject = new GameObject("~SoloCam");
        cameraObject.hideFlags = HideFlags.DontSave;
        var lightObject = new GameObject("~SoloLight");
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
            if (avatar.umaData == null)
                return "avatar.umaData is null after BuildCharacter";

            generator.GenerateSingleUMA(avatar.umaData, true);

            var animator = root.GetComponent<Animator>();
            if (animator != null)
                animator.enabled = false;

            // isolate: nothing else may contribute pixels
            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (renderer.transform.IsChildOf(root.transform))
                    continue;
                if (!renderer.enabled)
                    continue;
                renderer.enabled = false;
                disabled.Add(renderer);
            }

            var renderers = avatar.umaData.GetRenderers();
            if (renderers == null || renderers.Length == 0)
                return "the dressed avatar produced no renderers";

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            log.AppendLine("dressed renderers=" + renderers.Length + " bounds center=" + bounds.center
                           + " size=" + bounds.size);

            var views = new (string Name, Vector3 Direction)[]
            {
                ("front", new Vector3(0f, 0.18f, 1f)),
                ("back", new Vector3(0f, 0.18f, -1f)),
                ("left", new Vector3(1f, 0.10f, 0.12f)),
                ("right", new Vector3(-1f, 0.10f, 0.12f))
            };

            foreach (var view in views)
            {
                var path = Render(bounds, cameraObject, lightObject, view.Name, view.Direction);
                log.AppendLine("wrote " + path);
            }

            log.AppendLine("DONE_SOLO");
            return log.ToString();
        }
        finally
        {
            foreach (var renderer in disabled)
            {
                if (renderer != null)
                    renderer.enabled = true;
            }

            Object.DestroyImmediate(root);
            Object.DestroyImmediate(cameraObject);
            Object.DestroyImmediate(lightObject);
        }
    }

    private static string Render(Bounds bounds, GameObject cameraObject, GameObject lightObject,
        string view, Vector3 direction)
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

        cameraObject.transform.position = bounds.center + direction.normalized * (radius * 3.1f);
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

            var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
            var directory = Path.Combine(root, "artifacts/uma-export/solo");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "solo-" + view + ".png");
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
