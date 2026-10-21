using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Zombera.Editor.Characters
{
    /// <summary>
    /// Opens the variant scene and renders its own Main Camera to a PNG, so the saved scene is verified
    /// rather than assumed.
    /// </summary>
    internal static class RenderVariantScene
    {
        private const string ScenePath = "Assets/00_Scenes/CivilianVariants.unity";
        private const string OutPath = "A:/Zombera/artifacts/variant-verify/scene-preview.png";

        public static void Apply()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError($"[scene-render] could not open {ScenePath}");
                return;
            }

            var cam = Camera.main;
            if (cam == null)
            {
                Debug.LogError("[scene-render] scene has no Main Camera");
                return;
            }

            const int w = 1600, h = 700;
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();

            var prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prevActive;

            Directory.CreateDirectory(Path.GetDirectoryName(OutPath)!);
            File.WriteAllBytes(OutPath, tex.EncodeToPNG());
            Debug.Log($"[scene-render] wrote {OutPath} ({w}x{h})");

            // Report what is actually in the frame, so "it rendered" cannot be confused with "it has
            // content in it".
            var renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            var visible = 0;
            var bounds = new Bounds();
            var first = true;
            foreach (var r in renderers)
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.name == "Ground") continue;
                visible++;
                if (first) { bounds = r.bounds; first = false; }
                else bounds.Encapsulate(r.bounds);
            }
            Debug.Log($"[scene-render] skinned/scene renderers (excluding ground) = {visible}");
            if (visible > 0)
                Debug.Log($"[scene-render] combined bounds = center {bounds.center} size {bounds.size}");
            Debug.Log($"[scene-render] camera at {cam.transform.position} fov={cam.fieldOfView}");

            Object.DestroyImmediate(tex);
            RenderTexture.ReleaseTemporary(rt);
            cam.targetTexture = prevTarget;
            Debug.Log("DONE_SCENE_RENDER");
        }
    }
}
