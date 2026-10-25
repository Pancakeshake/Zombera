#if UNITY_EDITOR
// UmaWeaponRepair.IconProbe.Render.cs
// The probes that RENDER: they turn "what do the bounds say" into "what does the camera actually produce".
//
// Every probe here writes its PNGs to artifacts/icon-probe at the PROJECT ROOT - outside Assets/, so a
// measurement can never overwrite an icon. The capture tool insists on an Assets/-prefixed output path,
// which the "Assets/../artifacts/icon-probe" prefix satisfies while resolving outside the asset database.
//
// These are diagnostics. The production path (UmaWeaponRepair.Framing.cs) uses the same measurement
// primitive but writes the finished icon exactly once, to its real location.

using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        private const string NotAGameObject = "NOT A GAMEOBJECT: ";

        /// <summary>
        ///     Renders the icon source at several zoom multipliers into the scratch folder and reports each
        ///     file, so the framing response can be measured instead of predicted.
        /// </summary>
        /// <param name="assetPath">The prefab or model to render.</param>
        public static string ProbeRenderAtZooms(string assetPath)
        {
            if (!TryLoadRenderable(assetPath, out var prefab, out var problem))
                return problem;

            try
            {
                // A real builder, kept: PrepareIconScene appends the scene switch it makes, and that
                // switch replaces the open scene, so it must reach this probe's output.
                var builder = new StringBuilder();
                if (!PrepareIconScene(builder))
                    return "icon scene unavailable: " + (_iconSceneProblem ?? "(no reason recorded)") +
                           "\n" + builder;

                return builder + assetPath + "\n" + RenderZoomSweep(prefab);
            }
            catch (Exception exception)
            {
                // A reflected call wraps everything in TargetInvocationException, whose Message names no
                // actual fault - so the full inner chain is what makes this probe usable.
                return "THREW: " + DescribeException(exception);
            }
        }

        /// <summary>
        ///     Renders ONE scratch image at the zoom the diagnostic projection computes, so the projection can
        ///     be compared against a real render rather than trusted.
        /// </summary>
        /// <param name="assetPath">The prefab or model to render.</param>
        public static string ProbeComputedZoom(string assetPath)
        {
            if (!TryLoadRenderable(assetPath, out var prefab, out var problem))
                return problem;

            try
            {
                // A real builder, kept: the scene switch PrepareIconScene may perform has to be visible
                // in this probe's output rather than discarded.
                var builder = new StringBuilder();
                if (!PrepareIconScene(builder))
                    return "icon scene unavailable: " + (_iconSceneProblem ?? "(no reason recorded)") +
                           "\n" + builder;

                if (!TryPrepareScratchFolder(out var folder))
                    return builder + "scratch folder unavailable";

                var zoom = ComputeFramingZoom(prefab);
                var output = folder + "/computed.png";
                var ok = InventoryIconRenderPipelineTool.CaptureProbeIconToPath(
                    prefab, output, zoom, null, out var error);

                return builder + assetPath + "\n   computedZoom=" + zoom.ToString("0.####") +
                       "\n   ok=" + ok + (ok ? "  output=" + output : "  error=" + error);
            }
            catch (Exception exception)
            {
                return "THREW: " + DescribeException(exception);
            }
        }

        /// <summary>
        ///     Prints every intermediate of the framing computation for one source: the world bounds, the
        ///     projected half-extents on each camera axis, the renderer count and the instance's lossy scale.
        ///     Exists because the derived formula and the rendered result disagreed, and only the
        ///     intermediates can say which term is wrong.
        /// </summary>
        /// <param name="assetPath">The prefab or model to inspect.</param>
        public static string ProbeFramingTerms(string assetPath)
        {
            if (!TryLoadRenderable(assetPath, out var prefab, out var problem))
                return problem;

            try
            {
                var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
                    UnityEditor.SceneManagement.NewSceneMode.Additive);
                GameObject instance = null;

                try
                {
                    instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                    instance.transform.position = Vector3.zero;

                    if (!TryUnionRendererBounds(instance, out var bounds, out var renderers))
                        return "no renderer";

                    var basis = CameraBasis();
                    var extents = ProjectExtents(bounds, basis);
                    var radius = Mathf.Max(0.08f, bounds.extents.magnitude);
                    var desired = Mathf.Max(extents.x, extents.y) * TargetProjectedFill;

                    var builder = new StringBuilder();
                    builder.AppendLine(assetPath);
                    builder.AppendLine("   renderers       = " + renderers);
                    builder.AppendLine("   bounds.center   = " + Format3(bounds.center));
                    builder.AppendLine("   bounds.size     = " + Format3(bounds.size));
                    builder.AppendLine("   radius(diag)    = " + radius.ToString("0.####"));
                    builder.AppendLine("   projected half  = (" + extents.x.ToString("0.####") + ", " +
                                       extents.y.ToString("0.####") + ")");
                    builder.AppendLine("   desiredOrtho    = " + desired.ToString("0.####"));
                    builder.AppendLine("   lossyScale      = " + Format3(instance.transform.lossyScale) +
                                       "   <- the term that does not track rendered size");
                    return builder.ToString();
                }
                finally
                {
                    if (instance != null)
                        UnityEngine.Object.DestroyImmediate(instance);

                    UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, removeScene: true);
                }
            }
            catch (Exception exception)
            {
                return "THREW: " + DescribeException(exception);
            }
        }

        /// <summary>
        ///     Runs the REAL measured-framing loop for one source, writing only to the scratch folder, so the
        ///     production loop can be validated without touching a single icon. Exercises exactly the code the
        ///     repair and re-icon jobs use.
        /// </summary>
        /// <param name="assetPath">The prefab or model to frame.</param>
        public static string ProbeMeasuredFraming(string assetPath)
        {
            if (!TryLoadRenderable(assetPath, out var prefab, out var problem))
                return problem;

            try
            {
                // A real builder, kept and reused below, so a scene switch heads the same report as the
                // measured render result instead of being thrown away.
                var builder = new StringBuilder();
                if (!PrepareIconScene(builder))
                    return "icon scene unavailable: " + (_iconSceneProblem ?? "(no reason recorded)") +
                           "\n" + builder;

                if (!TryPrepareScratchFolder(out var folder))
                    return builder + "scratch folder unavailable";

                builder.AppendLine(assetPath);

                var framed = RenderIconWithMeasuredFraming(prefab, folder + "/measured.png", builder);
                builder.AppendLine("   ok=" + framed.Ok + " zoom=" + framed.Zoom.ToString("0.####") +
                                   " fill=" + framed.Fill.ToString("P1") + " renders=" + framed.Renders +
                                   (framed.Ok ? string.Empty : " error=" + framed.Error));
                return builder.ToString();
            }
            catch (Exception exception)
            {
                return "THREW: " + DescribeException(exception);
            }
        }

        private static bool TryLoadRenderable(string assetPath, out GameObject prefab, out string problem)
        {
            prefab = null;

            if (string.IsNullOrEmpty(assetPath))
            {
                problem = "usage: pass an Assets/-rooted prefab or model path";
                return false;
            }

            if (!WeaponRepairAssets.Exists(assetPath))
            {
                problem = "NOT FOUND: " + assetPath;
                return false;
            }

            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                problem = NotAGameObject + assetPath;
                return false;
            }

            problem = null;
            return true;
        }

        private static string RenderZoomSweep(GameObject prefab)
        {
            float[] zooms = { 1f, 3f, 6f, 10f };
            var builder = new StringBuilder();

            if (!TryPrepareScratchFolder(out var folder))
                return "scratch folder unavailable";

            for (var i = 0; i < zooms.Length; i++)
            {
                var output = folder + "/zoom" + zooms[i].ToString("0") + ".png";
                var ok = InventoryIconRenderPipelineTool.CaptureProbeIconToPath(
                    prefab, output, zooms[i], null, out var error);

                builder.AppendLine("   zoom=" + zooms[i].ToString("0") + "  ok=" + ok + "  " +
                                   (ok ? output : "error=" + error));
            }

            return builder.ToString();
        }
    }
}
#endif
