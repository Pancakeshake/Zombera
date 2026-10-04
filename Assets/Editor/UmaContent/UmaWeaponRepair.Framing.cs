#if UNITY_EDITOR
// UmaWeaponRepair.Framing.cs
// Closed-loop icon framing: render, MEASURE the result, correct, re-render.
//
// WHY A LOOP INSTEAD OF A FORMULA. The icon rig frames the camera as
// orthographicSize = bounds.extents.magnitude * 1.12 / zoom - the bounding-box DIAGONAL, measured from
// world-space Renderer.bounds. That number does not predict the rendered size, and the failure is not a
// small error. Measured on this project's own assets:
//
//   source                 reported radius   lossyScale    zoom   rendered content
//   Katana_Wrapper.prefab       1.0176         (1,1,1)      1.0    684x412 px  (67% x 40%)  <- correct
//   Glock_Gun.prefab            1.1494       (100,100,100)  1.0     92x68  px  ( 9% x  7%)  <- a speck
//   Glock.fbx                   1.1494       (100,100,100)  1.0     92x68  px  ( 9% x  7%)
//   Glock_Gun.prefab             -               -          10     856x688 px  (84% x 67%)
//
// Katana and Glock report near-identical radii (1.02 vs 1.15) and yet one fills the frame and the other
// occupies 9% of it, and the gun's bounds carry a lossyScale of 100 while the sword's do not. The gun
// meshes are authored 100x oversized and corrected by an importer/root scale that world-space
// Renderer.bounds does not reflect consistently. A formula derived from those bounds inherits the error -
// which is exactly what an earlier attempt at this did: it predicted 74% fill and produced 18%.
//
// So this file does not predict. It renders to a SCRATCH path outside Assets/, reads the alpha channel of
// what actually came out, and scales the zoom by the measured shortfall. Two renders per icon, no
// assumption about scale anywhere, and it works for any asset the worklist ever grows.

using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        /// <summary>
        ///     Fraction of the canvas the item's silhouette should occupy, measured as the longer side of the
        ///     alpha bounding box over the canvas width. 0.72 puts a gun in the same range as the
        ///     hand-authored melee icons (Katana measures 0.67 x 0.40). This is the one value to tune if
        ///     icons read as too tight or too loose.
        /// </summary>
        private const float TargetIconFill = 0.72f;

        /// <summary>Renders per icon: the probe render and the corrected one. A third only if drift is wild.</summary>
        private const int MaxFramingRenders = 3;

        /// <summary>Below this the render is empty and the zoom is raised hard rather than multiplied.</summary>
        private const float EmptyRenderFill = 0.001f;

        private const float MinAutoZoom = 0.05f;
        private const float MaxAutoZoom = 64f;

        /// <summary>Result of one successful framed render.</summary>
        private readonly struct FramedRender
        {
            public readonly bool Ok;
            public readonly float Zoom;
            public readonly float Fill;
            public readonly int Renders;
            public readonly string Error;

            public FramedRender(bool ok, float zoom, float fill, int renders, string error)
            {
                Ok = ok;
                Zoom = zoom;
                Fill = fill;
                Renders = renders;
                Error = error;
            }
        }

        /// <summary>
        ///     Renders <paramref name="prefab" /> to <paramref name="finalPath" /> at a zoom chosen by
        ///     measurement. The probe renders go to a scratch folder OUTSIDE Assets/, so an icon is written
        ///     exactly once, at the final path, once the framing is known to be right.
        /// </summary>
        private static FramedRender RenderIconWithMeasuredFraming(
            GameObject prefab,
            string finalPath,
            StringBuilder builder)
        {
            if (!TryPrepareScratchFolder(out var scratchFolder))
                return new FramedRender(false, 0f, 0f, 0, "could not create the scratch folder " + scratchFolder);

            var zoom = IconZoom;
            var lastFill = 0f;

            for (var attempt = 1; attempt <= MaxFramingRenders; attempt++)
            {
                var scratchPath = scratchFolder + "/frame" + attempt + ".png";

                if (!InventoryIconRenderPipelineTool.CapturePrefabIconToPath(prefab, scratchPath, zoom,
                        out var error))
                {
                    return new FramedRender(false, zoom, lastFill, attempt, "render failed: " + error);
                }

                if (!TryMeasureAlphaFill(scratchPath, out var fill, out var measuredError))
                    return new FramedRender(false, zoom, lastFill, attempt, "measure failed: " + measuredError);

                lastFill = fill;
                builder.AppendLine("  icon framing: render " + attempt + " zoom=" + zoom.ToString("0.###") +
                                   " -> fill=" + fill.ToString("P0") + " (target " +
                                   TargetIconFill.ToString("P0") + ")");

                if (fill >= TargetIconFill * 0.92f && fill <= TargetIconFill * 1.06f)
                {
                    if (!InventoryIconRenderPipelineTool.CapturePrefabIconToPath(prefab, finalPath, zoom,
                            out var finalError))
                    {
                        return new FramedRender(false, zoom, fill, attempt, "final render failed: " + finalError);
                    }

                    builder.AppendLine("  icon framing: settled at zoom=" + zoom.ToString("0.###") +
                                       " after " + (attempt + 1) + " render(s)");
                    return new FramedRender(true, zoom, fill, attempt + 1, null);
                }

                zoom = NextZoom(zoom, fill);
            }

            builder.AppendLine("  icon framing: did not converge after " + MaxFramingRenders +
                               " render(s); last fill=" + lastFill.ToString("P0") + " at zoom=" +
                               zoom.ToString("0.###"));

            if (!InventoryIconRenderPipelineTool.CapturePrefabIconToPath(prefab, finalPath, zoom, out var lastError))
                return new FramedRender(false, zoom, lastFill, MaxFramingRenders, "final render failed: " + lastError);

            return new FramedRender(true, zoom, lastFill, MaxFramingRenders + 1, null);
        }

        /// <summary>
        ///     The next zoom to try, from the measured fill. Rendered size grows FASTER than linearly with
        ///     zoom - measured on Glock: 1x -> 9%, 3x -> 27%, 6x -> 53%, 10x -> 84%, which is the 1:3:6:10
        ///     ratio almost exactly, i.e. size proportional to zoom. So the correction is the plain ratio.
        /// </summary>
        private static float NextZoom(float zoom, float fill)
        {
            if (fill < EmptyRenderFill)
            {
                // An empty render carries no ratio to divide by; escalate hard and re-measure.
                return Mathf.Clamp(zoom * 8f, MinAutoZoom, MaxAutoZoom);
            }

            return Mathf.Clamp(zoom * (TargetIconFill / fill), MinAutoZoom, MaxAutoZoom);
        }

        /// <summary>
        ///     The longer side of the alpha bounding box, over the canvas width. The rig renders on a
        ///     transparent background (CameraClearFlags.SolidColor with alpha 0), so the alpha channel IS the
        ///     silhouette - no colour keying or background guessing involved.
        /// </summary>
        private static bool TryMeasureAlphaFill(string pngPath, out float fill, out string error)
        {
            fill = 0f;
            error = null;

            if (!System.IO.File.Exists(pngPath))
            {
                error = "no file at " + pngPath;
                return false;
            }

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(System.IO.File.ReadAllBytes(pngPath)))
                {
                    error = "LoadImage refused " + pngPath;
                    return false;
                }

                var pixels = texture.GetPixels32();
                var width = texture.width;
                var height = texture.height;

                var minX = width;
                var minY = height;
                var maxX = -1;
                var maxY = -1;

                for (var y = 0; y < height; y++)
                {
                    var row = y * width;
                    for (var x = 0; x < width; x++)
                    {
                        if (pixels[row + x].a <= 16)
                            continue;

                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }

                if (maxX < 0)
                {
                    error = "the render is fully transparent (nothing was drawn)";
                    return false;
                }

                fill = Mathf.Max(maxX - minX + 1, maxY - minY + 1) / (float)width;
                return true;
            }
            catch (Exception exception)
            {
                error = DescribeException(exception);
                return false;
            }
            finally
            {
                if (texture != null)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     The scratch folder, under <c>artifacts/icon-probe</c> at the PROJECT ROOT. Deliberately outside
        ///     <c>Assets/</c> so a probe render can never overwrite an icon - while still satisfying the
        ///     capture tool's insistence on an <c>Assets/</c>-prefixed path, via the <c>Assets/../</c> prefix.
        /// </summary>
        private static bool TryPrepareScratchFolder(out string folder)
        {
            folder = "Assets/../artifacts/icon-probe";

            try
            {
                System.IO.Directory.CreateDirectory(
                    UmaFolderUtility.ToAbsolute(folder.Replace("Assets/../", "")));
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaWeaponRepair] scratch folder unavailable: " + DescribeException(exception));
                return false;
            }
        }
    }
}
#endif
