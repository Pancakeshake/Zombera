#if UNITY_EDITOR
// WorldHudV3Capture.cs
//
// Renders the LIVE world HUD (WorldHUDCanvas.prefab) to a PNG, outside the open scene.
//
// EDIT-MODE SIDE EFFECTS - READ BEFORE CHANGING THE INSTANTIATION ORDER.
// The HUD prefab carries gameplay controllers, and two of them react in EDIT mode:
//
//   * WorldHUDController.OnValidate (EditorLayoutPreview) queues an EditorApplication.delayCall that calls
//     SetActive on the bottom bar / crafting panel / portrait strip so the designer sees a populated HUD.
//     The same class's Awake DESTROYS the whole canvas outside a World/Tester/Quick Play scene - NOT guarded
//     here by a scene name, because that Awake does not run in edit mode: the class has no
//     [ExecuteAlways]/[ExecuteInEditMode] (verified by reading every partial), so Unity never calls
//     Awake/Start/OnEnable for it while a run_script executes. The destruction is therefore play-mode-only;
//     this capture never enters play mode.
//   * CraftingTabController.OnValidate (EditorPreview) queues a delayCall that INSTANTIATES preview category /
//     recipe / ingredient rows into the instance and calls EditorUtility.SetDirty - a scene-dirtying, image-
//     changing edit-mode write that has nothing to do with the authored HUD.
//
// Both writes are deferred to the next editor tick, so they cannot run inside this synchronous call - but they
// are still queued against the instance, and the guard has to survive them. It does two things, both on the
// INSTANCE ONLY:
//   1. every instantiated PROJECT-SCRIPT MonoBehaviour that Unity WOULD drive in edit mode (an OnValidate
//      method, or an [ExecuteAlways]/[ExecuteInEditMode] attribute) is disabled before the canvas is updated.
//      Unity UI's own components are deliberately exempt: Graphic/Image/TextMeshProUGUI and ContentSizeFitter
//      implement OnValidate too, and disabling those would blank the HUD or break its layout.
//   2. every pending EditorApplication.delayCall whose target belongs to the temp scene is unsubscribed, so
//      the preview rebuild that instantiation just queued cannot fire into a scene that is being closed -
//      and cannot touch the authored children of the instance while the frame is captured.
// The prefab ASSET is never loaded for edit, never dirtied and never saved; the instance dies with the
// throwaway additive scene.
//
// OVERLAYS ARE HIDDEN ON THE INSTANCE because edit mode runs no Awake/Start, so every overlay the runtime
// hides is still ACTIVE in the asset - the nested PauseMenuPanel instance (full-screen pause + save/load
// menu) and Panels (whose CraftingPanel is active) would otherwise draw over the HUD in the capture.

using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Renders WorldHUDCanvas.prefab from a throwaway additive scene, without touching the open one.
    /// </summary>
    /// <remarks>
    ///     THE SAME SHAPE AS <see cref="HudPreviewCapture" />, WITH TWO DELIBERATE DIFFERENCES. It mirrors that
    ///     tool's scene / camera / RenderTexture sequence (its helpers are private, so they are mirrored rather
    ///     than called) but renders at 1920x1080 by default and clears to the flat #16171C the live HUD is judged
    ///     against. The camera draws EVERY layer: the live canvas is on layer 0, not the preview canvas's UI
    ///     layer 5, and re-stamping 877 transforms to layer 5 would be a far larger instance mutation than
    ///     widening one culling mask.
    ///     <para>
    ///         THE CANVAS IS SWITCHED TO SCREEN SPACE CAMERA FOR THE RENDER. The prefab is saved as Overlay, and
    ///         an Overlay canvas is composited by the renderer - invisible to <c>Camera.Render</c>, which would
    ///         produce an empty grey frame. The mode is changed on the instance that is about to be destroyed.
    ///     </para>
    ///     <para>
    ///         THE PREVIOUS SCENE IS RESTORED BEFORE THE EMPTY ONE IS CLOSED, and the temp scene is closed
    ///         without saving. Nothing here may mark the open scene dirty: the editor is shared and the open
    ///         world scene is regenerated anyway.
    ///     </para>
    /// </remarks>
    public static class WorldHudV3Capture
    {
        public const int DefaultWidth = 1920;
        public const int DefaultHeight = 1080;

        /// <summary>Where <see cref="CaptureLive" /> writes when no path is given.</summary>
        public const string DefaultOutput = "artifacts/icon-sheet/live/unity_live_1920x1080.png";

        /// <summary>#16171C - the flat dark grey the live HUD capture is composited over.</summary>
        private static readonly Color Background = new Color32(0x16, 0x17, 0x1C, 0xFF);

        /// <summary>The direct root children of the canvas that carry the HUD; every other root is an overlay.</summary>
        private static readonly string[] KeptRoots = { "TopBar", "BottomBar", "WantedGroup" };

        /// <summary>
        ///     Renders the live HUD prefab at <paramref name="width" /> x <paramref name="height" /> (1920x1080
        ///     when omitted) and returns a one-line summary.
        /// </summary>
        public static string CaptureLive(int width = DefaultWidth, int height = DefaultHeight, string outPath = null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudV3Skin.PrefabPath);
            if (prefab == null)
                throw new FileNotFoundException(
                    "The WorldHUDCanvas prefab is not at '" + WorldHudV3Skin.PrefabPath + "'.",
                    WorldHudV3Skin.PrefabPath);

            var renderWidth = width > 0 ? width : DefaultWidth;
            var renderHeight = height > 0 ? height : DefaultHeight;
            var path = ResolveOutput(outPath);
            var previousActive = SceneManager.GetActiveScene();
            var scene = default(Scene);
            GameObject instance = null;
            Camera camera = null;
            RenderTexture target = null;

            try
            {
                // Make the empty scene active FIRST: new GameObject always lands in the active scene, so building
                // the camera before this would put it in (and dirty) the scene the editor currently has open.
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                EditorSceneManager.SetActiveScene(scene);

                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);

                // The instance carries the prefab's play-mode controllers; silence the ones Unity would drive in
                // edit mode BEFORE anything forces a canvas rebuild. Asset untouched - this is a scene instance.
                var disabled = DisableEditModeBehaviours(instance);
                var hidden = HideOverlays(instance);

                camera = CreateCamera(scene, renderWidth, renderHeight, out target);
                AttachCanvas(instance, camera);

                Canvas.ForceUpdateCanvases();
                camera.Render();
                var bytes = WritePng(target, path);

                Debug.Log("[WorldHudV3Capture] Rendered live HUD " + renderWidth + "x" + renderHeight + " to "
                          + path + ", " + hidden + " overlay root(s) hidden");
                return "CaptureLive: wrote " + path + " (" + renderWidth + "x" + renderHeight + ", " + bytes
                       + " bytes, " + disabled + " edit-mode behaviour(s) disabled, " + hidden
                       + " overlay root(s) hidden)";
            }
            finally
            {
                Release(camera, instance, target, scene, previousActive);
            }
        }

        // ------------------------------------------------------------------ edit-mode guard

        /// <summary>
        ///     Disables, on the instance only, every project-script component Unity would call back into in edit mode.
        /// </summary>
        /// <remarks>
        ///     THE NAMESPACE TEST IS LOAD-BEARING. Unity UI's own components also implement <c>OnValidate</c> -
        ///     <c>Graphic</c> (and therefore every Image/TextMeshProUGUI) and <c>ContentSizeFitter</c> do - so a
        ///     bare "has OnValidate" test would disable the HUD's images and text and render an empty frame. Only
        ///     components that belong to this project's own code (namespace <c>Zombera…</c>) are candidates; the
        ///     UI/layout components are exactly the ones the capture must leave running.
        /// </remarks>
        private static int DisableEditModeBehaviours(GameObject instance)
        {
            var disabled = 0;
            foreach (var behaviour in instance.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || !behaviour.enabled) continue;
                if (!RunsInEditMode(behaviour.GetType())) continue;

                behaviour.enabled = false;
                disabled++;
            }

            PurgeInstanceDelayCalls(instance);
            return disabled;
        }

        /// <summary>
        ///     True when this is a project script Unity drives in edit mode: an OnValidate callback, or an
        ///     always-on attribute.
        /// </summary>
        private static bool RunsInEditMode(Type type)
        {
            if (!IsProjectScript(type)) return false;

            if (Attribute.IsDefined(type, typeof(ExecuteAlways), true)) return true;
            if (Attribute.IsDefined(type, typeof(ExecuteInEditMode), true)) return true;

            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return type.GetMethod("OnValidate", Flags) != null;
        }

        private static bool IsProjectScript(Type type)
        {
            var ns = type.Namespace;
            return ns != null && ns.StartsWith("Zombera", StringComparison.Ordinal);
        }

        /// <summary>
        ///     Unsubscribes deferred editor callbacks that belong to the throwaway scene's instance.
        /// </summary>
        /// <remarks>
        ///     Both preview hooks queue their work through <c>EditorApplication.delayCall</c>. Clearing the whole
        ///     delegate would break unrelated editor tooling, so only callbacks whose TARGET is a component in
        ///     this scene are removed - the scene is new and empty, so those can only be the instance's own.
        /// </remarks>
        private static void PurgeInstanceDelayCalls(GameObject instance)
        {
            var pending = EditorApplication.delayCall;
            if (pending == null) return;

            foreach (var callback in pending.GetInvocationList())
            {
                if (!BelongsToScene(callback.Target, instance)) continue;
                EditorApplication.delayCall -= (EditorApplication.CallbackFunction)callback;
            }
        }

        private static bool BelongsToScene(object target, GameObject instance)
        {
            if (target is not Component component) return false;
            if (component == null) return false;
            return component.gameObject.scene == instance.scene;
        }

        /// <summary>
        ///     Deactivates, on the instance only, every direct root child that is not part of the HUD itself.
        /// </summary>
        /// <remarks>
        ///     EDIT MODE RUNS NO <c>Awake</c>/<c>Start</c>, so the overlays the runtime hides are still ACTIVE in
        ///     the prefab asset: <c>PauseMenuPanel</c> (the nested pause + save/load menu) and <c>Panels</c> (with
        ///     <c>CraftingPanel</c> active) would otherwise draw over the captured HUD. Only the DIRECT children
        ///     are visited - the HUD's own roots (<see cref="KeptRoots" />) keep everything below them - and only
        ///     children that were already <c>activeSelf</c> are counted, so the number reports what this call
        ///     actually changed. The prefab asset is never touched: the instance lives in the temp scene that is
        ///     closed unsaved.
        /// </remarks>
        private static int HideOverlays(GameObject instance)
        {
            var hidden = 0;
            var roots = instance.transform;

            for (var i = 0; i < roots.childCount; i++)
            {
                var child = roots.GetChild(i).gameObject;
                if (!child.activeSelf) continue;
                if (Array.IndexOf(KeptRoots, child.name) >= 0) continue;

                child.SetActive(false);
                hidden++;
            }

            return hidden;
        }

        // ------------------------------------------------------------------ scene

        private static Camera CreateCamera(Scene scene, int width, int height, out RenderTexture target)
        {
            var go = new GameObject("__WorldHudV3CaptureCamera", typeof(Camera));
            if (go.scene != scene) SceneManager.MoveGameObjectToScene(go, scene);

            var camera = go.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;

            // Every layer: the live canvas is on layer 0 (unlike HudPreviewCanvas), and the temp scene holds
            // nothing but this camera and the HUD, so nothing unrelated can leak into the frame.
            camera.cullingMask = ~0;
            camera.orthographic = true;

            // One world unit per pixel: the canvas renders into a target of exactly this size.
            camera.orthographicSize = height * 0.5f;
            camera.aspect = (float)width / height;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 10f;

            target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            target.Create();
            camera.targetTexture = target;
            return camera;
        }

        /// <summary>Points the instance's canvas at the capture camera - on the instance, never the prefab.</summary>
        private static void AttachCanvas(GameObject instance, Camera camera)
        {
            var canvas = instance.GetComponent<Canvas>();
            if (canvas == null) canvas = instance.GetComponentInChildren<Canvas>(true);
            if (canvas == null) throw new InvalidOperationException("The WorldHUDCanvas prefab has no Canvas.");

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1f;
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

        private static string ResolveOutput(string outPath)
        {
            var relative = string.IsNullOrEmpty(outPath) ? DefaultOutput : outPath;
            return Path.IsPathRooted(relative) ? relative : HudPreviewPaths.Full(relative);
        }
    }
}
#endif
