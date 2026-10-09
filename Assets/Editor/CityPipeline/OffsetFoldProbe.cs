#if UNITY_EDITOR
// OffsetFoldProbe.cs
// Measures what CityNamedAreaOutlineBuilder.OffsetOutlineUniform actually does to a ring, without a
// render and without going near the world builder.
//
// The band at the two bottom ring corners folds: its outer edge crosses its inner edge, and both read
// the same radius from the road's corner arc centre over part of the bend. A fold in an outward offset
// can only come from the offset normal flipping, so this probe applies that one function to one block
// outline and reports, per vertex, the offset direction it chose and how far along it went.
//
// Queued through EditorJobQueue; writes artifacts/junction-probe/offset-fold.txt.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    /// <summary>Applies the band's own outward offset to one block outline and reports where it folds.</summary>
    public static class OffsetFoldProbe
    {
        private const string OutRelative = "artifacts/junction-probe/offset-fold.txt";

        /// <summary>The bench ring: X and Z are the arterial centrelines, radius 28 on the centres.</summary>
        private const float RingX0 = -216f;
        private const float RingX1 = 216f;
        private const float RingZ0 = -248f;
        private const float RingZ1 = 216f;
        private const float CornerRadius = 28f;
        private const float DistrictInset = 7.4f;
        private const float BandWidth = 2.4f;

        [UnityEditor.MenuItem("Tools/World/Probe Offset Fold", priority = 78)]
        private static void Menu() => Debug.Log("[OffsetFoldProbe] " + Queue());

        public static string Queue() => EditorJobQueue.TryBegin("offset fold probe", Run, out var error)
            ? "QUEUED -> " + OutRelative
            : "REFUSED: " + error;

        private static EditorJobResult Run()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== OffsetOutlineUniform on each ring corner ===");
            sb.AppendLine("  ring X[" + RingX0 + ".." + RingX1 + "]  Z[" + RingZ0 + ".." + RingZ1 +
                          "]  corner R=" + CornerRadius + "  inset=" + DistrictInset);

            AppendCorner(sb, "BOTTOM-LEFT ", CityBlockCornerMask.BottomLeft);
            AppendCorner(sb, "BOTTOM-RIGHT", CityBlockCornerMask.BottomRight);
            AppendCorner(sb, "TOP-RIGHT   ", CityBlockCornerMask.TopRight);
            AppendCorner(sb, "TOP-LEFT    ", CityBlockCornerMask.TopLeft);

            sb.AppendLine();
            sb.AppendLine("=== the same offset on a ring with ALL FOUR corners rounded ===");
            AppendCorner(sb, "ALL         ", CityBlockCornerMask.BottomLeft | CityBlockCornerMask.BottomRight |
                                             CityBlockCornerMask.TopRight | CityBlockCornerMask.TopLeft);

            var path = Path.Combine(Directory.GetCurrentDirectory(), OutRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, sb.ToString());
            return EditorJobResult.Success("wrote " + OutRelative);
        }

        private static void AppendCorner(StringBuilder sb, string name, CityBlockCornerMask mask)
        {
            var rect = ResolveCornerRect(mask);
            var outline = CityNamedAreaOutlineBuilder.BuildOutline(rect, mask, CornerRadius, DistrictInset);
            var outer = CityNamedAreaOutlineBuilder.OffsetOutlineUniform(outline, BandWidth);
            var fillet = CityNamedAreaOutlineBuilder.ResolveFilletRadius(rect, CornerRadius, DistrictInset);

            // The road's arc centre for this corner: the rect corner pulled in by the fillet.
            var arcCentre = ResolveArcCentre(rect, mask, fillet);

            sb.AppendLine();
            sb.AppendLine("  " + name + "  rect X[" + F(rect.xMin) + ".." + F(rect.xMax) + "]  Z[" + F(rect.yMin) +
                          ".." + F(rect.yMax) + "]   fillet=" + F(fillet));
            sb.AppendLine("    outline pts=" + outline.Count + "  outer pts=" + outer.Count +
                          "   arc centre (" + F(arcCentre.x) + ", " + F(arcCentre.y) + ")");

            var worstFold = 0f;
            var foldIndex = -1;
            var count = Mathf.Min(outline.Count, outer.Count);
            var signedBefore = 0f;
            var signedAfter = 0f;
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                signedBefore += a.x * b.y - b.x * a.y;
            }

            for (var i = 0; i < outer.Count; i++)
            {
                var a = outer[i];
                var b = outer[(i + 1) % outer.Count];
                signedAfter += a.x * b.y - b.x * a.y;
            }

            sb.AppendLine("    signed area  outline " + F(signedBefore * 0.5f) + "  outer " + F(signedAfter * 0.5f) +
                          "   (same sign = the offset kept the winding)");

            for (var i = 0; i < count; i++)
            {
                var fromCentre = (outer[i] - arcCentre).magnitude;
                var innerFromCentre = (outline[i] - arcCentre).magnitude;
                var fold = innerFromCentre - fromCentre;
                if (fold > worstFold)
                {
                    worstFold = fold;
                    foldIndex = i;
                }
            }

            sb.AppendLine("    worst inward fold = " + F(worstFold) + " m at vertex " + foldIndex +
                          "   (0 means every outer vertex is at least as far out as its inner one)");

            sb.AppendLine("    idx   outline (x, z)          r_in    outer (x, z)            r_out   r_out - r_in");
            var show = Mathf.Min(count, 48);
            for (var i = 0; i < show; i++)
            {
                var rIn = (outline[i] - arcCentre).magnitude;
                var rOut = (outer[i] - arcCentre).magnitude;
                sb.AppendLine("    " + i.ToString("D3") + "  (" + F(outline[i].x) + ", " + F(outline[i].y) + ")  " +
                              F(rIn).PadLeft(7) + "  (" + F(outer[i].x) + ", " + F(outer[i].y) + ")  " +
                              F(rOut).PadLeft(7) + "  " + F(rOut - rIn).PadLeft(8));
            }
        }

        /// <summary>
        ///     The bench's corner block. The size is deliberately large enough that the fillet is NOT clamped
        ///     by the rect: the real corner carries the full <c>R - inset</c> fillet, and a clamped one hides
        ///     the fault this probe exists to find.
        /// </summary>
        private static Rect ResolveCornerRect(CityBlockCornerMask mask)
        {
            var left = (mask & (CityBlockCornerMask.BottomLeft | CityBlockCornerMask.TopLeft)) != 0;
            var bottom = (mask & (CityBlockCornerMask.BottomLeft | CityBlockCornerMask.BottomRight)) != 0;

            const float span = 120f;
            var x0 = left ? RingX0 + DistrictInset : RingX1 - DistrictInset - span;
            var x1 = left ? RingX0 + DistrictInset + span : RingX1 - DistrictInset;
            var z0 = bottom ? RingZ0 + DistrictInset : RingZ1 - DistrictInset - span;
            var z1 = bottom ? RingZ0 + DistrictInset + span : RingZ1 - DistrictInset;
            return Rect.MinMaxRect(x0, z0, x1, z1);
        }

        private static Vector2 ResolveArcCentre(Rect rect, CityBlockCornerMask mask, float fillet)
        {
            var left = (mask & (CityBlockCornerMask.BottomLeft | CityBlockCornerMask.TopLeft)) != 0;
            var bottom = (mask & (CityBlockCornerMask.BottomLeft | CityBlockCornerMask.BottomRight)) != 0;
            return new Vector2(left ? rect.xMin + fillet : rect.xMax - fillet,
                bottom ? rect.yMin + fillet : rect.yMax - fillet);
        }

        private static string F(float value) => value.ToString("F3", CultureInfo.InvariantCulture);
    }
}
#endif
