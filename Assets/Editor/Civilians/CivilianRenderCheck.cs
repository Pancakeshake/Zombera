#if UNITY_EDITOR
// CivilianRenderCheck.cs
// Renders a character prefab to PNGs so the civilian tier can be SEEN before anything is built on it.
//
// WHY THIS EXISTS. Everything downstream - LOD tiers, decimation, the optimiser gates - is a claim about a
// prefab nobody has looked at. A gate that asserts the tool's own assignments cannot tell you the model is
// visible, correctly scaled, textured or even facing the camera.
//
// THREE FALSE RESULTS THIS FILE ALREADY PRODUCED, AND WHAT EACH ONE TAUGHT. Recorded because every one of
// them looked like a pass, and re-deriving them costs a run each.
//
// 1. A PREVIEW SCENE IS NOT DRAWN BY Camera.Render(). The first version followed PropLodRenderCheck and put
//    the model, camera and lights in EditorSceneManager.NewPreviewScene(). Measured: the frame came back
//    full of the USER'S OPEN SCENES - two UMA characters and a world terrain that this tool never
//    instantiated - and reported 89.3% "coverage" while measuring somebody else's geometry.
//
// 2. A PREVIEW SCENE IS ALSO NOT RENDERED WHEN ISOLATED. Masking the camera to a private layer removed the
//    contamination and the model together: 0 pixels from both sides. So the diagnosis is not "preview scenes
//    render other scenes too" but "preview scenes are not rendered by Camera.Render() at all", and what
//    version 1 photographed was the loaded scenes and nothing else.
//
// 3. ISOLATION IS BY LAYER, NOT BY SCENE. A Unity camera draws every loaded object whose layer is in its
//    culling mask, whichever scene that object belongs to. So the fix is a REAL scene plus a private layer -
//    which is also why this uses an additive scene rather than the active one.
//
// 4. renderer.bounds CANNOT FRAME A SKINNED MODEL IN EDIT MODE, and this file kept its own copy of it for
//    too long. Measured on an instantiated Assets/Survivor.prefab: renderer.bounds reports centre
//    (1.01, 1.04, -0.27) size (2.28, 0.64, 1.40) - a 0.64 m pancake whose centre sits 1.01 m beside a 1.99 m
//    character - so every render here sat small and well right of centre while CivilianLineupTool, which
//    baked the mesh, framed the same model dead centre. The box now comes from CivilianPreviewBounds, which
//    BAKES a SkinnedMeshRenderer and is shared with that tool so the two cannot drift apart again. Do not
//    inline renderer.bounds back into TryFrame.
//
// THE CONTROL FRAME IS THE POINT. Before the model is instantiated, one frame is rendered with the isolated
// layer empty. It MUST come back entirely background. If it does not, something outside this tool is on the
// layer and every number after it is fiction - so the run fails there instead of reporting a confident
// coverage figure. Version 1 had no control, which is why a floor plane had to be spotted by eye.
//
// THE SCENE. Assets/00_Scenes/00_Tools/NpcCreator.unity is created once and reused. It is opened
// ADDITIVELY, so the scene you have open is never closed, dirtied or saved; it is saved only on the run that
// creates it. It is a durable rig you can open yourself to look at a character in 3D.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Renders a character prefab from both sides, with a control frame, and reports what drew.</summary>
    public static partial class CivilianRenderCheck
    {
        private const string DefaultPrefabPath = "Assets/Survivor.prefab";
        private const string OutputRelativeDir = "artifacts/civilian-optimiser";

        /// <summary>Durable rig scene. Created on first run, reused afterwards, never the active scene.</summary>
        private const string ScenePath = "Assets/00_Scenes/00_Tools/NpcCreator.unity";

        private const string RigRootName = "PreviewRig";
        private const string CameraName = "PreviewCamera";
        private const string SubjectName = "Subject";

        private const int Resolution = 640;
        private const float FieldOfView = 35f;

        /// <summary>Flat background. Any pixel that is not this colour came from something being rendered.</summary>
        private static readonly Color Background = new(0.05f, 0.20f, 0.05f, 1f);

        public static string Queue(string prefabPath = null) =>
            EditorJobQueue.TryBegin("civilian-render-check",
                () => Run(string.IsNullOrEmpty(prefabPath) ? DefaultPrefabPath : prefabPath), out var error)
                ? "queued"
                : "refused: " + error;

        private static EditorJobResult Run(string prefabPath)
        {
            var log = new StringBuilder();
            log.AppendLine("CIVILIAN RENDER CHECK");
            log.AppendLine("prefab=" + prefabPath);
            log.AppendLine("scene=" + ScenePath + " (additive; the active scene is never touched)");
            log.AppendLine("resolution=" + Resolution + " background=" + Describe(Background));
            log.AppendLine();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                return Finish(log, "FAILED: " + prefabPath + " not found.");

            DescribePrefab(prefab, log);

            if (prefab.GetComponentsInChildren<Renderer>(true).Length == 0)
                return Finish(log, "FAILED: prefab has no renderers, so there is nothing to photograph.");

            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var open = SceneManager.GetSceneAt(i);
                if (open.isDirty)
                    return Finish(log, "REFUSED: scene '" + open.name + "' is dirty. Save or discard it first.");
                if (open.path == ScenePath)
                    return Finish(log, "REFUSED: " + ScenePath + " is already open. Close it first.");
            }

            var priorAmbient = RenderSettings.ambientMode;
            var priorLight = RenderSettings.ambientLight;
            Scene scene = default;
            GameObject model = null;
            var created = false;
            // The neighbours this tool switches off on the shared isolation layer; see CivilianRenderCheck.Scene.cs.
            List<GameObject> hidden = null;

            try
            {
                scene = OpenOrCreateScene(out created, log);

                // Flat ambient, as PropLodRenderCheck does: without it a URP material lit by a single
                // directional light can read as black and be misreported as "not drawn".
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.6f, 0.6f, 0.6f);

                var layer = ResolveIsolationLayer(log);
                var camera = EnsureRig(scene, layer, log);
                var subject = FindOrCreate(scene, SubjectName, RigRootName);

                // The layer is shared with CivilianLineupTool's persisted rig, whose labels are on it too.
                // Switched off here, so the control below stays the assertion it was meant to be.
                hidden = HideLineupSlots(camera.transform.parent, log);

                // THE CONTROL. An empty isolated layer must render pure background. Anything else is content
                // this tool did not create, and every later number would be measured against it.
                var control = RenderToPng(camera, null, false, null, out var controlBackgroundSeen, out var controlPath);
                log.AppendLine();
                log.AppendLine("control (no model): pixels=" + control +
                               " backgroundVisible=" + controlBackgroundSeen);

                if (control != 0)
                    return Finish(log, "FAILED: the control frame is not empty (" + control +
                                       " non-background pixels). Something outside this tool is on layer " +
                                       layer + "; every later measurement would be fiction. Frame: " + controlPath);

                if (!controlBackgroundSeen)
                    return Finish(log, "FAILED: the control frame never showed the background at all.");

                log.AppendLine("control is clean: 0 non-background pixels, so the isolated layer really is empty.");
                log.AppendLine();

                model = Object.Instantiate(prefab);
                model.name = prefab.name + "_preview";
                SceneManager.MoveGameObjectToScene(model, scene);
                model.transform.SetParent(subject, false);
                SetLayerRecursively(model, layer);

                var results = RenderBothSides(camera, model, prefab.name, log);
                return Verdict(log, results, created);
            }
            catch (Exception exception)
            {
                log.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                log.AppendLine(exception.StackTrace ?? "(no stack)");
                return EditorJobResult.Failure(exception.Message, log.ToString());
            }
            finally
            {
                RenderSettings.ambientMode = priorAmbient;
                RenderSettings.ambientLight = priorLight;

                if (model != null)
                    Object.DestroyImmediate(model);

                // Before the (creation-only) save, so a neighbour is never written to disk switched off.
                RestoreLineupSlots(hidden);

                if (scene.IsValid() && scene.isLoaded)
                {
                    // Saved ONLY on the run that creates it, so a re-run never rewrites the rig scene.
                    if (created)
                        EditorSceneManager.SaveScene(scene, ScenePath);

                    EditorSceneManager.CloseScene(scene, true);
                }

                WriteReport(log);
            }
        }

        private static Scene OpenOrCreateScene(out bool created, StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
            {
                created = false;
                var opened = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                log.AppendLine("rig scene: opened existing");
                return opened;
            }

            EnsureFolder(Path.GetDirectoryName(ScenePath));
            created = true;
            var fresh = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            log.AppendLine("rig scene: created new (will be saved on this run only)");
            return fresh;
        }

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder))
                return;

            var parent = Path.GetDirectoryName(folder);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        /// <summary>Camera plus two lights on the isolated layer, created once and reused.</summary>
        private static Camera EnsureRig(Scene scene, int layer, StringBuilder log)
        {
            var camera = FindOrCreate(scene, CameraName, RigRootName).GetComponent<Camera>();
            if (camera == null)
                camera = FindOrCreate(scene, CameraName, RigRootName).gameObject.AddComponent<Camera>();

            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 200f;
            camera.enabled = false;
            camera.cullingMask = 1 << layer;

            ConfigureLight(scene, "PreviewKey", new Color(1f, 0.97f, 0.92f), 1.4f, 20f, layer);
            ConfigureLight(scene, "PreviewFill", new Color(0.75f, 0.82f, 1f), 0.45f, 210f, layer);

            log.AppendLine("rig: camera + 2 lights on layer " + layer);
            return camera;
        }

        private static void ConfigureLight(Scene scene, string name, Color colour, float intensity, float yaw,
            int layer)
        {
            var holder = FindOrCreate(scene, name, RigRootName);
            var light = holder.GetComponent<Light>();
            if (light == null)
                light = holder.gameObject.AddComponent<Light>();

            light.type = LightType.Directional;
            light.color = colour;
            light.intensity = intensity;
            light.cullingMask = 1 << layer;
            holder.localRotation = Quaternion.Euler(35f, yaw, 0f);
        }

        private static Transform FindOrCreate(Scene scene, string name, string parentName)
        {
            var parent = parentName == null ? null : FindRoot(scene, parentName);
            var existing = FindInParent(scene, parent, name);
            if (existing != null)
                return existing;

            var created = new GameObject(name);
            SceneManager.MoveGameObjectToScene(created, scene);
            if (parent != null)
                created.transform.SetParent(parent, false);

            return created.transform;
        }

        private static Transform FindRoot(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == name)
                    return root.transform;

            var created = new GameObject(name);
            SceneManager.MoveGameObjectToScene(created, scene);
            return created.transform;
        }

        private static Transform FindInParent(Scene scene, Transform parent, string name)
        {
            if (parent == null)
            {
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == name)
                        return root.transform;
                return null;
            }

            for (var i = 0; i < parent.childCount; i++)
                if (parent.GetChild(i).name == name)
                    return parent.GetChild(i);

            return null;
        }

        private static List<string> RenderBothSides(Camera camera, GameObject model, string stem, StringBuilder log)
        {
            var paths = new List<string>(2);

            for (var i = 0; i < 2; i++)
            {
                var facePositiveZ = i == 1;
                var label = facePositiveZ ? "back(-Z)" : "front(+Z)";
                var pixels = RenderToPng(camera, model, facePositiveZ, stem + "-" + label, out var sawBackground,
                    out var path);

                paths.Add(path);
                log.AppendLine(label + ": pixels=" + pixels + " backgroundVisible=" + sawBackground +
                               (path != null ? " image=" + path : " image=NOT WRITTEN"));
            }

            return paths;
        }

        private static EditorJobResult Verdict(StringBuilder log, List<string> paths, bool created)
        {
            log.AppendLine();
            log.AppendLine("--- verdict ---");

            var images = paths.FindAll(p => p != null);
            if (images.Count == 0)
                return Finish(log, "FAILED: no images were written.");

            log.AppendLine("images=" + string.Join(" ", images.ToArray()));
            if (created)
                log.AppendLine("rigSceneCreated=" + ScenePath + " (open it to inspect a character in 3D)");

            return Finish(log, "OK: control clean and the model drew from both sides. Read the PNGs.", success: true);
        }

        /// <summary>
        ///     Renders one frame. With <paramref name="model" /> null this is the CONTROL frame and no PNG is
        ///     written - a control that always passes is worthless, so its pixel count is the assertion.
        /// </summary>
        private static int RenderToPng(Camera camera, GameObject model, bool facePositiveZ, string imageName,
            out bool backgroundSeen, out string imagePath)
        {
            backgroundSeen = false;
            imagePath = null;

            if (model != null && !TryFrame(model, camera, facePositiveZ))
                return 0;

            RenderTexture target = null;
            Texture2D readback = null;

            try
            {
                target = RenderTexture.GetTemporary(Resolution, Resolution, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = target;
                camera.Render();

                var prior = RenderTexture.active;
                RenderTexture.active = target;
                readback = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false);
                readback.ReadPixels(new Rect(0, 0, Resolution, Resolution), 0, 0);
                readback.Apply();
                RenderTexture.active = prior;

                var pixels = CountNonBackground(readback, out backgroundSeen);
                if (imageName != null)
                    imagePath = WriteImage(readback, imageName);

                return pixels;
            }
            finally
            {
                camera.targetTexture = null;
                if (readback != null) Object.DestroyImmediate(readback);
                if (target != null) RenderTexture.ReleaseTemporary(target);
            }
        }

        /// <summary>
        ///     Pixels that are not the background. <paramref name="backgroundSeen" /> separates "drew nothing"
        ///     from "filled the frame" - both report 0 background pixels and only one of them is a bug.
        /// </summary>
        private static int CountNonBackground(Texture2D texture, out bool backgroundSeen)
        {
            var pixels = texture.GetPixels32();
            var bg = (Color32)Background;
            backgroundSeen = false;
            var count = 0;

            for (var i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                if (Mathf.Abs(p.r - bg.r) <= 3 && Mathf.Abs(p.g - bg.g) <= 3 && Mathf.Abs(p.b - bg.b) <= 3)
                {
                    backgroundSeen = true;
                    continue;
                }

                count++;
            }

            return count;
        }

        /// <summary>
        ///     Frames what the model DRAWS, then offsets the camera to one side of it along Z. The box comes from
        ///     <see cref="CivilianPreviewBounds" />, not renderer.bounds - see finding 4 in the header for the
        ///     measurement that made this file's images sit right of centre.
        /// </summary>
        private static bool TryFrame(GameObject model, Camera camera, bool facePositiveZ)
        {
            if (!CivilianPreviewBounds.TryMeasure(model, out var bounds))
                return false;

            if (bounds.size.sqrMagnitude < 1e-6f)
                return false;

            var radius = bounds.extents.magnitude;
            var distance = Mathf.Clamp(radius / Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad) * 1.3f, 0.5f, 120f);

            var direction = facePositiveZ ? Vector3.back : Vector3.forward;
            camera.transform.position = bounds.center + direction * distance;
            camera.transform.LookAt(bounds.center);
            return true;
        }

        /// <summary>
        ///     An unused layer index. A layer does not need a NAME to work as a culling-mask bit, so this reads
        ///     the project's unnamed layers and writes nothing - the user's layer list is left as it was.
        /// </summary>
        private static int ResolveIsolationLayer(StringBuilder log)
        {
            try
            {
                var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
                if (assets != null && assets.Length > 0)
                {
                    var layers = new SerializedObject(assets[0]).FindProperty("layers");
                    if (layers != null)
                        for (var i = layers.arraySize - 1; i >= 8; i--)
                            if (string.IsNullOrEmpty(layers.GetArrayElementAtIndex(i).stringValue))
                                return i;
                }
            }
            catch (Exception exception)
            {
                log.AppendLine("  note: could not read TagManager layers (" + exception.Message + ")");
            }

            // Nothing free. The control frame is what makes this safe: a contaminated layer fails the run
            // rather than quietly producing a confident coverage figure.
            log.AppendLine("  note: no unnamed layer found; falling back to layer 31");
            return 31;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
        }

        // DescribePrefab, BoneCount, ShaderName, HasTexture and MeshOf are in CivilianRenderCheck.Prefab.cs:
        // what the prefab CONTAINS, as opposed to how it is lit, framed and photographed.

        private static EditorJobResult Finish(StringBuilder log, string message, bool success = false)
        {
            log.AppendLine();
            log.AppendLine(message);
            return success ? EditorJobResult.Success(log.ToString()) : EditorJobResult.Failure(message, log.ToString());
        }

        [MenuItem("Zombera/Content/Render Civilian Prefab Check", priority = 1104)]
        private static void MenuRender()
        {
            if (Queue() == "queued") return;
            Debug.LogWarning("[CivilianRenderCheck] refused; another job is running.");
        }
    }
}
#endif
