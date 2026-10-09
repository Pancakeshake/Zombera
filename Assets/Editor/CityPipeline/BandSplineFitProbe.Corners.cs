#if UNITY_EDITOR
// BandSplineFitProbe.Corners.cs
// The corner half of BandSplineFitProbe: the corner blocks the layout produced, the band the builder
// derived from each, and the two arc centres those two should share.
//
// Split from BandSplineFitProbe.cs so no one file carries the whole job.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Compares the four ring corners and the hand-drawn sidewalk reference splines.</summary>
    public static partial class BandSplineFitProbe
    {
        /// <summary>
        ///     The corner blocks as the LAYOUT produced them, plus the band the builder derived from each.
        /// </summary>
        /// <remarks>
        ///     Read from the layout's published block list, which is why the caller rebuilds first: the list
        ///     is a static, so it only describes the build that ran in THIS domain. What is compared here is
        ///     the block's own outline against the band's two rings — the difference between them is the
        ///     builder's arithmetic, and the difference between the four corners is the layout's.
        /// </remarks>
        private static void AppendCornerBlocks(StringBuilder sb, float districtInset, float bandWidth)
        {
            sb.AppendLine("=== CORNER BLOCKS AND THEIR BANDS ===");

            var blocks = ProceduralCityBlockSidewalkBuilder.LastBlocksBuilt
                         ?? CityMathBlockLayoutGenerator.LastGeneratedBlocks;
            if (blocks == null)
            {
                sb.AppendLine("  block list is null - nothing to compare.");
                sb.AppendLine();
                return;
            }

            var rounded = 0;
            var extents = ResolveBlockExtents(blocks, districtInset);
            for (var i = 0; i < blocks.Count; i++)
            {
                if (blocks[i]?.roundedCorners != CityBlockCornerMask.None)
                    rounded++;
            }

            sb.AppendLine("  blocks = " + blocks.Count + "   with a rounded corner = " + rounded);
            sb.AppendLine("  block extents  X[" + Pad(extents.xMin) + ".." + Pad(extents.xMax) + "]  Z[" +
                          Pad(extents.yMin) + ".." + Pad(extents.yMax) + "]");
            sb.AppendLine("  districtInset " + Pad(districtInset) + "  bandWidth " + Pad(bandWidth) +
                          "   road edge at R-5.0 = " + Pad(RoadEdgeRadius) + "  lot line at R-inset = " +
                          Pad(LotLineRadius));
            sb.AppendLine();

            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                if (block?.roundedCorners == CityBlockCornerMask.None)
                    continue;

                AppendRoundedBlock(sb, block, extents, districtInset, bandWidth);
            }

            sb.AppendLine();
        }

        /// <summary>The extent of the block grid, which is the ring inset by the district inset.</summary>
        private static Rect ResolveBlockExtents(IReadOnlyList<CityNamedArea> blocks, float districtInset)
        {
            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;
            for (var i = 0; i < blocks.Count; i++)
            {
                var rect = blocks[i].boundsXZ;
                minX = Mathf.Min(minX, rect.xMin);
                maxX = Mathf.Max(maxX, rect.xMax);
                minZ = Mathf.Min(minZ, rect.yMin);
                maxZ = Mathf.Max(maxZ, rect.yMax);
            }

            return Rect.MinMaxRect(minX - districtInset, minZ - districtInset, maxX + districtInset,
                maxZ + districtInset);
        }

        /// <summary>
        ///     One rounded block: its rect, the fillet the rect allows, each corner's fitted outline arc, and
        ///     the band's two rings measured about that same arc centre.
        /// </summary>
        private static void AppendRoundedBlock(StringBuilder sb, CityNamedArea block, Rect extents,
            float districtInset, float bandWidth)
        {
            var rect = block.boundsXZ;
            var outline = block.outlineXZ;
            var clamped = CityNamedAreaOutlineBuilder.ResolveFilletRadius(rect, block.arterialCornerRadiusMeters,
                districtInset);
            var caps = Mathf.Min(rect.width * 0.5f, rect.height * 0.5f) - 0.05f;

            sb.AppendLine("  block " + block.id + "  grid(" + block.gridX + "," + block.gridZ + ")" +
                          "  corners=" + block.roundedCorners +
                          "  arterialR=" + Pad(block.arterialCornerRadiusMeters));
            sb.AppendLine("    rect   X[" + Pad(rect.xMin) + ".." + Pad(rect.xMax) + "]  Z[" + Pad(rect.yMin) +
                          ".." + Pad(rect.yMax) + "]   w=" + Pad(rect.width) + " h=" + Pad(rect.height));
            sb.AppendLine("    outline pts=" + (outline?.Length ?? 0) + "  halfW=" + Pad(rect.width * 0.5f) +
                          " halfH=" + Pad(rect.height * 0.5f) + "  rectCapsFilletAt=" + Pad(caps) +
                          "  rectClampHint=" + Pad(clamped) +
                          "   (only a hint: the outline is filleted against a rect grown on the far sides," +
                          " so a CLAMPED hint is expected and harmless)");

            var corners = new (string Name, CityBlockCornerMask Mask, float X, float Z)[]
            {
                ("BottomLeft ", CityBlockCornerMask.BottomLeft, rect.xMin, rect.yMin),
                ("BottomRight", CityBlockCornerMask.BottomRight, rect.xMax, rect.yMin),
                ("TopRight   ", CityBlockCornerMask.TopRight, rect.xMax, rect.yMax),
                ("TopLeft    ", CityBlockCornerMask.TopLeft, rect.xMin, rect.yMax)
            };

            for (var c = 0; c < corners.Length; c++)
            {
                if ((block.roundedCorners & corners[c].Mask) == 0)
                    continue;

                AppendCorner(sb, outline, corners[c].Name, new Vector2(corners[c].X, corners[c].Z), rect,
                    extents, bandWidth);
            }
        }

        private static void AppendCorner(StringBuilder sb, Vector2[] outline, string name, Vector2 rectCorner,
            Rect rect, Rect extents, float bandWidth)
        {
            if (!TryFitCornerArc(outline, rectCorner, rect, out var centre, out var radius, out var count,
                    out var deviation))
            {
                sb.AppendLine("    " + name + " : no arc found in the outline at this corner");
                return;
            }

            var roadCentre = new Vector2(
                rectCorner.x < rect.center.x ? extents.xMin + RingCornerRadius : extents.xMax - RingCornerRadius,
                rectCorner.y < rect.center.y ? extents.yMin + RingCornerRadius : extents.yMax - RingCornerRadius);

            sb.AppendLine("    " + name + "  rectCorner (" + Pad(rectCorner.x) + ", " + Pad(rectCorner.y) + ")");
            sb.AppendLine("      outline arc  centre (" + Pad(centre.x) + ", " + Pad(centre.y) + ")  radius " +
                          Pad(radius) + "  pts " + count + "  dev " + Pad(deviation));
            sb.AppendLine("      road arc     centre (" + Pad(roadCentre.x) + ", " + Pad(roadCentre.y) +
                          ")   displacement " + Pad(Vector2.Distance(centre, roadCentre)) + " m" +
                          (Vector2.Distance(centre, roadCentre) < 0.01f ? "   OK" : "   <-- NOT ON THE ROAD ARC"));

            // The band's own rings, measured about each centre in turn. THIS is the measurement that says
            // whether the band is concentric with the road or merely near it: a parallel-curve offset of a
            // corner concentric with the road stays concentric, so a displaced centre here is inherited and a
            // pinched spread here is the fold the mesh shows.
            var outer = CityNamedAreaOutlineBuilder.OffsetOutlineUniform(outline, bandWidth);
            ReportRings(sb, "about the outline arc centre", outline, outer, centre);
            ReportRings(sb, "about the road arc centre", outline, outer, roadCentre);
        }

        private static void ReportRings(StringBuilder sb, string label, IReadOnlyList<Vector2> inner,
            IReadOnlyList<Vector2> outer, Vector2 centre)
        {
            sb.AppendLine("      " + label + " (" + Pad(centre.x) + ", " + Pad(centre.y) + "):");
            sb.AppendLine("        inner ring  R " + Pad(MinRadius(inner, centre)) + " .. " +
                          Pad(MaxRadius(inner, centre)) + "   (spread " +
                          Pad(MaxRadius(inner, centre) - MinRadius(inner, centre)) + ")");
            sb.AppendLine("        outer ring  R " + Pad(MinRadius(outer, centre)) + " .. " +
                          Pad(MaxRadius(outer, centre)) + "   (spread " +
                          Pad(MaxRadius(outer, centre) - MinRadius(outer, centre)) + ")");
        }

        private static float MinRadius(IReadOnlyList<Vector2> points, Vector2 centre)
        {
            var best = float.MaxValue;
            if (points == null)
                return 0f;
            for (var i = 0; i < points.Count; i++)
                best = Mathf.Min(best, Vector2.Distance(points[i], centre));
            return best < float.MaxValue ? best : 0f;
        }

        private static float MaxRadius(IReadOnlyList<Vector2> points, Vector2 centre)
        {
            var best = 0f;
            if (points == null)
                return 0f;
            for (var i = 0; i < points.Count; i++)
                best = Mathf.Max(best, Vector2.Distance(points[i], centre));
            return best;
        }

        /// <summary>
        ///     Fits a circle to the outline points that form one corner: the run between the two points where
        ///     the outline leaves the rect's OWN edge lines. A square corner is excluded that way, so the
        ///     fitted radius is the fillet the outline actually carries, whatever clamping it went through.
        /// </summary>
        private static bool TryFitCornerArc(Vector2[] outline, Vector2 rectCorner, Rect rect, out Vector2 centre,
            out float radius, out int count, out float deviation)
        {
            centre = Vector2.zero;
            radius = 0f;
            count = 0;
            deviation = float.MaxValue;
            if (outline == null || outline.Length < 3)
                return false;

            const float onEdgeTolerance = 0.05f;
            float[] edges = { rect.xMin, rect.xMax, rect.yMin, rect.yMax };
            var run = new List<Vector2>();
            for (var i = 0; i < outline.Length; i++)
            {
                var onAnyEdge = false;
                for (var e = 0; e < edges.Length; e++)
                {
                    if (Mathf.Abs(outline[i].x - edges[e]) < onEdgeTolerance ||
                        Mathf.Abs(outline[i].y - edges[e]) < onEdgeTolerance)
                    {
                        onAnyEdge = true;
                        break;
                    }
                }

                if (onAnyEdge)
                    continue;

                var reach = Mathf.Min(rect.width, rect.height) * 0.8f;
                if (Vector2.Distance(outline[i], rectCorner) > reach)
                    continue;

                run.Add(outline[i]);
            }

            if (run.Count < 3)
                return false;

            if (!CircleThrough(run[0], run[run.Count / 2], run[run.Count - 1], out centre, out radius))
                return false;

            var worst = 0f;
            for (var i = 0; i < run.Count; i++)
                worst = Mathf.Max(worst, Mathf.Abs(Vector2.Distance(run[i], centre) - radius));

            deviation = worst;
            count = run.Count;
            return true;
        }
    }
}
#endif
