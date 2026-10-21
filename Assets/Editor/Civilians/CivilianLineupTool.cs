#if UNITY_EDITOR
// CivilianLineupTool.cs
// Lays the civilian variants out in a LINE inside NpcCreator.unity, gives each position its OWN persistent
// camera and a floating label naming the pipeline step, and renders one PNG per position.
//
// WHY. Tier counts and weight fidelity say nothing about whether a step still LOOKS like a civilian. Steps
// side by side, with the step name ON the image, make "which tier is good enough" a question answered by
// looking - the shape asked for: "create civilians in line so the first being a complete civilian then label
// it with the step above its head, a camera for each civilian position so we get a screenshot of each step."
//
// FOUR THINGS THIS FILE HAD TO MEASURE. Each would otherwise have produced a confident wrong image.
//
// 1. renderer.bounds IS A LIE FOR THIS MODEL IN EDIT MODE. Measured on Assets/Survivor.prefab it reports
//    centre (1.01, 1.04, -0.27) size (2.28, 0.64, 1.40) - a pancake 0.64 m tall whose centre sits 1.01 m
//    beside a 1.99 m character - and the mesh's OWN bounds are authored Z-up (1.56, 0.39, 1.99: the height is
//    on Z). Framing either puts the figure at the frame's edge and hangs the label across its chest, which is
//    what the existing rig did: NpcCreator's PreviewCamera sits at x=1.014 because it framed the pancake, and
//    its render has the figure 0.8 frame-widths right of centre. BakeMesh applies the skinning and returns
//    what is drawn - centre (0.01, 0.97, 0.00) size (0.82, 1.99, 0.81), feet on y=0. Bake, then frame.
//    THAT MEASUREMENT NOW LIVES IN CivilianPreviewBounds.cs, shared with CivilianRenderCheck: both tools had
//    their own copy and only this one baked, so only this one was centred. Do not inline it back.
// 2. A LEGACY TextMesh DOES RENDER UNDER URP, but only with the font's own material ("GUI/Text Shader").
//    World block height is LINEAR IN BOTH KNOBS: block = 0.2271 * characterSize * fontSize (measured at
//    48/0.10, 48/0.20, 48/0.40, 96/0.20, 24/0.20), so a large fontSize with a small characterSize is what
//    keeps a dynamic font crisp. MeshFilter.sharedMesh is NULL on a TextMesh: bounds is the only measurement.
//    (The label itself is built in CivilianLineupTool.Subject.cs, which is where that math lives.)
// 3. ISOLATION IS BY LAYER, BUT ACTIVATION IS WHAT KEEPS NEIGHBOURS OUT. There are not enough free layers for
//    one per slot, so all slots share ResolveIsolationLayer's layer - which keeps the rest of the editor out
//    but not slot 2 out of slot 0's camera, 2 m away and well inside a 3.5 m frame. Each capture therefore
//    activates ONE slot and deactivates the others.
// 4. THE CONTROL FRAME IS MANDATORY, and it fails the run BEFORE any slot is photographed. A leftover on the
//    shared layer would otherwise be photographed as if it were a model, and the run would report success.
//
// NOTHING IS WRITTEN EXCEPT THE RIG SCENE AND THE ARTEFACTS. Simplification is IN MEMORY: the mesh is cloned
// (never simplified in place - the prefab asset is shared with every other user of it), the clone goes to
// CivilianTierSimplifier, the result is assigned to the instance's sharedMesh, and both are destroyed before
// the run ends. No asset is created, saved or imported.
//
// THE RIG SCENE IS SAVED WHEN THIS RUN CHANGED IT, and not written at all when it did not. "Save only on the
// run that creates it" was the old policy and it never fired here: CivilianRenderCheck creates
// NpcCreator.unity, so this tool always took the open-existing path, and its per-slot cameras and labels were
// rebuilt on every run and never persisted - the opposite of what this header used to say. The comparison
// that decides it, and why a dirty flag cannot, is in CivilianLineupTool.RigScene.cs.
//
// THE SAVED SCENE HOLDS THE RIG AND NO CHARACTERS, AND THAT IS NOT A BUG. Every instance is destroyed before
// the scene is written, because a decimated slot's mesh is a clone created in memory this run with no asset
// behind it - it cannot survive a save. What persists is one Slot_* root per step carrying that step's CAMERA
// and its LABEL: the label stays ACTIVE and prints the step name with its achieved counts, and the Subject
// holder is left INACTIVE and empty, as a gap where the character stood. The scene is opened ADDITIVELY and is
// never the active scene; nothing here saves, dirties, opens or closes a scene the user has open.
//
// THIS FILE HOLDS THE RUN AND THE RIG: the roster, the scene, the lights, the control frame, the captures and
// the report. The per-slot subject, its bounds, its label and its framing are in
// CivilianLineupTool.Subject.cs - this was 594 lines with both in it, and AGENTS.md section 2 wants < 500.
// Whether the rig scene has to be written at all is in CivilianLineupTool.RigScene.cs.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Renders one image per pipeline step, each slot framed by its own persistent camera.</summary>
    public static partial class CivilianLineupTool
    {
        private const string SubjectPrefab = "Assets/Survivor.prefab";

        /// <summary>THE LINEUP, in render order. Slot 0 is the complete civilian, as asked for.</summary>
        /// <remarks>
        ///     A SLOT NAMES ONE REDUCTION, NEVER BOTH. <c>TargetTriangles</c> above zero is an ABSOLUTE triangle
        ///     count and the quality is SOLVED for it; otherwise <c>Quality</c> above zero is that ratio; both
        ///     zero renders the complete mesh. The last slot is the point of the absolute form: nobody yet
        ///     knows where this civilian stops looking like a person, so the only way to find out is to render
        ///     a specific count and look at it.
        /// </remarks>
        private static readonly (string Label, string Prefab, float Quality, int TargetTriangles)[] Slots =
        {
            ("Complete", SubjectPrefab, 0f, 0),
            // The UMA bake prefab (00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab) is NOT a
            // stage: Survivor.prefab references the very same mesh (CivilianMesh_20260119), so it rendered
            // identical counts and identical pixels. Restore an entry here only for a genuinely distinct source.
            ("Decimated 0.50", SubjectPrefab, 0.50f, 0),
            ("Decimated 0.25", SubjectPrefab, 0.25f, 0),
            ("Decimated ~1000 t", SubjectPrefab, 0f, 1000)
        };

        /// <summary>One slot at run time, including the meshes this run created and finally must destroy.</summary>
        private sealed class Slot
        {
            public (string Label, string Prefab, float Quality, int TargetTriangles) Spec;
            public Transform Root, Subject, Label;
            public Camera Camera;
            public GameObject Model;
            public Bounds Bounds;
            public readonly List<Mesh> Meshes = new(4);

            /// <summary>The ratio actually used: the slot's own, or the one solved for its triangle target.</summary>
            public float QualityUsed;

            public int Vertices, Triangles, Pixels;
            public string ImagePath;
        }

        private const string ScenePath = "Assets/00_Scenes/00_Tools/NpcCreator.unity";
        private const string OutputRelativeDir = "artifacts/civilian-optimiser";
        private const string ReportName = "lineup.txt";
        private const float Spacing = 2.0f;
        private const float FieldOfView = 35f;
        private const float Padding = 1.3f;
        private const int Resolution = 640;

        /// <summary>How far an ABSOLUTE triangle target may land and still count as met. ~10%, as asked for.</summary>
        private const float TargetTolerancePercent = 10f;

        private static readonly Color Background = new(0.05f, 0.20f, 0.05f, 1f);

        public static string Queue() =>
            EditorJobQueue.TryBegin("civilian-lineup", Run, out var error) ? "queued" : "refused: " + error;

        private static EditorJobResult Run()
        {
            var log = new StringBuilder();
            var slots = new List<Slot>(Slots.Length);
            var scene = default(Scene);
            var before = "";
            var priorMode = RenderSettings.ambientMode;
            var priorLight = RenderSettings.ambientLight;
            log.AppendLine("CIVILIAN LINEUP (one camera per step)");
            log.AppendLine("scene=" + ScenePath + " (additive; the active scene is never touched)");
            try
            {
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var open = SceneManager.GetSceneAt(i);
                    if (open.isDirty) return Finish(log, "REFUSED: scene '" + open.name + "' is dirty.");
                    if (open.path == ScenePath) return Finish(log, "REFUSED: the rig scene is already open.");
                }

                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (font == null) return Finish(log, "FAILED: no LegacyRuntime font, so labels would be invisible.");
                scene = OpenOrCreateScene(log);
                // BEFORE the first write to the scene. Described again once the characters are gone; only a
                // difference between the two descriptions makes this run save anything.
                before = DescribeRig(scene);
                RenderSettings.ambientMode = AmbientMode.Flat; // without flat ambient a URP material under two
                RenderSettings.ambientLight = new Color(0.6f, 0.6f, 0.6f); // lights can read as "not drawn"

                var layer = ResolveIsolationLayer(log);
                var rig = FindOrCreate(scene, null, "PreviewRig");
                ConfigureLight(scene, rig, "PreviewKey", new Color(1f, 0.97f, 0.92f), 1.4f, 20f, layer);
                ConfigureLight(scene, rig, "PreviewFill", new Color(0.75f, 0.82f, 1f), 0.45f, 210f, layer);
                log.AppendLine("rig: one camera per slot, 2 lights, every slot object on layer " + layer + "\n");

                for (var i = 0; i < Slots.Length; i++)
                {
                    // Registered BEFORE it is built, so a slot that throws on its way up is still cleaned up by
                    // the finally below instead of leaving a model in a scene that is about to be saved.
                    var slot = new Slot { Spec = Slots[i] };
                    slots.Add(slot);
                    BuildSlot(slot, i, scene, rig, layer, font, log);
                }

                var control = RunControlFrame(slots, log);
                if (control != 0)
                    return Finish(log, "FAILED: the control frame is not empty (" + control +
                        " non-background pixels). Something outside this tool is on layer " + layer +
                        ", so every image would be measured against it.");

                for (var i = 0; i < slots.Count; i++) CaptureSlot(slots[i], i, log);

                // The characters go BEFORE the scene can be written: a decimated slot's mesh is a clone this run
                // made in memory, with no asset behind it, so it cannot survive a save. The finally repeats
                // this, which is why it has to be safe to call twice.
                CleanupSlots(slots);
                var saved = SaveRigIfChanged(scene, before, log);
                return Verdict(slots, saved, log);
            }
            catch (Exception exception)
            {
                log.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                log.AppendLine(exception.StackTrace ?? "(no stack)");
                log.AppendLine("rig scene: NOT saved by a failed run, so a half-built rig cannot land on disk");
                return EditorJobResult.Failure(exception.Message, log.ToString());
            }
            finally
            {
                CleanupSlots(slots); // idempotent; on the success path the models are already gone
                RenderSettings.ambientMode = priorMode;
                RenderSettings.ambientLight = priorLight;
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                WriteReport(log);
            }
        }

        /// <summary>
        ///     Destroys the per-run characters and cloned meshes and leaves the rig as the saved scene should
        ///     read: an ACTIVE label where each character stood, over an INACTIVE, empty holder. Safe to call
        ///     twice, which is what lets the success path free the meshes before the save while the finally
        ///     stays the one guaranteed cleanup.
        /// </summary>
        private static void CleanupSlots(List<Slot> slots)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                if (slots[i].Model != null) Object.DestroyImmediate(slots[i].Model);
                foreach (var mesh in slots[i].Meshes) if (mesh != null) Object.DestroyImmediate(mesh);
                if (slots[i].Subject != null) slots[i].Subject.gameObject.SetActive(false);
                if (slots[i].Label != null) slots[i].Label.gameObject.SetActive(true);
            }
        }

        private static Scene OpenOrCreateScene(StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
            {
                log.AppendLine("rig scene: opened existing");
                return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            }

            EnsureFolder(Path.GetDirectoryName(ScenePath));
            log.AppendLine("rig scene: created new");
            return EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        }

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            EnsureFolder(Path.GetDirectoryName(folder));
            AssetDatabase.CreateFolder(Path.GetDirectoryName(folder), Path.GetFileName(folder));
        }

        private static void ConfigureLight(Scene scene, Transform rig, string name, Color colour, float intensity,
            float yaw, int layer)
        {
            var light = Ensure<Light>(scene, rig, name);
            light.type = LightType.Directional;
            light.color = colour;
            light.intensity = intensity;
            light.cullingMask = 1 << layer;
            light.transform.localRotation = Quaternion.Euler(35f, yaw, 0f);
        }

        /// <summary>Adopts the existing component of that name on the rig, or adds one.</summary>
        private static T Ensure<T>(Scene scene, Transform parent, string name) where T : Component
        {
            var holder = FindOrCreate(scene, parent, name);
            var existing = holder.GetComponent<T>();
            return existing != null ? existing : holder.gameObject.AddComponent<T>();
        }

        /// <summary>
        ///     THE CONTROL. Every slot's model and label off, then one frame, which must be pure background: a
        ///     leftover on the shared layer - or a label left visible - would otherwise be measured as a model.
        ///     The caller fails the run on a non-zero count BEFORE any slot is photographed.
        /// </summary>
        private static int RunControlFrame(List<Slot> slots, StringBuilder log)
        {
            for (var i = 0; i < slots.Count; i++) SetVisible(slots[i], false);
            var pixels = RenderToPng(slots[0].Camera, null, out _);
            log.AppendLine("\ncontrol (every slot deactivated): pixels=" + pixels +
                           (pixels == 0 ? " - clean, the isolated layer really is empty" : " - NOT EMPTY"));
            return pixels;
        }

        /// <summary>Photographs ONE slot, with its neighbours deactivated so only it can be in the frame.</summary>
        private static void CaptureSlot(Slot slot, int index, StringBuilder log)
        {
            SetVisible(slot, true);
            slot.Pixels = RenderToPng(slot.Camera, "lineup-" + index + "-" + Sanitize(slot.Spec.Label), out var path);
            SetVisible(slot, false);
            slot.ImagePath = path;
            log.AppendLine("\nslot " + index + " '" + slot.Spec.Label + "': pixels=" + slot.Pixels + " image=" +
                           (path ?? "NOT WRITTEN"));
            if (path == null) throw new InvalidOperationException("slot " + index + " wrote no image");
            if (slot.Pixels < 500) throw new InvalidOperationException("slot " + index + " drew almost nothing");
        }

        /// <summary>Only ever called on slots that finished building, so nothing here needs a null check.</summary>
        private static void SetVisible(Slot slot, bool visible)
        {
            slot.Subject.gameObject.SetActive(visible);
            slot.Label.gameObject.SetActive(visible);
        }

        /// <summary>
        ///     Renders one frame. With <paramref name="imageName" /> null this is the CONTROL frame and no PNG is
        ///     written - a control that always passes is worthless, so its pixel count is the assertion.
        /// </summary>
        private static int RenderToPng(Camera camera, string imageName, out string imagePath)
        {
            imagePath = null;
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

                var pixels = CountNonBackground(readback);
                if (imageName != null) imagePath = WriteArtifact(imageName + ".png", readback.EncodeToPNG());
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
        ///     Pixels that are not the background: anything else came from something being rendered. The TEST
        ///     itself lives in CivilianScreenPixels, because the distance sheet measures a 1920x1080 frame by the
        ///     same rule - a second copy of it here is how two tools start disagreeing about the same render.
        /// </summary>
        private static int CountNonBackground(Texture2D texture) =>
            CivilianScreenPixels.CountNonBackground(texture.GetPixels32(), (Color32)Background);

        private static EditorJobResult Verdict(List<Slot> slots, bool saved, StringBuilder log)
        {
            log.AppendLine("\n--- lineup ---");
            for (var i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                log.AppendLine(i + " | " + slot.Spec.Label + " | pixels=" + slot.Pixels + " | verts=" +
                               slot.Vertices + " | tris=" + slot.Triangles + " | quality=" + QualityText(slot) +
                               " | " + slot.ImagePath);
                if (slot.Spec.TargetTriangles > 0) log.AppendLine(TargetVerdict(slot));
            }

            log.AppendLine(saved
                ? "rigSceneSaved=" + ScenePath + " (open it to inspect the rig in 3D)"
                : "rigSceneSaved=no (the rig already matched this roster, so nothing was written)");
            return Finish(log, "OK: control clean and one image per slot. Read the PNGs.", success: true);
        }

        private static string QualityText(Slot slot) => slot.QualityUsed > 0f ? slot.QualityUsed.ToString("F4") : "none";

        /// <summary>
        ///     Says plainly whether an ABSOLUTE triangle target was reached. Seam, border and foldover
        ///     preservation can leave a floor above the request, so a miss is reported as a miss - never rounded
        ///     into a success by printing the requested count as though it were the achieved one.
        /// </summary>
        private static string TargetVerdict(Slot slot)
        {
            var target = slot.Spec.TargetTriangles;
            var offPercent = 100f * Mathf.Abs(slot.Triangles - target) / target;
            var measured = " achieved " + slot.Triangles + " t (" + offPercent.ToString("F1") + "% off) at ";
            if (offPercent <= TargetTolerancePercent)
                return "    target=" + target + " t MET:" + measured + "quality " + QualityText(slot);

            return "    target=" + target + " t MISSED:" + measured + "the lowest quality that still simplifies (" +
                   QualityText(slot) + "). Seam/border/foldover preservation refuses the remaining collapses, so " +
                   "this slot is NOT a " + target + "-triangle character.";
        }

        private static Transform FindOrCreate(Scene scene, Transform parent, string name)
        {
            // The RIG scene's roots are searched, never the active scene's: a PreviewRig found in the user's
            // scene would be adopted and written to, and this rig would then be a second, empty one.
            if (parent == null)
            {
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == name) return root.transform;
            }
            else
            {
                for (var i = 0; i < parent.childCount; i++)
                    if (parent.GetChild(i).name == name) return parent.GetChild(i);
            }

            var created = new GameObject(name);
            SceneManager.MoveGameObjectToScene(created, scene);
            if (parent != null) created.transform.SetParent(parent, false);
            return created.transform;
        }

        /// <summary>
        ///     An unused layer index. A layer needs no NAME to work as a culling-mask bit, so this reads the
        ///     project's unnamed layers and writes nothing - the user's layer list is left as it was.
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
                            if (string.IsNullOrEmpty(layers.GetArrayElementAtIndex(i).stringValue)) return i;
                }
            }
            catch (Exception exception)
            {
                log.AppendLine("  note: could not read TagManager layers (" + exception.Message + ")");
            }

            // Nothing free. The control frame is what makes this safe: a contaminated layer fails the run rather
            // than quietly producing a confident image.
            log.AppendLine("  note: no unnamed layer found; falling back to layer 31");
            return 31;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;
            foreach (var child in root.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = layer;
        }

        private static string WriteArtifact(string fileName, byte[] bytes)
        {
            try
            {
                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutputRelativeDir);
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, fileName);
                File.WriteAllBytes(path, bytes);
                return path;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[CivilianLineupTool] could not write " + fileName + ": " + exception.Message);
                return null;
            }
        }

        /// <summary>Safe as a file name and still readable: 'Decimated 0.50' -> 'Decimated-0.50'.</summary>
        private static string Sanitize(string name) => Regex.Replace(name, "[^A-Za-z0-9._]+", "-").Trim('-');

        private static void WriteReport(StringBuilder log) =>
            WriteArtifact(ReportName, new UTF8Encoding(false).GetBytes(log.ToString()));

        private static EditorJobResult Finish(StringBuilder log, string message, bool success = false)
        {
            log.AppendLine("\n" + message);
            return success ? EditorJobResult.Success(log.ToString())
                : EditorJobResult.Failure(message, log.ToString());
        }

        [MenuItem("Zombera/Content/Render Civilian Lineup (one camera per step)", priority = 1105)]
        private static void MenuRender()
        {
            if (Queue() == "queued") return;
            Debug.LogWarning("[CivilianLineupTool] refused; another job is running.");
        }
    }
}
#endif
