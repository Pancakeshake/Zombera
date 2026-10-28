using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Renders the HUD preview prefab to PNGs without touching the open scene.
    /// </summary>
    /// <remarks>
    ///     THE CAPTURE LIVES IN A THROWAWAY SCENE. The prefab is instantiated into a NEW EMPTY additive scene which is
    ///     closed - never saved - at the end of the call, and the previously active scene is made active again. This
    ///     is not tidiness: the editor is shared, the open scene is worth a gigabyte and is regenerated anyway, and a
    ///     capture that dirtied it would hand the next session a save prompt it must not accept.
    ///     <para>
    ///         THE TEMP SCENE IS MADE ACTIVE WHILE IT IS BUILT. <c>new GameObject</c> always lands in the ACTIVE
    ///         scene, so creating the camera first and moving it afterwards marks the previous scene dirty on the way
    ///         through. Making the empty scene active up front means every object is born in it, and restoring the
    ///         previous active scene is the last thing the call does.
    ///     </para>
    ///     <para>
    ///         THE RENDER TEXTURE SIZE IS THE SCREEN. The camera renders straight into an ARGB32 target of the
    ///         requested resolution, and CanvasScaler's ScaleWithScreenSize reads that as the display size. Because
    ///         the scaler matches HEIGHT (1.0), the canvas scale is H/940 - the same s the offline resolver uses - so
    ///         1920x1080 shows the layout at 1080/940 rather than at a matching-width scale.
    ///     </para>
    ///     <para>
    ///         THE CANVAS IS SWITCHED TO SCREEN SPACE CAMERA FOR THE RENDER. A Screen Space Overlay canvas is
    ///         composited by the renderer and is invisible to <c>Camera.Render</c>, so rendering it that way produces
    ///         an empty frame - the same failure <c>CharacterCreatorSnapshot</c> records. The prefab is saved as
    ///         Overlay so it does not hold a reference to a camera that no longer exists; only this call changes the
    ///         mode, on the instance it is about to destroy.
    ///     </para>
    /// </remarks>
    public static class HudPreviewCapture
    {
        private const string DefaultOutput = "artifacts/icon-sheet/unity_render.png";
        private const string DefaultHdOutput = "artifacts/icon-sheet/unity_render_1920x1080.png";
        private const string DefaultDialogueOutput = "artifacts/icon-sheet/unity_dialogue.png";

        private const int HdWidth = 1920;
        private const int HdHeight = 1080;

        /// <summary>
        ///     Renders the prefab. With no arguments it writes BOTH standard captures (design and 1920x1080);
        ///     an explicit path or resolution renders that one image.
        /// </summary>
        public static string Capture(string outPath = null, int width = 0, int height = 0)
        {
            if (string.IsNullOrEmpty(outPath) && width <= 0 && height <= 0) return CaptureAll();
            return Render(outPath, width, height, false);
        }

        /// <summary>Renders with the prefab's inactive Dialogue group switched on.</summary>
        public static string CaptureDialogue(string outPath = null, int width = 0, int height = 0)
        {
            return Render(outPath, width, height, true);
        }

        /// <summary>Renders the design capture and the 1920x1080 capture, returning both summaries.</summary>
        public static string CaptureAll()
        {
            var design = Capture(DefaultOutput, HudPreviewPaths.DesignWidth, HudPreviewPaths.DesignHeight);
            var hd = Capture(DefaultHdOutput, HdWidth, HdHeight);
            return design + "\n" + hd;
        }

        private static string Render(string outPath, int width, int height, bool dialogue)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HudPreviewPaths.PrefabPath);
            if (prefab == null)
                throw new FileNotFoundException(
                    "The HUD preview prefab is not at '" + HudPreviewPaths.PrefabPath + "'. Run Build first.",
                    HudPreviewPaths.PrefabPath);

            var renderWidth = width > 0 ? width : HudPreviewPaths.DesignWidth;
            var renderHeight = height > 0 ? height : HudPreviewPaths.DesignHeight;
            var path = ResolveOutput(outPath, dialogue ? DefaultDialogueOutput : DefaultOutput);
            var previousActive = SceneManager.GetActiveScene();
            var scene = default(Scene);
            GameObject instance = null;
            Camera camera = null;
            RenderTexture target = null;

            try
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                EditorSceneManager.SetActiveScene(scene);

                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                camera = CreateCamera(scene, renderWidth, renderHeight, out target);
                AttachCanvas(instance, camera);
                if (dialogue) ActivateDialogue(instance);

                Canvas.ForceUpdateCanvases();
                camera.Render();
                var bytes = WritePng(target, path);

                Debug.Log("[HudPreviewCapture] Rendered " + renderWidth + "x" + renderHeight + " to " + path
                          + (dialogue ? " (Dialogue active)" : string.Empty));
                return "Capture: wrote " + path + " (" + renderWidth + "x" + renderHeight + ", " + bytes
                       + " bytes" + (dialogue ? ", dialogue" : string.Empty) + ")";
            }
            finally
            {
                Release(camera, instance, target, scene, previousActive);
            }
        }

        // ------------------------------------------------------------------ scene

        private static Camera CreateCamera(Scene scene, int width, int height, out RenderTexture target)
        {
            var go = new GameObject("__HudPreviewCaptureCamera", typeof(Camera));
            if (go.scene != scene) SceneManager.MoveGameObjectToScene(go, scene);

            var camera = go.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << HudPreviewPaths.UiLayer;
            camera.orthographic = true;

            // One world unit per pixel: the canvas is rendered into a target of exactly this size, so half the
            // target height keeps the projection 1:1 while the CanvasScaler applies the design scale.
            camera.orthographicSize = height * 0.5f;
            camera.aspect = (float)width / height;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 10f;

            target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            target.Create();
            camera.targetTexture = target;
            return camera;
        }

        private static void AttachCanvas(GameObject instance, Camera camera)
        {
            var canvas = instance.GetComponent<Canvas>();
            if (canvas == null) throw new InvalidOperationException("The HudPreviewCanvas prefab has no Canvas.");

            // Re-asserted here: a prefab saved before the builder set the layer would render to an empty frame, and
            // an empty PNG is indistinguishable from a layout with no elements.
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = HudPreviewPaths.UiLayer;

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1f;
        }

        /// <summary>Turns the Dialogue group on for a dialogue capture; the prefab stores it inactive.</summary>
        private static void ActivateDialogue(GameObject instance)
        {
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
            {
                if (!string.Equals(t.name, HudPreviewBuilder.DialogueGroupName, StringComparison.Ordinal)) continue;

                t.gameObject.SetActive(true);
                return;
            }

            Debug.LogWarning("[HudPreviewCapture] The prefab has no '" + HudPreviewBuilder.DialogueGroupName
                             + "' group to activate.");
        }

        private static void Release(Camera camera, GameObject instance, RenderTexture target, Scene scene,
                                    Scene previousActive)
        {
            if (camera != null)
            {
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }

            if (instance != null) UnityEngine.Object.DestroyImmediate(instance);

            // The previous scene must be active again BEFORE the empty one is closed.
            if (previousActive.IsValid() && SceneManager.GetActiveScene() != previousActive)
                EditorSceneManager.SetActiveScene(previousActive);

            if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            if (target != null) UnityEngine.Object.DestroyImmediate(target);
        }

        // ------------------------------------------------------------------ pixels

        private static int WritePng(RenderTexture target, string path)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = target;

            var texture = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                texture.ReadPixels(new Rect(0f, 0f, target.width, target.height), 0, 0);
                texture.Apply();

                var bytes = texture.EncodeToPNG();
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                File.WriteAllBytes(path, bytes);
                return bytes.Length;
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static string ResolveOutput(string outPath, string fallback)
        {
            var relative = string.IsNullOrEmpty(outPath) ? fallback : outPath;
            return Path.IsPathRooted(relative) ? relative : HudPreviewPaths.Full(relative);
        }
    }
}
