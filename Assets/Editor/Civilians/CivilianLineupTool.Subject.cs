#if UNITY_EDITOR
// CivilianLineupTool.Subject.cs
// THE SUBJECT OF ONE SLOT: build it, simplify it, measure it, label it, and frame that slot's own camera on
// both the model and its label. BuildSlot is the entry point; CivilianLineupTool.Run calls it once per slot.
//
// WHY IT IS A SEPARATE FILE. The comments below are the expensive part - the measured label block height, the
// 180-degree rotation that stops the step name rendering MIRRORED, and the label-inside-the-frame assertion -
// and with them in one file CivilianLineupTool.cs was 594 lines against AGENTS.md section 2's 500. The values
// are split out, not the reasons. Same namespace, same partial class.
//
// NOTHING HERE TOUCHES A PREFAB ASSET. The simplification clones the mesh, simplifies the CLONE, and hands the
// clone and the result back to the caller's Slot so the finally in Run destroys them.

using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    public static partial class CivilianLineupTool
    {
        private const int LabelFontSize = 48;
        private const float LabelHeadroom = 0.15f;
        private const float LabelBlockFraction = 0.22f;

        /// <summary>
        ///     MEASURED, not chosen: text block height / (characterSize * fontSize), from the five pairs in
        ///     finding 2 of CivilianLineupTool.cs. A large fontSize with a small characterSize is what keeps a
        ///     dynamic font crisp at this world size.
        /// </summary>
        private const float BlockHeightPerUnit = 0.2271f;

        private static readonly Color LabelColour = new(1f, 0.95f, 0.6f, 1f);

        /// <summary>
        ///     Builds one slot: named root, holder, label, its own camera, the model, and the framing. Throws on
        ///     anything that would make its image a lie - a slot that cannot be rendered honestly is not a slot
        ///     with a caveat, it is a failed run.
        /// </summary>
        private static void BuildSlot(Slot slot, int index, Scene scene, Transform rig, int layer, Font font,
            StringBuilder log)
        {
            var x = (index - (Slots.Length - 1) * 0.5f) * Spacing;

            // The rig objects are built BEFORE the prefab is loaded, so a slot whose prefab is missing still
            // leaves a camera and a label in the right place, beside its neighbours.
            slot.Root = FindOrCreate(scene, rig, "Slot_" + index + "_" + Sanitize(slot.Spec.Label));
            slot.Root.localPosition = new Vector3(x, 0f, 0f);
            slot.Subject = FindOrCreate(scene, slot.Root, "Subject");
            slot.Label = FindOrCreate(scene, slot.Root, "Label");
            slot.Camera = Ensure<Camera>(scene, slot.Root, "Camera");
            ConfigureCamera(slot.Camera, layer);
            // AFTER the camera exists, so its holder is on the isolated layer too - a camera left on layer 0
            // takes its culling mask from layer 0 and photographs the user's scene.
            SetLayerRecursively(slot.Root.gameObject, layer);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(slot.Spec.Prefab);
            if (prefab == null) throw new InvalidOperationException("prefab not found: " + slot.Spec.Prefab);
            InstantiateModel(slot, prefab, scene, layer, log);
            MeasureBounds(slot);
            BuildLabelAndFrame(slot, font, log);
            log.AppendLine("slot " + index + " '" + slot.Spec.Label + "' x=" + x + " verts=" + slot.Vertices +
                           " tris=" + slot.Triangles + " baked height=" + slot.Bounds.size.y.ToString("F3") + "m");
        }

        private static void InstantiateModel(Slot slot, GameObject prefab, Scene scene, int layer, StringBuilder log)
        {
            for (var i = slot.Subject.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(slot.Subject.GetChild(i).gameObject);

            var model = Object.Instantiate(prefab);
            model.name = prefab.name + "_slot";
            SceneManager.MoveGameObjectToScene(model, scene);
            model.transform.SetParent(slot.Subject, false);
            // SetParent(..., false) keeps the prefab root's OWN position and rotation, and the next prefab's may
            // not be identity: a model 1 m off its slot, or facing away from its camera, is a model in somebody
            // else's frame.
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            SetLayerRecursively(model, layer);
            slot.Model = model;

            var renderers = model.GetComponentsInChildren<Renderer>(true);
            Reduce(slot, renderers, log);
            for (var i = 0; i < renderers.Length; i++)
            {
                var mesh = MeshOf(renderers[i]);
                if (mesh == null) continue;
                slot.Vertices += mesh.vertexCount;
                slot.Triangles += CivilianTierSimplifier.Triangles(mesh);
            }
        }

        /// <summary>
        ///     Applies the slot's reduction. A slot names EITHER an absolute triangle target OR a quality
        ///     ratio - never both - and naming neither renders the complete mesh untouched.
        /// </summary>
        private static void Reduce(Slot slot, Renderer[] renderers, StringBuilder log)
        {
            if (slot.Spec.TargetTriangles > 0) ReduceToTriangles(slot, renderers, log);
            else if (slot.Spec.Quality > 0f) ReduceByQuality(slot, renderers, log);
        }

        /// <summary>
        ///     Replaces every mesh in the instance with a simplified CLONE. The prefab's mesh is shared with
        ///     every other user of that prefab, so it is never simplified in place.
        /// </summary>
        private static void ReduceByQuality(Slot slot, Renderer[] renderers, StringBuilder log)
        {
            for (var i = 0; i < renderers.Length; i++)
            {
                var original = MeshOf(renderers[i]);
                var clone = CloneForSimplification(slot, renderers[i], original);
                var result = CivilianTierSimplifier.Simplify(clone, slot.Spec.Quality, log);
                if (result == null) throw new InvalidOperationException("simplification returned no mesh");
                slot.QualityUsed = slot.Spec.Quality;
                log.AppendLine("  simplify quality=" + slot.Spec.Quality + " on '" + renderers[i].name + "' tris " +
                               CivilianTierSimplifier.Triangles(original) + " -> " +
                               CivilianTierSimplifier.Triangles(result));
                Adopt(slot, renderers[i], result);
            }
        }

        /// <summary>
        ///     Reduces to an ABSOLUTE triangle count by solving for the ratio, and records the ratio it took so
        ///     the report can show what the count actually cost. The label is built from slot.Triangles, which
        ///     is measured off the mesh the renderer was given - the achieved count, never the request.
        /// </summary>
        private static void ReduceToTriangles(Slot slot, Renderer[] renderers, StringBuilder log)
        {
            for (var i = 0; i < renderers.Length; i++)
            {
                var original = MeshOf(renderers[i]);
                var clone = CloneForSimplification(slot, renderers[i], original);
                var solved = CivilianTierSimplifier.SimplifyToTriangles(clone, slot.Spec.TargetTriangles, log);
                if (!solved.HasMesh) throw new InvalidOperationException("target simplification returned no mesh");
                slot.QualityUsed = solved.Quality;
                log.AppendLine("  simplify target=" + slot.Spec.TargetTriangles + " t on '" + renderers[i].name +
                               "' tris " + CivilianTierSimplifier.Triangles(original) + " -> " + solved.Triangles +
                               " at solved quality " + solved.Quality.ToString("F4"));
                Adopt(slot, renderers[i], solved.Mesh);
            }
        }

        /// <summary>A readable CLONE of the renderer's mesh, registered so the run's cleanup destroys it.</summary>
        private static Mesh CloneForSimplification(Slot slot, Renderer renderer, Mesh original)
        {
            if (original == null || !original.isReadable)
                throw new InvalidOperationException("mesh of '" + renderer.name + "' is not readable");

            var clone = Object.Instantiate(original);
            clone.name = original.name + "_clone";
            slot.Meshes.Add(clone); // registered before Simplify, which can return null
            return clone;
        }

        /// <summary>Hands a simplified mesh to the renderer, registered for destruction first.</summary>
        private static void Adopt(Slot slot, Renderer renderer, Mesh mesh)
        {
            slot.Meshes.Add(mesh);
            // MeshOf returned a mesh, so this renderer is either skinned or has a MeshFilter.
            if (renderer is SkinnedMeshRenderer skinned) skinned.sharedMesh = mesh;
            else renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        /// <summary>
        ///     Sets the box the camera and the label are placed against. The measurement is BAKED, not
        ///     renderer.bounds - see finding 1 in CivilianLineupTool.cs and CivilianPreviewBounds.cs, which both
        ///     tools share so this one cannot drift back.
        /// </summary>
        private static void MeasureBounds(Slot slot)
        {
            if (!CivilianPreviewBounds.TryMeasure(slot.Model, out var bounds))
                throw new InvalidOperationException("model draws nothing, so there is no box to frame");
            if (bounds.size.y < 0.2f || bounds.size.y > 8f)
                throw new InvalidOperationException("baked bounds are not a character (height " + bounds.size.y + "m)");
            slot.Bounds = bounds;
        }

        /// <summary>
        ///     Names the step above the character's head - at bounds.max.y + 0.15, written in world space, the
        ///     slot root carrying no rotation or scale - then frames this slot's own camera on model AND label,
        ///     and asserts the text really landed inside that frame.
        /// </summary>
        private static void BuildLabelAndFrame(Slot slot, Font font, StringBuilder log)
        {
            var text = slot.Label.GetComponent<TextMesh>();
            if (text == null) text = slot.Label.gameObject.AddComponent<TextMesh>();
            var renderer = slot.Label.GetComponent<MeshRenderer>();
            if (renderer == null) throw new InvalidOperationException("label has no MeshRenderer");

            text.font = font;
            text.anchor = TextAnchor.LowerCenter;
            text.alignment = TextAlignment.Center;
            text.fontSize = LabelFontSize;
            text.color = LabelColour;
            text.text = slot.Spec.Label + "\n" + slot.Vertices + " v / " + slot.Triangles + " t";
            renderer.sharedMaterial = font.material; // no font material means a TextMesh draws nothing under URP
            // TextMesh glyphs are authored readable from -Z, and this slot's camera sits at +Z to see the
            // character's face, so without this the step name renders MIRRORED. Measured, not assumed:
            // AgentScripts/ProbeTextMesh.cs renders the same label correctly from -Z.
            slot.Label.localRotation = Quaternion.Euler(0f, 180f, 0f);
            text.characterSize = Mathf.Clamp(slot.Bounds.size.y * LabelBlockFraction, 0.15f, 0.8f) /
                                 (LabelFontSize * BlockHeightPerUnit);
            slot.Label.position = new Vector3(slot.Bounds.center.x, slot.Bounds.max.y + LabelHeadroom,
                slot.Bounds.center.z);

            // The frame encloses the LABEL as well as the model. Framing the model alone leaves the text outside
            // a 1.3-padding frame, which is the one thing the label must not do.
            var framed = slot.Bounds;
            framed.Encapsulate(renderer.bounds);
            var distance = Mathf.Clamp(
                framed.extents.magnitude / Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad) * Padding, 0.5f, 120f);
            // +Z is the character's front: the reference rig's "front(+Z)" render is the one facing the camera.
            slot.Camera.transform.position = framed.center + Vector3.forward * distance;
            slot.Camera.transform.LookAt(framed.center);

            var anchor = slot.Camera.WorldToViewportPoint(slot.Label.position);
            var top = slot.Camera.WorldToViewportPoint(slot.Label.position + Vector3.up * renderer.bounds.size.y);
            log.AppendLine("  label '" + slot.Spec.Label + "' block=" + renderer.bounds.size.y.ToString("F3") +
                           "m characterSize=" + text.characterSize.ToString("F4") + " viewport y " +
                           anchor.y.ToString("F2") + ".." + top.y.ToString("F2") + " of 0..1");
            if (anchor.y < 0f || top.y > 1f) throw new InvalidOperationException("the label is outside the frame");
        }

        private static void ConfigureCamera(Camera camera, int layer)
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 200f;
            camera.cullingMask = 1 << layer;
            camera.enabled = false; // saved disabled as the reference rig is; Camera.Render() still draws it
        }

        private static Mesh MeshOf(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            var filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }
    }
}
#endif
