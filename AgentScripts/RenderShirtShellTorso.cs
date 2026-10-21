// RenderShirtShellTorso.cs - four azimuths framed on the TORSO, with camera maths done from vertices.
//
// WHY THIS REPLACES THE PREVIOUS RENDERS. `SkinnedMeshRenderer.bounds` is not world space here (UmaWornPreviewJob
// itself transforms its eight corners to get a world box), so a camera placed at `bounds.center + dir * r` was
// aimed at the wrong point and its distance had no relation to the subject. Two diagnoses were built on those
// frames and both were wrong. Everything below uses WORLD bounds computed from the mesh vertices, the up axis
// this scene actually uses (+Z: body z 0.002..1.995), and a fixed torso target, so a "front" view is a front
// elevation and its scale is known.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class RenderShirtShellTorso
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const int Width = 640;
    private const int Height = 640;
    private const float Distance = 1.15f;
    private const float FieldOfView = 34f;

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";
        var generator = Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator";

        var root = new GameObject("~TorsoWorn");
        root.hideFlags = HideFlags.DontSave;
        var cameraObject = new GameObject("~TorsoCam");
        cameraObject.hideFlags = HideFlags.DontSave;
        var lightObject = new GameObject("~TorsoLight");
        lightObject.hideFlags = HideFlags.DontSave;
        var disabled = new List<Renderer>();
        var log = new StringBuilder();

        void Say(string text)
        {
            log.AppendLine(text);
            Debug.Log("[torso] " + text);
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

            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (renderer.transform.IsChildOf(root.transform) || !renderer.enabled) continue;
                renderer.enabled = false;
                disabled.Add(renderer);
            }

            // WORLD bounds from vertices, split into body and garment by submesh
            var renderer0 = avatar.umaData.GetRenderers()[0];
            var mesh = renderer0.sharedMesh;
            var vertices = mesh.vertices;
            var materials = renderer0.sharedMaterials;

            var allMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var allMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var gMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var gMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var garmentVerts = 0;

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
                var isGarment = !isBody && count == 6327;

                for (var i = 0; i < vertices.Length; i++)
                {
                    if (!used[i]) continue;
                    var world = renderer0.transform.TransformPoint(vertices[i]);
                    allMin = Vector3.Min(allMin, world);
                    allMax = Vector3.Max(allMax, world);
                    if (!isGarment) continue;
                    gMin = Vector3.Min(gMin, world);
                    gMax = Vector3.Max(gMax, world);
                    garmentVerts++;
                }
            }

            Say("avatar world bounds x " + F(allMin.x) + ".." + F(allMax.x)
                + "  y " + F(allMin.y) + ".." + F(allMax.y)
                + "  z " + F(allMin.z) + ".." + F(allMax.z));
            Say("garment world bounds x " + F(gMin.x) + ".." + F(gMax.x)
                + "  y " + F(gMin.y) + ".." + F(gMax.y)
                + "  z " + F(gMin.z) + ".." + F(gMax.z) + "  verts=" + garmentVerts);

            // target the middle of the garment's height, which is the torso
            var target = new Vector3((gMin.x + gMax.x) * 0.5f, (gMin.y + gMax.y) * 0.5f,
                (gMin.z + gMax.z) * 0.5f);
            Say("camera target=" + F(target.x) + "," + F(target.y) + "," + F(target.z));

            // THE EMPTY FRAMES. A SkinnedMeshRenderer is culled against its `bounds`, and in this scene those
            // bounds do not describe the geometry's frame (reported size 0.55 x 2.03 x 0.91 while the vertices
            // span 2 m in Z). A camera framed tightly on the real torso then misses the stale box and Unity
            // skips the mesh entirely, producing a clean empty render that looks exactly like a broken garment.
            foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skinned.updateWhenOffscreen = true;

            var views = new (string Name, Vector3 Eye)[]
            {
                ("minusY", new Vector3(0f, -1f, 0f)),
                ("plusY", new Vector3(0f, 1f, 0f)),
                ("plusX", new Vector3(1f, 0f, 0f)),
                ("minusX", new Vector3(-1f, 0f, 0f))
            };

            foreach (var view in views)
            {
                var path = Render(target, cameraObject, lightObject, view.Name, view.Eye);
                Say("wrote " + path);
            }

            Say("DONE_TORSO");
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

    private static string F(float value) => value.ToString("0.000");

    private static string Render(Vector3 target, GameObject cameraObject, GameObject lightObject,
        string view, Vector3 eye)
    {
        var camera = cameraObject.GetComponent<Camera>();
        if (camera == null)
        {
            camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f, 1f);
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 50f;
        }

        cameraObject.transform.position = target + eye.normalized * Distance;
        cameraObject.transform.LookAt(target, Vector3.forward);

        var sun = lightObject.GetComponent<Light>();
        if (sun == null)
        {
            sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.25f;
            sun.color = new Color(1f, 0.97f, 0.92f);
        }

        lightObject.transform.position = target + new Vector3(0.9f, -1.6f, 1.2f);
        lightObject.transform.LookAt(target, Vector3.forward);

        var previous = RenderTexture.active;
        var renderTarget = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = renderTarget;
            camera.Render();
            RenderTexture.active = renderTarget;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();

            var rootDir = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
            var directory = Path.Combine(rootDir, "artifacts/uma-export/torso");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "torso-" + view + ".png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            return path;
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(renderTarget);
            Object.DestroyImmediate(texture);
        }
    }
}
