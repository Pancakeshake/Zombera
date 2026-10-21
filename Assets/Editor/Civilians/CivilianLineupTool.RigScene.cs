#if UNITY_EDITOR
// CivilianLineupTool.RigScene.cs
// WHEN THE RIG SCENE GETS WRITTEN. Saved IF AND ONLY IF this run changed it; otherwise nothing is written.
//
// WHY THE OLD POLICY WAS WRONG HERE. "Save only on the run that creates the scene" is the right policy for a
// one-shot rig, but NpcCreator.unity is shared and CivilianRenderCheck creates it, so this tool ALWAYS took
// the open-existing path. Its per-slot cameras and labels were rebuilt every run and never persisted, which
// contradicted the tool's own header. Measured before this file existed: the scene on disk held
// PreviewRig/PreviewCamera/PreviewKey/PreviewFill/Subject and not one Slot_* root.
//
// WHY A DESCRIPTION AND NOT Scene.isDirty. isDirty is STICKY: this tool creates and destroys a character per
// slot, and it sets the ambient light then puts it back, so a second, identical run would still report dirty
// and rewrite the file forever - "save when dirty" is not "save when changed". Comparing a description taken
// BEFORE the first write with the same description taken AFTER the characters are destroyed tests the thing
// that actually matters: would the file on disk come out different? That comparison is idempotent by
// construction, which is the property a re-run depends on.
//
// WHAT THE DESCRIPTION COVERS: every root of the rig scene, depth first with children and roots sorted by name
// (so re-serialisation order cannot masquerade as a change), each with its active flag and layer, its local
// transform, and the values of the components this tool configures - Light, Camera, TextMesh, MeshRenderer.
// Floats are formatted to 0.1 mm, so string equality is a tolerance equality and no epsilon bookkeeping is
// needed at the call sites.
//
// IT WRITES ONE FILE AND NOTHING ELSE. The rig scene is opened ADDITIVE and only ever closed here; the active
// scene is never saved, dirtied, opened or closed by anything in this file. Nothing is written when the scene
// is unchanged, and a run that fails before the save writes no scene at all.
//
// WHY A FAILED RUN DOES NOT SAVE. A description difference is only known to be a COMPLETE rig on the success
// path; a run that threw halfway has a partial one, and writing a partial rig over a good one is worse than
// writing nothing. So the save is the last thing the success path does.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    public static partial class CivilianLineupTool
    {
        /// <summary>0.1 mm. Coarse enough to absorb float round-tripping, fine enough to catch a moved camera.</summary>
        private const string NumberFormat = "F4";

        /// <summary>
        ///     Writes the rig scene only if this run changed it. Returns true when the scene was written.
        /// </summary>
        private static bool SaveRigIfChanged(Scene scene, string before, StringBuilder log)
        {
            var after = DescribeRig(scene);
            if (string.Equals(before, after, StringComparison.Ordinal))
            {
                log.AppendLine("rig scene: unchanged, not saved");
                return false;
            }

            var saved = EditorSceneManager.SaveScene(scene, ScenePath);
            log.AppendLine("rig scene: changed (" + DescribeDifference(before, after) + "), saved=" + saved +
                           " -> " + ScenePath);
            log.AppendLine("  the saved scene holds the RIG (a camera and an active label per slot) and NO " +
                           "characters: every instance is per-run, and a decimated one's mesh exists only in " +
                           "memory.");
            return saved;
        }

        /// <summary>
        ///     A description of everything a save would serialise. Two equal descriptions mean the file would not
        ///     change, so nothing is written - see the header for why this is not a dirty flag.
        /// </summary>
        private static string DescribeRig(Scene scene)
        {
            var builder = new StringBuilder(4096);
            var roots = SortedRoots(scene);
            for (var i = 0; i < roots.Count; i++) DescribeTransform(builder, roots[i].transform);
            return builder.ToString();
        }

        /// <summary>Root order is a serialisation detail, not a change, so it is normalised away.</summary>
        private static List<GameObject> SortedRoots(Scene scene)
        {
            var roots = new List<GameObject>(scene.rootCount);
            scene.GetRootGameObjects(roots);
            roots.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
            return roots;
        }

        /// <summary>Child order is a serialisation detail too, which is why this sorts rather than inherits.</summary>
        private static List<Transform> SortedChildren(Transform parent)
        {
            var children = new List<Transform>(parent.childCount);
            for (var i = 0; i < parent.childCount; i++) children.Add(parent.GetChild(i));
            children.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
            return children;
        }

        /// <summary>One transform, its components, then its children - depth first, one line per thing.</summary>
        private static void DescribeTransform(StringBuilder builder, Transform transform)
        {
            builder.Append(transform.name).Append('|')
                .Append(transform.gameObject.activeSelf ? '1' : '0').Append('|')
                .Append(transform.gameObject.layer).Append('|')
                .Append(VectorText(transform.localPosition)).Append('|')
                .Append(QuaternionText(transform.localRotation)).Append('|')
                .Append(VectorText(transform.localScale)).AppendLine();

            var components = transform.GetComponents<Component>();
            for (var i = 0; i < components.Length; i++) DescribeComponent(builder, components[i]);

            var children = SortedChildren(transform);
            for (var i = 0; i < children.Count; i++) DescribeTransform(builder, children[i]);
        }

        /// <summary>
        ///     Only the components this tool CONFIGURES carry values worth comparing. A generic "name the type"
        ///     fallback keeps a component appearing or vanishing visible without inventing a comparison for it.
        /// </summary>
        private static void DescribeComponent(StringBuilder builder, Component component)
        {
            switch (component)
            {
                case null:
                    builder.AppendLine("  missing-script");
                    return;
                case Transform:
                    return; // already described
                case Light light:
                    builder.AppendLine("  Light|" + light.type + "|" + ColourText(light.color) + "|" +
                                       light.intensity.ToString(NumberFormat) + "|" + light.cullingMask);
                    return;
                case Camera camera:
                    builder.AppendLine("  Camera|" + camera.clearFlags + "|" + ColourText(camera.backgroundColor) +
                                       "|" + camera.fieldOfView.ToString(NumberFormat) + "|" +
                                       camera.nearClipPlane.ToString(NumberFormat) + "|" +
                                       camera.farClipPlane.ToString(NumberFormat) + "|" + camera.cullingMask + "|" +
                                       camera.enabled);
                    return;
                case TextMesh text:
                    builder.AppendLine("  TextMesh|" + Escaped(text.text) + "|" + text.fontSize + "|" +
                                       text.characterSize.ToString(NumberFormat) + "|" + ColourText(text.color) +
                                       "|" + text.anchor + "|" + text.alignment + "|" + Named(text.font));
                    return;
                case MeshRenderer mesh:
                    // The font material, in practice: a label whose material changed is a change.
                    builder.AppendLine("  MeshRenderer|" + Named(mesh.sharedMaterial));
                    return;
                default:
                    builder.AppendLine("  " + component.GetType().Name);
                    return;
            }
        }

        /// <summary>Newlines would split one component across two description lines; escape them instead.</summary>
        private static string Escaped(string text) => text == null ? "none" : text.Replace("\n", "\\n");

        private static string Named(UnityEngine.Object asset) => asset != null ? asset.name : "none";

        /// <summary>Where two descriptions first disagree, for the log. A full diff would be worth less.</summary>
        private static string DescribeDifference(string before, string after)
        {
            var shared = Mathf.Min(before.Length, after.Length);
            var index = 0;
            while (index < shared && before[index] == after[index]) index++;
            return "first difference at character " + index + " of " + before.Length + " -> " + after.Length;
        }

        private static string VectorText(Vector3 value) =>
            value.x.ToString(NumberFormat) + "," + value.y.ToString(NumberFormat) + "," + value.z.ToString(NumberFormat);

        private static string QuaternionText(Quaternion value) =>
            value.x.ToString(NumberFormat) + "," + value.y.ToString(NumberFormat) + "," +
            value.z.ToString(NumberFormat) + "," + value.w.ToString(NumberFormat);

        private static string ColourText(Color value) =>
            value.r.ToString(NumberFormat) + "," + value.g.ToString(NumberFormat) + "," +
            value.b.ToString(NumberFormat) + "," + value.a.ToString(NumberFormat);
    }
}
#endif
