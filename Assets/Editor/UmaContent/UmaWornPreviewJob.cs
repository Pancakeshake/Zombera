#if UNITY_EDITOR
// UmaWornPreviewJob.cs
// Queues a job that dresses a UMA avatar with a produced wardrobe recipe and renders it to PNGs, so a garment can be
// judged WORN rather than as a loose prefab.
//
// WHY THIS EXISTS. The two available signals were both insufficient: the item icon renders the raw prefab, which
// proves the mesh is coherent but says nothing about where the skinning puts it, and Verify counts vertices and bones,
// which a garment can pass while sitting in completely the wrong place.
//
// WHY IT WAS REWRITTEN (measured). Two faults made the first version's output misleading:
//   1. camera.Render() draws the ENTIRE scene. The "compare" sheet came back with FOUR bodies for TWO avatars -- the
//      extra pair were leftover preview avatars from earlier probe scripts standing in frame, overlapping the real
//      ones and unlabelled. Everything now renders through a dedicated layer, so no scene object can leak in.
//   2. One landscape frame framed on the UNION of every avatar put each body at roughly a quarter of the panel
//      height, which is what "the bodies are all cramped" described. Each avatar now gets its own panel, framed on
//      its own silhouette and sharing one scale, with its caption drawn into the image.
//
// The software rasteriser used before this was abandoned on purpose: its depth test, facing and flat shading each
// produced a confident picture that was not what Unity draws. This job uses Unity's own camera, materials and lights.
using System;
using System.Collections.Generic;
using System.IO;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>
    ///     Renders a produced wardrobe recipe on a UMA body with the project's own materials, and reports the worn
    ///     bounds against a bare avatar's - the numeric half of "is this garment in the right place at all".
    /// </summary>
    public static partial class UmaWornPreviewJob
    {
        private const int Width = 512;
        private const int Height = 768;

        /// <summary>
        ///     Layer 31 is unnamed in <c>ProjectSettings/TagManager.asset</c> and reserved for these renders.
        ///     <para>
        ///     A camera culling mask is used instead of deactivating scene objects, because deactivating roots is
        ///     exactly what once left this project's UMA generator switched off ("UMA generators must be active
        ///     scene objects"), and a mask cannot leave anything behind if the job dies mid-render.
        ///     </para>
        /// </summary>
        private const int PreviewLayer = 31;

        private const float FieldOfView = 32f;

        /// <summary>
        ///     Padding around the subject. 1.0 would touch the panel edge exactly; the silhouette's widest point is a
        ///     single vertex, so a little air is what makes the body readable rather than clipped.
        /// </summary>
        private const float FramingPadding = 1.09f;

        private static readonly Color Background = new Color(0.11f, 0.11f, 0.13f, 1f);

        private static string ArtifactsRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return Path.Combine(parent != null ? parent.FullName : Application.dataPath, "artifacts");
            }
        }

        /// <summary>
        ///     MCP/console entry point. Queues and returns immediately - the render itself must not run inside
        ///     an MCP call.
        /// </summary>
        public static string Queue(string recipePath, string race = "HumanMale", string stockRecipePath = null)
        {
            var label = Path.GetFileNameWithoutExtension(recipePath);

            if (!EditorJobQueue.TryBegin("uma-worn-preview",
                    () => Run(recipePath, race, label, stockRecipePath), out var error))
            {
                return "refused: " + error;
            }

            return "queued: uma-worn-preview for '" + label + "'. Output: artifacts/uma-export/worn-" + label;
        }

        private static EditorJobResult Run(string recipePath, string race, string label, string stockRecipePath)
        {
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath);
            if (recipe == null)
                return EditorJobResult.Failure("no UMAWardrobeRecipe at " + recipePath);

            var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBase>(
                FindObjectsInactive.Include) as UMAGeneratorBuiltin;
            if (generator == null)
                return EditorJobResult.Failure("no UMAGeneratorBuiltin in the open scene");

            var details = "";

            // SNAPSHOT, THEN SWEEP: a preview must show only the subjects it built. Name prefixes did not catch the
            // leftovers (the generated avatar escapes its temporary root and is named after the recipe), and a stray body
            // in the frame is exactly how an earlier compare sheet came back with four bodies for two avatars.
            var sceneBefore = UmaSceneSweeper.Capture();

            var tempRoot = new GameObject("~UmaWornPreview");
            tempRoot.hideFlags = HideFlags.DontSave;

            var cameraObject = new GameObject("~UmaWornPreviewCamera");
            cameraObject.hideFlags = HideFlags.DontSave;

            var lightObject = new GameObject("~UmaWornPreviewLight");
            lightObject.hideFlags = HideFlags.DontSave;

            try
            {
                var avatars = new List<Built>();

                // Avatars are separated in X because they all default to the origin. The first version framed one
                // shot on both, and the "bare" image came back with the garment draped over it.
                var bare = Build(tempRoot.transform, "Bare", race, null, generator, -1.1f);
                if (bare == null)
                    return EditorJobResult.Failure("bare avatar failed to build");
                avatars.Add(bare);

                var worn = Build(tempRoot.transform, "Worn", race, recipe, generator, 1.1f, BodyVertexCount(bare));
                if (worn == null)
                    return EditorJobResult.Failure("dressed avatar failed to build");
                avatars.Add(worn);

                // THE CONTROL. UMA's own garment through the same path, so "our binding is wrong" can be told apart
                // from "that is what a shirt looks like".
                if (!string.IsNullOrEmpty(stockRecipePath))
                {
                    var stockRecipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(stockRecipePath);
                    if (stockRecipe != null)
                    {
                        var stock = Build(tempRoot.transform, "Stock", race, stockRecipe, generator, 0f);
                        if (stock != null)
                            avatars.Add(stock);
                    }
                }

                // ONE SCALE FOR EVERY PANEL, but each panel centred on its OWN subject. The union of both avatars is
                // 5 m wide because they stand 2.2 m apart, and framing on that is exactly what made the bodies
                // cramped: the separation, not the body, decided the camera distance. Taking the widest SIZE and
                // re-centring it per subject keeps the scale identical without letting the layout dictate the framing.
                var shared = SharedSize(avatars);

                details = "recipe=" + recipePath + "\nrace=" + race +
                          "\nbare bounds center=" + Format(bare.bounds.center) + " size=" + Format(bare.bounds.size) +
                          "\nworn bounds center=" + Format(worn.bounds.center) + " size=" + Format(worn.bounds.size) +
                          "\ngrowth  center=" + Format(worn.bounds.center - bare.bounds.center) +
                          " size=" + Format(worn.bounds.size - bare.bounds.size) +
                          "\nshared frame size=" + Format(shared) + "\n";

                // The bare avatar is also a measuring stick on its own, so it gets a portrait shot before the sheet.
                // FAILED CAPTURES ARE COLLECTED, NOT WRITTEN: a failed render used to be added to `written` as
                // "(no render: ...)", which the details block printed as "wrote (no render: ...)" while the run
                // still returned Success. A failure is not a file, so it goes in its own list and fails the job.
                var written = new List<string>();
                var failures = new List<string>();
                ShowOnly(avatars, bare);
                RenderView(written, failures, FrameFor(bare, shared), cameraObject, lightObject, label, "bare-front", 0f);

                ShowOnly(avatars, worn);
                RenderView(written, failures, FrameFor(worn, shared), cameraObject, lightObject, label, "front", 0f);
                RenderView(written, failures, FrameFor(worn, shared), cameraObject, lightObject, label, "back", 180f);
                RenderView(written, failures, FrameFor(worn, shared), cameraObject, lightObject, label, "side", 90f);

                // CLOSE-UP ON THE SHOULDER. The full-body panels are the wrong instrument for a defect a few
                // centimetres across: at 780 px for 2 m, one pixel is 2.6 mm, so a torn armhole is indistinguishable
                // from a shading crease. This frames a 30 cm box on the right shoulder where the shards are.
                var shoulder = ShoulderFrame(worn);
                RenderView(written, failures, shoulder, cameraObject, lightObject, label, "shoulder", 0f);
                RenderView(written, failures, shoulder, cameraObject, lightObject, label, "shoulder-45", 45f);

                // THE SAME FRAME WITH NO SHIRT. This is the only way to settle what a bright patch on the close-up
                // actually is: if the same skin is in the same place on the bare body then the cloth is not covering it,
                // while if the bare render is plain there then the patch is the garment's own interior surface. Framed on
                // the BARE avatar's own bounds - the two bodies stand 2.2 m apart, so the worn frame renders empty space.
                ShowOnly(avatars, bare);
                RenderView(written, failures, ShoulderFrame(bare), cameraObject, lightObject, label, "shoulder-bare", 45f);

                // ONE RENDER PER RENDERER, so "which mesh is the body" is answered by looking rather than by assuming.
                // An earlier attempt to hide "the body" picked a renderer by vertex count and produced a blank image,
                // because UMA's runtime renderers do not all expose a sharedMesh - so each is shown alone, labelled with
                // its measured vertex count and material.
                ShowOnly(avatars, worn);
                var wornRenderers = worn.root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (var i = 0; i < wornRenderers.Length; i++)
                {
                    if (wornRenderers[i] == null) continue;

                    for (var k = 0; k < wornRenderers.Length; k++)
                        if (wornRenderers[k] != null)
                            wornRenderers[k].enabled = k == i;

                    var target = wornRenderers[i];
                    var vertices = target.sharedMesh != null ? target.sharedMesh.vertexCount : 0;
                    var material = target.sharedMaterial != null ? target.sharedMaterial.name : "(none)";
                    details += "renderer " + i + ": " + vertices + " vert(s), material '" + material + "'\n";
                    RenderView(written, failures, ShoulderFrame(worn), cameraObject, lightObject, label,
                        "mesh-" + i + "-" + vertices, 45f);

                    for (var k = 0; k < wornRenderers.Length; k++)
                        if (wornRenderers[k] != null)
                            wornRenderers[k].enabled = true;
                }

                // The sheet: one large, captioned panel per view, all at the same scale.
                var panels = new List<Panel>
                {
                    new() { subject = bare, yaw = 0f, caption = "BARE FRONT" },
                    new() { subject = worn, yaw = 0f, caption = "WORN FRONT" },
                    new() { subject = worn, yaw = 90f, caption = "WORN LEFT" },
                    new() { subject = worn, yaw = 180f, caption = "WORN BACK" }
                };

                for (var i = 2; i < avatars.Count; i++)
                    panels.Add(new Panel { subject = avatars[i], yaw = 0f, caption = "STOCK FRONT" });

                var title = Path.GetFileNameWithoutExtension(recipePath).Replace('_', ' ').ToUpperInvariant() +
                            "   -   " + race.ToUpperInvariant() + "   -   GAME MATERIALS";
                var sheet = WriteSheet(avatars, panels, shared, cameraObject, lightObject, label, title,
                    out var renderedPanels);
                written.Add(sheet);
                if (renderedPanels < panels.Count)
                    failures.Add("sheet: " + renderedPanels + " of " + panels.Count + " panels");

                // The old name is kept because the runbook and earlier notes point at it. `sheet` is now always a
                // real path, so a partial sheet is copied rather than handed to File.Copy as a description of
                // itself - which surfaced as a FileNotFoundException naming a file that did not exist.
                var comparePath = Path.Combine(ArtifactsRoot, "uma-export", "worn-" + label + "-compare.png");
                File.Copy(sheet, comparePath, true);
                written.Add(comparePath);

                for (var i = 0; i < written.Count; i++)
                    details += "wrote " + written[i] + "\n";
                for (var i = 0; i < failures.Count; i++)
                    details += "FAILED " + failures[i] + "\n";

                return failures.Count == 0
                    ? EditorJobResult.Success(details)
                    : EditorJobResult.Failure(failures.Count + " preview capture(s) failed.", details);
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message, details);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempRoot);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);

                // Anything the avatars left at scene root - UMA reparents the generated character out of tempRoot - goes
                // here, so a preview run is also idempotent on the scene.
                UmaSceneSweeper.SweepNew(sceneBefore);
            }
        }

        private sealed class Built
        {
            public Transform root;
            public Bounds bounds;

            /// <summary>
            ///     The BODY renderer on this avatar, identified by vertex count against the bare avatar - not by name or
            ///     order, because UMA assigns renderers per slot and their order is not guaranteed. Disabling it gives a
            ///     render of the garment alone, which is the exact silhouette needed to count body showing through.
            /// </summary>
            public SkinnedMeshRenderer bodyRenderer;
        }

        private static Built Build(
            Transform parent, string label, string race, UMAWardrobeRecipe recipe,
            UMAGeneratorBuiltin generator, float offsetX, int bodyVertexCountHint = 0)
        {
            var go = new GameObject("Preview_" + label);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(offsetX, 0f, 0f);
            go.AddComponent<Animator>();

            var avatar = go.AddComponent<DynamicCharacterAvatar>();

            // The same three editor-time requirements UmaVerifyStage documents: keep the CPU mesh, stop UMA
            // tearing the result down, and stop it destroying Animators in an editor context.
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;

            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);

            avatar.ChangeRace(race);

            // PASS THE RECIPE OBJECT, NOT ITS NAME - the fix UmaDressedAvatar.cs:86-93 records, applied here too because this
            // file carries its own copy of the builder. SetSlot(slotName, recipeName) resolves by NAME through
            // AvailableRecipes -> FindSlotRecipe (DynamicCharacterAvatar.cs:1855, :1669) and does NOTHING on a miss: the
            // only signal is a Debug.LogWarning behind `if (Debug.isDebugBuild)` (:1856-1864). The object overload takes
            // wardrobeSlot off the asset, cannot go stale, and RETURNS the outcome - so a refusal fails the run instead of
            // returning a sheet of bare bodies whose near-zero `growth size=` reads as a fitted garment.
            if (recipe != null && !avatar.SetSlot(recipe))
                throw new InvalidOperationException(
                    "SetSlot refused recipe '" + recipe.name + "' for wardrobe slot '" + recipe.wardrobeSlot +
                    "' on race '" + race + "' - it cannot be worn, so the preview would show a bare body");

            avatar.BuildCharacter();
            if (avatar.umaData == null)
                return null;

            generator.GenerateSingleUMA(avatar.umaData, true);

            // RENDERS MUST BE DETERMINISTIC. Each avatar carries its own Animator, so two shots taken at different
            // moments are two different poses - which is how the sleeves once looked like they "pointed up while the
            // arms hung down" when the two images were simply mid-idle at different offsets. Forcing the bind pose
            // does NOT work here: the `bindpose[i] = bone.worldToLocal * renderer.localToWorld` relationship does not
            // reconstruct a usable pose for UMA's runtime skeleton, which the generator rebuilds rather than keeping
            // in the imported hierarchy - it collapsed both avatars flat. Disabling the Animator keeps every avatar
            // in the pose the generator left it in, which is at least the SAME pose for all of them.
            var animator = go.GetComponent<Animator>();
            if (animator != null)
                animator.enabled = false;

            var renderers = avatar.umaData.GetRenderers();
            if (renderers == null || renderers.Length == 0)
                return null;

            SetLayerRecursive(go.transform, PreviewLayer);

            var built = new Built { root = go.transform, bounds = WorldBounds(go.transform) };

            // Identify the BODY renderer by vertex count. The hint comes from the BARE avatar, because on a dressed avatar
            // the garment has more vertices than the body - picking "the biggest renderer" there selects the SHIRT, and
            // the first attempt at this rendered an empty silhouette for exactly that reason.
            var bodyVertexCount = bodyVertexCountHint;
            if (bodyVertexCount <= 0)
                for (var i = 0; i < renderers.Length; i++)
                    if (renderers[i] != null && renderers[i].sharedMesh != null &&
                        renderers[i].sharedMesh.vertexCount > bodyVertexCount)
                        bodyVertexCount = renderers[i].sharedMesh.vertexCount;

            built.bodyRenderer = FindRendererWithVertices(renderers, bodyVertexCount);
            return built;
        }

        private static int BodyVertexCount(Built avatar) =>
            avatar?.bodyRenderer != null && avatar.bodyRenderer.sharedMesh != null
                ? avatar.bodyRenderer.sharedMesh.vertexCount
                : 0;

        private static SkinnedMeshRenderer FindRendererWithVertices(
            SkinnedMeshRenderer[] renderers, int vertexCount)
        {
            for (var i = 0; i < renderers.Length; i++)
                if (renderers[i] != null && renderers[i].sharedMesh != null &&
                    renderers[i].sharedMesh.vertexCount == vertexCount)
                    return renderers[i];

            return null;
        }

        private static void SetLayerRecursive(Transform transform, int layer)
        {
            transform.gameObject.layer = layer;
            for (var i = 0; i < transform.childCount; i++)
                SetLayerRecursive(transform.GetChild(i), layer);
        }

        /// <summary>
        ///     World-space bounds of every skinned mesh under <paramref name="root" />.
        ///     <para>
        ///     <c>Renderer.bounds</c> is ALREADY IN WORLD SPACE - it is not a local box. Transforming its corners by
        ///     <c>localToWorld</c> applies the avatar's offset twice, which put the framing centre at x = 2.2 for an
        ///     avatar standing at x = 1.1, so the camera aimed a metre beside the body and three of four panels came
        ///     back empty. The one panel that survived was the side view, because there the error lay along the view
        ///     axis instead of across it - which is exactly the kind of near-miss that reads as "the renderer is
        ///     broken" rather than "the bounds are wrong".
        ///     </para>
        /// </summary>
        private static Bounds WorldBounds(Transform root)
        {
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            var bounds = new Bounds();
            var has = false;

            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || renderer.sharedMesh == null)
                    continue;

                if (!has) { bounds = renderer.bounds; has = true; }
                else bounds.Encapsulate(renderer.bounds);
            }

            return bounds;
        }

        private static Vector3 Corner(Bounds bounds, int index)
        {
            var extents = bounds.extents;
            return new Vector3(
                bounds.center.x + ((index & 1) == 0 ? -extents.x : extents.x),
                bounds.center.y + ((index & 2) == 0 ? -extents.y : extents.y),
                bounds.center.z + ((index & 4) == 0 ? -extents.z : extents.z));
        }

        /// <summary>The largest extent in each axis across every avatar, so one camera distance frames them all equally.</summary>
        private static Vector3 SharedSize(List<Built> avatars)
        {
            var size = Vector3.zero;
            for (var i = 0; i < avatars.Count; i++)
                size = Vector3.Max(size, avatars[i].bounds.size);

            return size == Vector3.zero ? Vector3.one * 2f : size;
        }

        /// <summary>A framing box with the shared SIZE but the subject's own CENTRE.</summary>
        private static Bounds FrameFor(Built subject, Vector3 sharedSize) =>
            new(subject.bounds.center, sharedSize);

        /// <summary>A 30 cm box on the subject's own right shoulder, used for the close-ups.</summary>
        private static Bounds ShoulderFrame(Built subject) =>
            new(subject.bounds.center + new Vector3(
                    subject.bounds.extents.x * 0.55f, subject.bounds.extents.y * 0.55f, 0f),
                Vector3.one * 0.30f);

        private static void ShowOnly(List<Built> avatars, Built subject)
        {
            for (var i = 0; i < avatars.Count; i++)
                avatars[i].root.gameObject.SetActive(avatars[i] == subject);
        }

        /// <summary>
        ///     Places <paramref name="camera" /> so <paramref name="frame" /> fills the panel, measured by projecting the
        ///     box's corners onto the camera's own axes. <paramref name="yaw" /> is the direction from the subject TO
        ///     the camera, so yaw 0 puts the camera on +Z - the side UMA's characters face, which is the FRONT view.
        ///     <para>
        ///     A bounding-SPHERE fit was rejected: for a 2 m tall, 0.6 m wide body in a portrait panel it is limited by
        ///     the narrow horizontal field of view and leaves the body at less than half the panel height - the same
        ///     "cramped" result the union frame produced.
        ///     </para>
        /// </summary>
        private static void PlaceCamera(Camera camera, Bounds frame, float yaw, int width, int height)
        {
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var toCamera = rotation * Vector3.forward;
            var right = rotation * Vector3.right;
            var up = rotation * Vector3.up;

            var centre = frame.center;
            var halfWidth = 0f;
            var halfHeight = 0f;
            var depth = 0f;

            for (var c = 0; c < 8; c++)
            {
                var offset = Corner(frame, c) - centre;
                halfWidth = Mathf.Max(halfWidth, Mathf.Abs(Vector3.Dot(offset, right)));
                halfHeight = Mathf.Max(halfHeight, Mathf.Abs(Vector3.Dot(offset, up)));
                depth = Mathf.Max(depth, Mathf.Abs(Vector3.Dot(offset, toCamera)));
            }

            var halfVertical = FieldOfView * 0.5f * Mathf.Deg2Rad;
            var halfHorizontal = Mathf.Atan(Mathf.Tan(halfVertical) * (width / (float)height));

            var distance = Mathf.Max(halfHeight / Mathf.Tan(halfVertical), halfWidth / Mathf.Tan(halfHorizontal));
            distance = (distance + depth) * FramingPadding;

            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = Mathf.Max(0.02f, distance * 0.01f);
            camera.farClipPlane = distance * 8f;
            camera.transform.rotation = Quaternion.LookRotation(-toCamera, up);
            camera.transform.position = centre + toCamera * distance;
        }

        private static Camera EnsureCamera(GameObject cameraObject)
        {
            var camera = cameraObject.GetComponent<Camera>();
            if (camera != null)
                return camera;

            camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 200f;
            camera.cullingMask = 1 << PreviewLayer;
            camera.allowHDR = false;
            camera.allowMSAA = true;
            return camera;
        }

        /// <summary>
        ///     A key light from the camera's upper left, re-aimed per view. A fixed world-space light leaves the side
        ///     and back panels in shadow, which hides exactly the surface being judged.
        /// </summary>
        private static void PlaceLight(GameObject lightObject, Bounds frame, float yaw, float radius)
        {
            var sun = lightObject.GetComponent<Light>();
            if (sun == null)
            {
                sun = lightObject.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.intensity = 1.15f;
                sun.color = new Color(1f, 0.97f, 0.92f);
            }

            sun.transform.rotation = Quaternion.Euler(28f, yaw - 32f, 0f);
            sun.transform.position = frame.center + sun.transform.forward * -radius * 4f;
        }

        /// <summary>
        ///     Renders one view and returns the path it wrote, or null with <paramref name="message" /> set to why
        ///     nothing was written. It must NOT return a description in place of a path: that is how
        ///     "(no render: ...)" ended up in the written-file list while the job still reported ok.
        /// </summary>
        private static string RenderSingle(
            Bounds frame, GameObject cameraObject, GameObject lightObject,
            string label, string view, float yaw, out string message)
        {
            var camera = EnsureCamera(cameraObject);
            PlaceCamera(camera, frame, yaw, Width, Height);
            PlaceLight(lightObject, frame, yaw, frame.extents.magnitude);

            var pixels = CapturePixels(camera, Width, Height, out message);
            if (pixels == null)
                return null;

            var directory = Path.Combine(ArtifactsRoot, "uma-export");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "worn-" + label + "-" + view + ".png");
            File.WriteAllBytes(path, Encode(pixels, Width, Height));
            return path;
        }

        /// <summary>
        ///     Renders one view into <paramref name="written" />, or records in <paramref name="failures" /> why
        ///     there is no file. The two lists stay separate so a failure can never be printed as `wrote ...`.
        /// </summary>
        private static void RenderView(
            List<string> written, List<string> failures, Bounds frame,
            GameObject cameraObject, GameObject lightObject, string label, string view, float yaw)
        {
            var path = RenderSingle(frame, cameraObject, lightObject, label, view, yaw, out var message);
            if (path != null)
                written.Add(path);
            else
                failures.Add(view + ": " + message);
        }

        private static string Format(Vector3 value) =>
            "(" + value.x.ToString("F3") + ", " + value.y.ToString("F3") + ", " + value.z.ToString("F3") + ")";
    }
}
#endif


