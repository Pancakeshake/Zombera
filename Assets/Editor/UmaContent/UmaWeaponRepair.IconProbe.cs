#if UNITY_EDITOR
// UmaWeaponRepair.IconProbe.cs
// Measurement primitives for icon framing: what a candidate icon source actually contains, and what the
// rig's bounds-driven framing would make of it.
//
// WHY THIS EXISTS, AND WHAT IT FOUND. The icon rig frames the camera as
// orthographicSize = bounds.extents.magnitude * 1.12 / zoom, where the radius is the world-space
// bounding-box DIAGONAL of every child Renderer. On this project's weapon meshes that number does not
// predict the rendered size. Measured, same code path, same zoom of 1:
//
//   source                     radius    lossyScale      rendered content
//   Katana_Wrapper.prefab      1.0176    (1,1,1)         684x412 px  (67% x 40%)   <- correct
//   Glock_Gun.prefab           1.1494    (100,100,100)    92x68  px  ( 9% x  7%)   <- a speck
//   Glock.fbx                  1.1494    (100,100,100)    92x68  px  ( 9% x  7%)
//
// Two sources with near-identical radii differ by a factor of seven on screen, and the guns carry a
// lossyScale of 100 that the sword does not. The conclusion is NOT a formula - it is that these bounds
// cannot be trusted, so the render path MEASURES the result instead of predicting it. See
// UmaWeaponRepair.Framing.cs for that loop; this file supplies the numbers it and the probes report.
//
// NOTHING IS INSTANTIATED INTO THE OPEN SCENE. Every measurement runs in its own temporary ADDITIVE
// scene which is closed again on the way out - SceneManager.CreateScene is play-mode-only in the editor,
// so EditorSceneManager.NewScene is used - and dirtiness is cleared in memory around it, so measuring
// cannot save, dirty or otherwise disturb whatever the user has open. THAT GUARANTEE IS THIS FILE'S: the
// RENDER probes in UmaWeaponRepair.IconProbe.Render.cs go through PrepareIconScene, which opens the icon
// render scene in Single mode whenever a switch is required, and so CAN replace the open scene - a probe
// that renders must report that switch, or it turns a diagnostic into the side effect it exists to expose.

using System;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        /// <summary>
        ///     The icon rig's framing padding. Mirrors the private constant in
        ///     <c>InventoryIconRenderPipelineTool</c> so the probes can predict the orthographic size the rig
        ///     would choose; if those two ever disagree the probe is wrong, not the rig.
        /// </summary>
        private const float FramingPadding = 1.12f;

        /// <summary>The rig's fixed camera pitch, in degrees. Mirrors CameraPitch in the icon tool.</summary>
        private const float CameraPitch = 30f;

        /// <summary>The rig's fixed camera yaw, in degrees. Mirrors CameraYaw in the icon tool.</summary>
        private const float CameraYaw = 35f;

        /// <summary>
        ///     The PROJECTED-fill target used by the diagnostic seed only; the render path targets
        ///     <c>TargetIconFill</c> by measurement. Kept at the same value so the diagnostic and the loop are
        ///     directly comparable.
        /// </summary>
        private const float TargetProjectedFill = 0.72f;

        /// <summary>
        ///     Renderable-bounds report for every icon-source candidate on the worklist: the item's own model
        ///     FBX, the wrapper/model prefab inside the item folder when one exists, and the shared-library
        ///     <c>equippedVisualPrefab</c>. Read-only; opens no scene.
        /// </summary>
        /// <param name="unused">
        ///     Ignored. Present only so <c>reflection-method-call</c> can invoke this method - it always
        ///     passes an explicit parameter list, so a zero-parameter method reports "Method not found".
        /// </param>
        public static string ProbeIconBounds(bool unused = false)
        {
            var builder = new StringBuilder();
            builder.AppendLine("=== icon source renderable bounds ===");
            builder.AppendLine("NOTE these bounds do NOT predict the rendered size on the gun meshes - see " +
                               "UmaWeaponRepair.IconProbe.cs's header for the measurements. Use " +
                               "ProbeMeasuredFraming for what a render actually produces.");
            builder.AppendLine();

            for (var i = 0; i < Worklist.Length; i++)
                AppendBoundsForItem(builder, BuildPlan(Worklist[i]));

            return builder.ToString();
        }

        private static void AppendBoundsForItem(StringBuilder builder, WeaponRepairPlan plan)
        {
            builder.AppendLine(plan.Entry.ItemName + "  (" + plan.Category + ")");

            AppendBoundsLine(builder, "model FBX      ", FindModelAssetPath(plan));

            var modelPrefab = plan.TargetRoot + "/Model/" + plan.Entry.ItemName + "_" + plan.Category + ".prefab";
            if (WeaponRepairAssets.Exists(modelPrefab))
                AppendBoundsLine(builder, "model prefab   ", modelPrefab);

            var wrapper = plan.TargetRoot + "/Wrappers/" + plan.Entry.ItemName + "_Wrapper.prefab";
            if (WeaponRepairAssets.Exists(wrapper))
                AppendBoundsLine(builder, "item wrapper   ", wrapper);

            var item = AssetDatabase.LoadAssetAtPath<Zombera.Inventory.ItemDefinition>(
                plan.TargetItemDefinitionPath);
            if (item != null && item.equippedVisualPrefab != null)
            {
                AppendBoundsLine(builder, "equip prefab   ",
                    AssetDatabase.GetAssetPath(item.equippedVisualPrefab));
            }

            builder.AppendLine();
        }

        /// <summary>The item's own model, wherever the sort put it - the canonical <c>Model/</c> first.</summary>
        private static string FindModelAssetPath(WeaponRepairPlan plan)
        {
            string[] extensions = { ".fbx", ".obj" };
            for (var e = 0; e < extensions.Length; e++)
            {
                var candidate = plan.TargetRoot + "/Model/" + plan.Entry.ItemName + extensions[e];
                if (WeaponRepairAssets.Exists(candidate))
                    return candidate;

                var flat = plan.FlatFolder + "/" + plan.Entry.ItemName + extensions[e];
                if (WeaponRepairAssets.Exists(flat))
                    return flat;
            }

            return null;
        }

        private static void AppendBoundsLine(StringBuilder builder, string label, string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || !WeaponRepairAssets.Exists(assetPath))
            {
                builder.AppendLine("   " + label + " (absent)");
                return;
            }

            builder.AppendLine("   " + label + " " + DescribeBounds(assetPath));
        }

        /// <summary>
        ///     Measures ANY asset path the same way the icon rig does, and reports the numbers its framing
        ///     formula consumes: bounds center/size, the union radius, the orthographic size that implies, and
        ///     the fill that would predict.
        /// </summary>
        /// <param name="assetPath">A prefab or model asset path under <c>Assets/</c>.</param>
        public static string ProbeBounds(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
                return "usage: ProbeBounds(\"Assets/.../Thing.prefab\")";

            if (!WeaponRepairAssets.Exists(assetPath))
                return "NOT FOUND: " + assetPath;

            return assetPath + "\n" + "   " + DescribeBounds(assetPath);
        }

        /// <summary>
        ///     The numbers, formatted once so every caller reports them identically. <c>fill</c> is the
        ///     fraction of the visible frame the longest world axis would occupy if it faced the camera
        ///     squarely - which is why it OVERSTATES the result for anything seen at an angle, and why the
        ///     render path measures instead of using it.
        /// </summary>
        private static string DescribeBounds(string assetPath)
        {
            if (!TryMeasureRenderableBounds(assetPath, out var measurement, out var error))
                return "-> " + error;

            var orthographic = Mathf.Max(0.08f, measurement.Radius) * FramingPadding;

            return "center=" + Format3(measurement.Center) + " size=" + Format3(measurement.Size) +
                   " radius=" + measurement.Radius.ToString("0.0000") +
                   " renderers=" + measurement.RendererCount +
                   " -> orthoSize=" + orthographic.ToString("0.0000") +
                   " predictedFill=" + (measurement.LongestAxis / (2f * orthographic)).ToString("P0") +
                   "  [" + assetPath + "]";
        }

        /// <summary>
        ///     The framing zoom implied by the PROJECTED bounding box. Kept as a DIAGNOSTIC SEED only - it is
        ///     not what the renderer uses, because measured, this predicts 72% fill for Glock while the render
        ///     delivers 18%.
        /// </summary>
        private static float ComputeFramingZoom(GameObject prefab)
        {
            if (prefab == null)
                return IconZoom;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject instance = null;

            try
            {
                instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                if (instance == null)
                    instance = UnityEngine.Object.Instantiate(prefab);

                instance.transform.position = Vector3.zero;

                if (!TryUnionRendererBounds(instance, out var bounds, out _))
                    return IconZoom;

                var extents = ProjectExtents(bounds, CameraBasis());

                var radius = Mathf.Max(0.08f, bounds.extents.magnitude);
                var desiredOrthographicSize = Mathf.Max(extents.x, extents.y) * TargetProjectedFill;
                return Mathf.Clamp(radius * FramingPadding / desiredOrthographicSize, 0.05f, 8f);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaWeaponRepair] framing projection failed for '" + prefab.name + "': " +
                                 DescribeException(exception));
                return IconZoom;
            }
            finally
            {
                if (instance != null)
                    UnityEngine.Object.DestroyImmediate(instance);

                EditorSceneManager.CloseScene(scene, removeScene: true);
            }
        }

        /// <summary>
        ///     The exception AND its inner exceptions as text. A bare <c>exception.Message</c> on a
        ///     <c>TargetInvocationException</c> from a reflected call says only "Exception has been thrown by
        ///     the target of an invocation", which names no actual fault - this is the reporter that makes a
        ///     failure diagnosable.
        /// </summary>
        internal static string DescribeException(Exception exception)
        {
            var builder = new StringBuilder();
            var current = exception;

            for (var depth = 0; current != null && depth < 6; depth++)
            {
                builder.Append(depth == 0 ? string.Empty : " <- ")
                    .Append(current.GetType().Name)
                    .Append(": ")
                    .Append(current.Message);
                current = current.InnerException;
            }

            return builder.ToString();
        }

        /// <summary>The rig's camera basis. Mirrors CameraPitch/CameraYaw in the icon tool.</summary>
        private static (Vector3 Right, Vector3 Up) CameraBasis()
        {
            var forward = (Quaternion.Euler(CameraPitch, CameraYaw, 0f) * Vector3.forward).normalized;
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            return (right, Vector3.Cross(forward, right).normalized);
        }

        /// <summary>Half-extents of the bounding box projected onto the camera's right and up axes.</summary>
        private static Vector2 ProjectExtents(Bounds bounds, (Vector3 Right, Vector3 Up) basis)
        {
            var half = bounds.extents;
            var width = Mathf.Abs(half.x * basis.Right.x) + Mathf.Abs(half.y * basis.Right.y) +
                        Mathf.Abs(half.z * basis.Right.z);
            var height = Mathf.Abs(half.x * basis.Up.x) + Mathf.Abs(half.y * basis.Up.y) +
                         Mathf.Abs(half.z * basis.Up.z);
            return new Vector2(width, height);
        }

        private static string Format3(Vector3 value) =>
            "(" + value.x.ToString("0.###") + ", " + value.y.ToString("0.###") + ", " +
            value.z.ToString("0.###") + ")";

        /// <summary>Everything the rig's framing formula consumes, measured in one pass.</summary>
        private readonly struct BoundsMeasurement
        {
            public readonly Vector3 Center;
            public readonly Vector3 Size;
            public readonly float Radius;
            public readonly int RendererCount;
            public readonly float LongestAxis;

            public BoundsMeasurement(Bounds bounds, int rendererCount)
            {
                Center = bounds.center;
                Size = bounds.size;
                Radius = bounds.extents.magnitude;
                RendererCount = rendererCount;
                // ALL THREE axes. A weapon is normally modelled along Z (the FBX convention) and that is also
                // the axis the icon camera looks down, so an x/y-only maximum dropped the barrel - the longest
                // dimension of exactly the meshes predictedFill exists to explain.
                LongestAxis = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            }
        }

        /// <summary>
        ///     The union bounds of every child Renderer in a prefab or model asset, measured inside an
        ///     isolated temporary scene. Returns false with a reason rather than a misleading zero - a prefab
        ///     with no renderers cannot be framed at all and must not silently report radius 0.
        /// </summary>
        private static bool TryMeasureRenderableBounds(
            string assetPath,
            out BoundsMeasurement measurement,
            out string error)
        {
            measurement = default;
            error = null;

            var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (loaded == null)
            {
                error = "does not load as a GameObject (not a prefab or model root)";
                return false;
            }

            // ADDITIVE and EMPTY, so the user's scene is neither unloaded nor touched, and the temporary
            // scene is discarded on the way out. SceneManager.CreateScene is PLAY-MODE ONLY in the editor.
            SceneDirtiness.ClearAll();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject instance = null;

            try
            {
                SceneManager.SetActiveScene(scene);

                // INSTANTIATED THE SAME WAY THE RIG DOES. PrefabUtility.InstantiatePrefab is what
                // InventoryIconRenderPipelineTool.CapturePrefabIcon uses, and it is the only form that works
                // for a prefab VARIANT and for a bare model alike - PrefabUtility.LoadPrefabContents throws
                // on a model asset with no prefab root.
                instance = PrefabUtility.InstantiatePrefab(loaded) as GameObject;
                if (instance == null)
                    instance = UnityEngine.Object.Instantiate(loaded);

                instance.transform.position = Vector3.zero;

                if (!TryUnionRendererBounds(instance, out var bounds, out var rendererCount))
                {
                    error = "has no child Renderer, so the icon rig has nothing to frame";
                    return false;
                }

                measurement = new BoundsMeasurement(bounds, rendererCount);
                return true;
            }
            catch (Exception exception)
            {
                error = "measurement threw " + DescribeException(exception);
                return false;
            }
            finally
            {
                if (instance != null)
                    UnityEngine.Object.DestroyImmediate(instance);

                // Closing the temporary scene restores the previously active scene, so the editor is left
                // exactly as it was found. Only the dirty flags this probe raised are cleared again.
                EditorSceneManager.CloseScene(scene, removeScene: true);
                SceneDirtiness.ClearAll();
            }
        }

        private static bool TryUnionRendererBounds(GameObject root, out Bounds bounds, out int rendererCount)
        {
            bounds = default;
            rendererCount = 0;

            if (root == null)
                return false;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null)
                    continue;

                if (rendererCount == 0)
                    bounds = renderers[i].bounds;
                else
                    bounds.Encapsulate(renderers[i].bounds);

                rendererCount++;
            }

            return rendererCount > 0;
        }
    }
}
#endif
