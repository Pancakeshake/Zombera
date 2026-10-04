#if UNITY_EDITOR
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
    ///     Queues a job that dresses a UMA avatar with a produced wardrobe recipe and renders it to PNGs, so a
    ///     garment can be judged WORN rather than as a loose prefab.
    ///     <para>
    ///     This exists because the two available signals were both insufficient. The item icon renders the raw
    ///     prefab, which proves the mesh is coherent but says nothing about where the skinning puts it; and
    ///     <c>Verify</c> counts vertices and bones, which a garment can pass while sitting in completely the
    ///     wrong place. The failure this was built to catch - "the item is completely distorted" in game - was
    ///     visible only on a body.
    ///     </para>
    ///     <para>
    ///     It also reports the worn bounds against a BARE avatar's, which is the numeric half of the same
    ///     question: a garment bound in the wrong space does not merely look wrong, it inflates the combined
    ///     bounds. A shirt should widen and deepen the torso by a few centimetres, not by metres.
    ///     </para>
    /// </summary>
    public static class UmaWornPreviewJob
    {
        private const int Width = 512;
        private const int Height = 768;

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
            var tempRoot = new GameObject("~UmaWornPreview");
            tempRoot.hideFlags = HideFlags.DontSave;

            var cameraObject = new GameObject("~UmaWornPreviewCamera");
            cameraObject.hideFlags = HideFlags.DontSave;

            var lightObject = new GameObject("~UmaWornPreviewLight");
            lightObject.hideFlags = HideFlags.DontSave;

            try
            {
                var bare = Build(tempRoot.transform, "Bare", race, null, generator);
                if (bare == null)
                    return EditorJobResult.Failure("bare avatar failed to build");

                // SEPARATE THEM. Both avatars default to the origin, so rendering one framed BOTH and the
                // "bare" shot came back with the garment draped over it and the body poking through - which
                // reads as a poke-through bug that is not there.
                bare.root.localPosition = new Vector3(-1.1f, 0f, 0f);

                var worn = Build(tempRoot.transform, "Worn", race, recipe, generator);
                if (worn == null)
                    return EditorJobResult.Failure("dressed avatar failed to build");

                worn.root.localPosition = new Vector3(1.1f, 0f, 0f);

                // THE CONTROL. UMA's OWN shirt, built the same way, on the same body, in the same frame. If the
                // stock garment shows the same sleeve behaviour then the garment is fine and we are looking at
                // pose; if it does not, the difference is ours and real. Without this there is no way to tell
                // "our binding is wrong" from "this is what a shirt looks like mid-animation".
                Built stock = null;
                if (!string.IsNullOrEmpty(stockRecipePath))
                {
                    var stockRecipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(stockRecipePath);
                    if (stockRecipe != null)
                    {
                        stock = Build(tempRoot.transform, "Stock", race, stockRecipe, generator);
                        if (stock != null)
                            stock.root.localPosition = new Vector3(0f, 0f, 1.6f);
                    }
                }

                details = "recipe=" + recipePath + "\nrace=" + race +
                          "\nbare bounds center=" + Format(bare.center) + " size=" + Format(bare.size) +
                          "\nworn bounds center=" + Format(worn.center) + " size=" + Format(worn.size) +
                          "\ngrowth  center=" + Format(worn.center - bare.center) +
                          " size=" + Format(worn.size - bare.size) + "\n";

                // UMA avatars face +Z, so a camera on the +Z side is the FRONT. The first version used -Z and
                // every "front" render was actually the character's back.
                var written = new System.Collections.Generic.List<string>();
                written.Add(Render(bare.root, cameraObject, lightObject, label, "bare-front", new Vector3(0f, 0.30f, 1f)));

                // The bare avatar is only a measuring stick; hide it so the garment renders alone.
                bare.root.gameObject.SetActive(false);

                written.Add(Render(worn.root, cameraObject, lightObject, label, "front", new Vector3(0f, 0.30f, 1f)));
                written.Add(Render(worn.root, cameraObject, lightObject, label, "back", new Vector3(0f, 0.30f, -1f)));
                written.Add(Render(worn.root, cameraObject, lightObject, label, "side", new Vector3(1f, 0.25f, 0.35f)));

                // EVERYTHING IN ONE FRAME, including UMA's own shirt. Each avatar carries its own Animator, so
                // separate renders are separate poses and comparing them is meaningless -- which is exactly how
                // the sleeves first looked like they "pointed up while the arms hung down".
                bare.root.gameObject.SetActive(true);
                if (stock != null)
                    written.Add(RenderAll(tempRoot.transform, cameraObject, lightObject, label, "control"));
                else
                    written.Add(RenderAll(tempRoot.transform, cameraObject, lightObject, label, "compare"));

                for (var i = 0; i < written.Count; i++)
                    details += "wrote " + written[i] + "\n";

                return EditorJobResult.Success(details);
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
            }
        }

        private sealed class Built
        {
            public Transform root;
            public Vector3 center;
            public Vector3 size;
        }

        private static Built Build(
            Transform parent, string label, string race, UMAWardrobeRecipe recipe, UMAGeneratorBuiltin generator)
        {
            var go = new GameObject("Preview_" + label);
            go.transform.SetParent(parent, false);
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

            if (recipe != null)
                avatar.SetSlot(recipe.wardrobeSlot, recipe.name);

            avatar.BuildCharacter();
            if (avatar.umaData == null)
                return null;

            generator.GenerateSingleUMA(avatar.umaData, true);

            // RENDERS MUST BE DETERMINISTIC. Each avatar carries its own Animator, so a bare render and a worn
            // render taken at different moments are two different poses -- which is how the sleeves first
            // looked like they "pointed up while the arms hung down" when the two shots were simply at
            // different points in an idle clip, and how two avatars in one frame still disagreed.
            var animator = go.GetComponent<Animator>();
            if (animator != null)
                animator.enabled = false;

            // NOTE: a RestPose() helper used to be called here to make the renders deterministic. It COLLAPSED
            // both avatars -- the `bindpose[i] = bone.worldToLocal * renderer.localToWorld` relationship does
            // not reconstruct a usable pose for UMA's runtime skeleton, which is rebuilt by the generator
            // rather than kept in the imported hierarchy. The method is left in place, unused, as the record of
            // that. Determinism is instead approached with the STOCK CONTROL avatar: UMA's own garment built
            // through the same path in the same frame, so "our binding is wrong" can be told apart from "that
            // is what a shirt looks like mid-animation".

            var renderers = avatar.umaData.GetRenderers();
            if (renderers == null || renderers.Length == 0)
                return null;

            var has = false;
            var bounds = new Bounds();
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || renderer.sharedMesh == null)
                    continue;

                // bounds is in the renderer's LOCAL space; transform its 8 corners to get a world box, because
                // the avatar carries a rotation and a scale that a naive centre+size transform would ignore.
                var local = renderer.bounds;
                for (var c = 0; c < 8; c++)
                {
                    var corner = new Vector3(
                        local.center.x + ((c & 1) == 0 ? -local.extents.x : local.extents.x),
                        local.center.y + ((c & 2) == 0 ? -local.extents.y : local.extents.y),
                        local.center.z + ((c & 4) == 0 ? -local.extents.z : local.extents.z));
                    var world = renderer.transform.TransformPoint(corner);
                    if (!has) { bounds = new Bounds(world, Vector3.zero); has = true; }
                    else bounds.Encapsulate(world);
                }
            }

            return new Built { root = go.transform, center = bounds.center, size = bounds.size };
        }

        private static string Render(
            Transform subject, GameObject cameraObject, GameObject lightObject,
            string label, string view, Vector3 direction)
        {
            var renderer = subject.GetComponentInChildren<SkinnedMeshRenderer>();
            if (renderer == null)
                return "(no renderer to frame)";
            return RenderBounds(renderer.bounds, cameraObject, lightObject, label, view, direction);
        }

        /// <summary>Renders every avatar under <paramref name="group"/> in ONE frame, so the poses are shared.</summary>
        private static string RenderAll(
            Transform group, GameObject cameraObject, GameObject lightObject, string label, string view)
        {
            var renderers = group.GetComponentsInChildren<SkinnedMeshRenderer>();
            if (renderers == null || renderers.Length == 0)
                return "(no renderers to frame)";

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            // Landscape and further back: the group is WIDER than it is tall, so the portrait frame used for a
            // single avatar crops the outer ones.
            return RenderBounds(bounds, cameraObject, lightObject, label, view, new Vector3(0f, 0.30f, 1f),
                3.1f, 1536, 768);
        }

        private static string RenderBounds(
            Bounds bounds, GameObject cameraObject, GameObject lightObject,
            string label, string view, Vector3 direction,
            float distanceFactor = 3.1f, int width = Width, int height = Height)
        {
            var radius = Mathf.Max(bounds.extents.magnitude, 0.25f);

            var camera = cameraObject.GetComponent<Camera>();
            if (camera == null)
            {
                camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.13f, 0.13f, 0.15f, 1f);
                camera.fieldOfView = 32f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 200f;
            }

            var offset = direction.normalized * (radius * distanceFactor);
            cameraObject.transform.position = bounds.center + offset;
            cameraObject.transform.LookAt(bounds.center);

            var sun = lightObject.GetComponent<Light>();
            if (sun == null)
            {
                sun = lightObject.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.intensity = 1.15f;
                sun.color = new Color(1f, 0.97f, 0.92f);
            }

            lightObject.transform.position = bounds.center + new Vector3(-1.2f, 2f, -1.6f) * radius;
            lightObject.transform.LookAt(bounds.center);

            var previous = RenderTexture.active;
            var renderTarget = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);

            try
            {
                camera.targetTexture = renderTarget;
                camera.Render();

                RenderTexture.active = renderTarget;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();

                var directory = Path.Combine(ArtifactsRoot, "uma-export");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "worn-" + label + "-" + view + ".png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return path;
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(renderTarget);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static string Format(Vector3 value) =>
            "(" + value.x.ToString("F3") + ", " + value.y.ToString("F3") + ", " + value.z.ToString("F3") + ")";

        /// <summary>
        ///     Forces the skeleton onto its bind pose.
        ///     <para>
        ///     Unity defines <c>bindpose[i] = bones[i].worldToLocalMatrix * renderer.localToWorldMatrix</c>, so
        ///     at rest <c>bones[i].localToWorldMatrix = renderer.localToWorldMatrix * bindpose[i].inverse</c>.
        ///     Every target world matrix is computed FIRST and only then written, parent before child, so
        ///     setting one bone cannot corrupt the value another one still needs.
        ///     </para>
        /// </summary>
        private static void RestPose(Transform root)
        {
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>();
            for (var r = 0; r < renderers.Length; r++)
            {
                var skin = renderers[r];
                var mesh = skin.sharedMesh;
                if (mesh == null) continue;

                var bones = skin.bones;
                var bindposes = mesh.bindposes;
                if (bones == null || bindposes == null || bones.Length != bindposes.Length) continue;

                var meshToWorld = skin.transform.localToWorldMatrix;
                var target = new Dictionary<Transform, Matrix4x4>();
                for (var i = 0; i < bones.Length; i++)
                    if (bones[i] != null)
                        target[bones[i]] = meshToWorld * bindposes[i].inverse;

                var ordered = new List<Transform>(target.Keys);
                ordered.Sort((a, b) => Depth(a).CompareTo(Depth(b)));

                for (var i = 0; i < ordered.Count; i++)
                {
                    var bone = ordered[i];
                    var parent = bone.parent;
                    if (parent != null && target.TryGetValue(parent, out var parentWorld))
                    {
                        var local = parentWorld.inverse * target[bone];
                        bone.localPosition = local.GetColumn(3);
                        bone.localRotation = local.rotation;
                        bone.localScale = Vector3.one;
                    }
                    else
                    {
                        // A bone whose parent is outside the bone list (the avatar root, usually): go straight
                        // to world space, which is what the bind pose actually specifies.
                        bone.position = target[bone].GetColumn(3);
                        bone.rotation = target[bone].rotation;
                        bone.localScale = Vector3.one;
                    }
                }
            }
        }

        private static int Depth(Transform transform)
        {
            var depth = 0;
            var current = transform;
            while (current.parent != null)
            {
                depth++;
                current = current.parent;
            }
            return depth;
        }
    }
}
#endif
