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
// So this file does not predict. It renders to a SCRATCH path outside Assets/, measures the SUBJECT out of
// what actually came out, and scales the zoom by the measured shortfall. Two renders per icon, no
// assumption about scale anywhere, and it works for any asset the worklist ever grows.
//
// THE SUBJECT IS MEASURED AGAINST THE BACKDROP COLOUR, NOT THE ALPHA CHANNEL. The rig clears to an OPAQUE
// colour, so alpha is 255 on the backdrop and on the item alike: an alpha bounding box is the whole canvas,
// every fill reads 100%, and the loop can only ever shrink the zoom. Counting pixels that are not the known
// backdrop is the same test PropLodRenderCheck.CountPropPixels uses.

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
        ///     SUBJECT's bounding box (every pixel that is not <see cref="ProbeBackdrop" />) over the canvas
        ///     width. 0.72 puts a gun in the same range as the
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

        /// <summary>
        ///     The colour a PROBE render is cleared to, and the colour the measurement counts as "not the item".
        ///     It is fed to the render and to the measurement from this one field, so the two cannot drift
        ///     apart. It is OPAQUE on purpose: alpha cannot separate subject from backdrop when every pixel is
        ///     opaque, which is exactly how every measured fill came to read 100%.
        ///     <para>
        ///     The value matches the rig's neutral grey, so a probe frame is the same image the icon would get
        ///     at that zoom. Only the probes pass it - the icon itself is rendered on the rig's own backdrop.
        ///     </para>
        /// </summary>
        private static readonly Color ProbeBackdrop = new(0.60f, 0.60f, 0.60f, 1f);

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
            var backdropSeen = false;

            for (var attempt = 1; attempt <= MaxFramingRenders; attempt++)
            {
                var scratchPath = scratchFolder + "/frame" + attempt + ".png";

                // The PROBE is cleared to a known colour; the icon below is rendered on the rig's backdrop.
                // A probe is a MEASUREMENT, so it uses the unasserted entry point: a deliberate low-fill probe
                // (the Glock measures 18% at this seed zoom) must be reported, not rejected.
                if (!InventoryIconRenderPipelineTool.CaptureProbeIconToPath(prefab, scratchPath, zoom,
                        ProbeBackdrop, out var error))
                {
                    return new FramedRender(false, zoom, lastFill, attempt, "render failed: " + error);
                }

                if (!TryMeasureSubjectFill(scratchPath, out var fill, out var sawBackdrop, out var measuredError))
                    return new FramedRender(false, zoom, lastFill, attempt, "measure failed: " + measuredError);

                lastFill = fill;
                backdropSeen |= sawBackdrop;
                builder.AppendLine("  icon framing: render " + attempt + " zoom=" + zoom.ToString("0.###") +
                                   " -> fill=" + fill.ToString("P0") + " (target " +
                                   TargetIconFill.ToString("P0") + ")" +
                                   (sawBackdrop ? "" : ", NO backdrop in frame"));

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

            // Nothing but subject on EVERY probe. Either the item really does overflow the frame at every zoom
            // tried, or the measurement is reading the wrong thing. The second case is the one this guard
            // exists for: a backdrop counted as subject reports 100% forever and frames a speck.
            if (!backdropSeen)
            {
                builder.AppendLine("  icon framing: the probe backdrop was never in frame, so the measured fill " +
                                   "is the canvas and not the item");
                return new FramedRender(false, zoom, lastFill, MaxFramingRenders,
                    "no backdrop pixel in any probe render, so the measured fill of " +
                    lastFill.ToString("P0") + " cannot be trusted");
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
        ///     The subject fill of a rendered frame, read through the SHARED <see cref="IconSubjectFill" />
        ///     primitive so this loop, the icon tool and every capture path measure with one pixel loop.
        ///     <see cref="ProbeBackdrop" /> is the backdrop because the probes below are cleared to it.
        /// </summary>
        /// <param name="backdropSeen">
        ///     Whether any backdrop pixel was in frame at all. Without it, "no subject pixels" cannot be told
        ///     apart from "the subject covers the whole frame" - the loop's no-backdrop guard needs both.
        /// </param>
        private static bool TryMeasureSubjectFill(string pngPath, out float fill, out bool backdropSeen,
            out string error)
        {
            return IconSubjectFill.TryMeasureFile(pngPath, ProbeBackdrop, out fill, out backdropSeen, out error);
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

    /// <summary>
    ///     The one subject-fill measurement every icon capture path shares: the longer side of the bounding box
    ///     of every pixel that is NOT the known backdrop, over the canvas width.
    ///     <para>
    ///     WHY BACKDROP AND NOT ALPHA. The icon rig clears to an OPAQUE colour, so alpha is 255 on the backdrop
    ///     and on the item alike: an alpha bounding box is the whole canvas, every fill reads 100%, and a fully
    ///     transparent icon and a full one are the same picture. Counting pixels that are not the known backdrop
    ///     is the only test that separates them, and it is the one <c>PropLodRenderCheck.CountPropPixels</c>
    ///     already uses.
    ///     </para>
    ///     <para>
    ///     It lives beside <c>UmaWeaponRepair.Framing.cs</c> because that is where it was first needed and where
    ///     the backdrop rationale is recorded - but it is deliberately NOT a member of <c>UmaWeaponRepair</c>.
    ///     <c>InventoryIconRenderPipelineTool</c> writes every clothing, weapon and variant icon, so both sides
    ///     have to call the SAME pixel loop rather than each keeping a variant of it.
    ///     </para>
    /// </summary>
    internal static class IconSubjectFill
    {
        /// <summary>
        ///     The lowest subject fill an icon may have and still be written. Below this the frame cannot be an
        ///     icon of the item, and every producer must fail rather than save it.
        ///     <para>
        ///     0.30 is derived from this project's own measurements, not picked. The framing target is
        ///     <c>TargetIconFill = 0.72</c>; measured subject fills on the shipped weapon icons were 0.824
        ///     (Glock) and 0.9805 (Katana); the production capture paths measure 0.48-0.69 (item stage, zoom
        ///     1.3) and 0.83-0.87 at zoom 2 (the value the weapons batch uses); and the documented failure this
        ///     guards against is an 0.08 icon. 0.30 is therefore 37% below the LOWEST legitimate production
        ///     measurement and nearly 4x the documented bad value, so it rejects empty, transparent,
        ///     subject-out-of-frame and backdrop-covered renders without rejecting a small or dark item that is
        ///     genuinely in the frame.
        ///     </para>
        /// </summary>
        internal const float MinimumPlausibleFill = 0.30f;

        /// <summary>
        ///     Measures a PNG already on disk. Used by the framing loop, whose probe renders are files outside
        ///     <c>Assets/</c> by design.
        /// </summary>
        internal static bool TryMeasureFile(string pngPath, Color backdrop, out float fill, out bool backdropSeen,
            out string error)
        {
            fill = 0f;
            backdropSeen = false;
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

                return TryMeasure(texture.GetPixels32(), texture.width, texture.height, (Color32)backdrop,
                    out fill, out backdropSeen, out error);
            }
            catch (Exception exception)
            {
                error = UmaWeaponRepair.DescribeException(exception);
                return false;
            }
            finally
            {
                if (texture != null)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     Measures pixels already in memory - the capture tool's case, so a rejected icon is never written
        ///     to disk in the first place. A pixel belongs to the subject when it is not
        ///     <paramref name="backdrop" />: the frame is cleared to that colour and it is opaque, so the alpha
        ///     channel cannot tell the backdrop from a lit pixel of the item.
        /// </summary>
        /// <param name="backdropSeen">
        ///     Whether any backdrop pixel was in frame at all. A LEGITIMATE tight icon can have none - a garment
        ///     framed on its own bones fills the canvas and its body overflows - so this is reported for callers
        ///     that need it (the framing loop) and not treated as a failure here. Only "every pixel is
        ///     backdrop" is fatal, because that render drew nothing.
        /// </param>
        internal static bool TryMeasure(Color32[] pixels, int width, int height, Color32 backdrop,
            out float fill, out bool backdropSeen, out string error)
        {
            fill = 0f;
            backdropSeen = false;
            error = null;

            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height)
            {
                error = "the frame has no readable pixels";
                return false;
            }

            var minX = width;
            var minY = height;
            var maxX = -1;
            var maxY = -1;

            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                {
                    if (IsBackdrop(pixels[row + x], backdrop))
                    {
                        backdropSeen = true;
                        continue;
                    }

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (maxX < 0)
            {
                // Every pixel WAS the backdrop: the render drew nothing. An overfilling subject instead leaves
                // backdropSeen false with a full-canvas box, which the framing loop shrinks on.
                error = "the render is entirely backdrop (nothing was drawn)";
                return false;
            }

            fill = Mathf.Max(maxX - minX + 1, maxY - minY + 1) / (float)width;
            return true;
        }

        /// <summary>
        ///     A pixel is backdrop when it matches the declared colour on every channel, within the 3/255
        ///     tolerance <c>PropLodRenderCheck</c> uses. The clear colour survives to the PNG exactly (measured:
        ///     a shipped icon's backdrop is byte-for-byte its declared colour), and the tolerance keeps an 8-bit
        ///     rounding difference on a future backdrop value from reclassifying the whole backdrop as subject.
        /// </summary>
        private static bool IsBackdrop(Color32 pixel, Color32 backdrop) =>
            Mathf.Abs(pixel.r - backdrop.r) <= 3 &&
            Mathf.Abs(pixel.g - backdrop.g) <= 3 &&
            Mathf.Abs(pixel.b - backdrop.b) <= 3;
    }
}
#endif
