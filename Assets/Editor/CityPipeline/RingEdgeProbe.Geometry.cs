#if UNITY_EDITOR
// RingEdgeProbe.Geometry.cs
// The measurement half of the ring/band probe: circle fits, cross-sections, radius histograms and
// band queries. Split out of RingEdgeProbe.cs to keep that file inside the project's 500-line limit;
// it is a partial of the same class, so the two halves share one entry point.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    public static partial class RingEdgeProbe
    {
        private static void AppendFittedCornerArcs(StringBuilder sb)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(CityJunctionBench.ScenePath);
            sb.AppendLine("FITTED CORNER ARCS (band's own circle, vs the road's corner)");

            AppendFittedArc(sb, scene, "top-right", new Vector2(196f, 196f), 30f, new Vector2(188f, 188f));
            AppendFittedArc(sb, scene, "bottom-right", new Vector2(196f, -228f), 30f, new Vector2(188f, -220f));
            AppendFittedArc(sb, scene, "bottom-left", new Vector2(-196f, -228f), 30f, new Vector2(-188f, -220f));
            AppendFittedArc(sb, scene, "top-left", new Vector2(-196f, 196f), 30f, new Vector2(-188f, 188f));
        }

        private static void AppendFittedArc(StringBuilder sb, UnityEngine.SceneManagement.Scene scene,
            string label, Vector2 near, float radius, Vector2 roadArcCentre)
        {
            var band = CollectBandNear(scene, near, radius);
            if (band.Count < 12)
            {
                sb.AppendLine("  " + label + ": only " + band.Count + " verts, cannot fit");
                return;
            }

            // Least-squares circle fit (Kasa): solve for the centre directly.
            double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0;
            var n = band.Count;
            for (var i = 0; i < n; i++)
            {
                double x = band[i].x, y = band[i].y;
                var z = x * x + y * y;
                sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y; sxz += x * z; syz += y * z; sz += z;
            }

            var a11 = sxx / n - sx / n * (sx / n);
            var a12 = sxy / n - sx / n * (sy / n);
            var a22 = syy / n - sy / n * (sy / n);
            var b1 = (sxz - sx * sz / n) / (2 * n);
            var b2 = (syz - sy * sz / n) / (2 * n);
            var det = a11 * a22 - a12 * a12;
            if (Math.Abs(det) < 1e-9)
            {
                sb.AppendLine("  " + label + ": degenerate fit");
                return;
            }

            var cx = (b1 * a22 - b2 * a12) / det;
            var cy = (a11 * b2 - a12 * b1) / det;
            var centre = new Vector2((float)cx, (float)cy);

            double sumR = 0;
            for (var i = 0; i < n; i++)
                sumR += Vector2.Distance(band[i], centre);
            var fitted = (float)(sumR / n);

            sb.AppendLine("  " + label + "   verts " + n);
            sb.AppendLine("     band fitted centre (" + F(centre.x) + ", " + F(centre.y) + ")  radius " + F(fitted));
            sb.AppendLine("     road arc centre   (" + F(roadArcCentre.x) + ", " + F(roadArcCentre.y) +
                          ")   centre offset " + F(Vector2.Distance(centre, roadArcCentre)) + " m");
            sb.AppendLine("     band radius is thus " + F(28f - fitted) + " m from the ROAD centreline");
        }

        /// <summary>
        ///     Radius histogram of band vertices that lie in one corner's quadrant and within 26 m of its
        ///     arc centre. The two constraints together are what make a corner-to-corner comparison valid:
        ///     the quadrant excludes the other three corners, and the radius cap excludes the block's far
        ///     edges, which otherwise dominate the sample.
        /// </summary>
        private static void AppendCornerQuadrantRadii(StringBuilder sb, string label, Vector2 arcCentre,
            bool positiveX, bool positiveY)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(CityJunctionBench.ScenePath);
            var band = CollectBandNear(scene, arcCentre, 26f);

            var buckets = new SortedDictionary<int, int>();
            var inside = 0;
            for (var i = 0; i < band.Count; i++)
            {
                var offset = band[i] - arcCentre;
                if (positiveX ? offset.x < 0f : offset.x > 0f)
                    continue;
                if (positiveY ? offset.y < 0f : offset.y > 0f)
                    continue;

                inside++;
                var bucket = Mathf.FloorToInt(offset.magnitude * 4f);
                buckets.TryGetValue(bucket, out var count);
                buckets[bucket] = count + 1;
            }

            sb.AppendLine("CORNER QUADRANT " + label + "   centre (" + F(arcCentre.x) + ", " +
                          F(arcCentre.y) + ")   verts in quadrant = " + inside);
            sb.AppendLine("   (road arc 28.0; expected band edges at 20.6 and 23.0)");
            foreach (var pair in buckets)
            {
                var radius = pair.Key * 0.25f;
                var bar = new string('#', Mathf.Clamp(pair.Value / 2, 1, 55));
                sb.AppendLine("   " + radius.ToString("F2", CultureInfo.InvariantCulture).PadLeft(7) + " m " +
                              pair.Value.ToString(CultureInfo.InvariantCulture).PadLeft(6) + "   " + bar);
            }

            sb.AppendLine();
        }

        /// <summary>
        ///     Dumps every rounded block the layout produced, with its corner mask and the arc its outline
        ///     actually carries. This is the measurement that says whether a corner was masked at all and
        ///     where its arc ended up, without any assumption about which corner "should" be rounded.
        /// </summary>
        private static void AppendRoundedBlockDump(StringBuilder sb)
        {
            var blocks = ProceduralCityBlockSidewalkBuilder.LastBlocksBuilt;
            sb.AppendLine("ROUNDED BLOCKS the band was built from");
            sb.AppendLine("  LastBlocksBuilt = " + (blocks == null ? "null" : blocks.Count.ToString()));
            if (blocks == null || blocks.Count == 0)
            {
                sb.AppendLine("  (layout did not publish its block list)");
                sb.AppendLine();
                return;
            }

            var shown = 0;
            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                if (!block.HasRoundedOutline)
                    continue;

                shown++;
                var rect = block.boundsXZ;
                sb.AppendLine("  block " + block.id + "  corners=" + block.roundedCorners +
                              "  R=" + F(block.arterialCornerRadiusMeters) +
                              "  grid=(" + block.gridX + "," + block.gridZ + ")");
                sb.AppendLine("     boundsXZ X[" + F(rect.xMin) + ".." + F(rect.xMax) + "]  Z[" + F(rect.yMin) +
                              ".." + F(rect.yMax) + "]");
                sb.AppendLine("     outline pts=" + (block.outlineXZ?.Length ?? 0) +
                              "  area=" + F(block.areaSquareMeters));

                // The stored outline IS what the band is built from, so its corner arc is the thing to
                // measure. Its fillet radius should be R - districtInset, and it should be centred that far
                // in from whichever rect corner the outline pulls away from.
                var radius = Mathf.Max(0.25f, block.arterialCornerRadiusMeters - 7.4f);
                if (TryFindTrimmedCorner(block.outlineXZ, rect, out var corner))
                {
                    var arcCentre = corner + new Vector2(
                        corner.x < rect.center.x ? radius : -radius,
                        corner.y < rect.center.y ? radius : -radius);

                    sb.AppendLine("     trimmed corner at (" + F(corner.x) + ", " + F(corner.y) +
                                  ")  implied arc centre (" + F(arcCentre.x) + ", " + F(arcCentre.y) +
                                  ")  radius " + F(radius));

                    var min = float.MaxValue;
                    var max = 0f;
                    for (var p = 0; p < block.outlineXZ.Length; p++)
                    {
                        var d = Vector2.Distance(block.outlineXZ[p], arcCentre);
                        min = Mathf.Min(min, d);
                        max = Mathf.Max(max, d);
                    }

                    sb.AppendLine("     outline radius from that centre: min " + F(min) + "  max " + F(max) +
                                  "   (the corner arc should sit at " + F(radius) + ")");
                }
            }

            sb.AppendLine("  rounded count = " + shown + " of " + blocks.Count);
            sb.AppendLine();
        }

        /// <summary>
        ///     Finds which rect corner the outline has been trimmed away from: the corner whose nearest
        ///     outline point is furthest off. A square corner has an outline point right on it; a rounded one
        ///     has none within the fillet radius.
        /// </summary>
        private static bool TryFindTrimmedCorner(Vector2[] outline, Rect rect, out Vector2 corner)
        {
            corner = Vector2.zero;
            if (outline == null || outline.Length == 0)
                return false;

            var corners = new[]
            {
                new Vector2(rect.xMin, rect.yMin),
                new Vector2(rect.xMax, rect.yMin),
                new Vector2(rect.xMax, rect.yMax),
                new Vector2(rect.xMin, rect.yMax)
            };

            var worst = -1f;
            for (var c = 0; c < corners.Length; c++)
            {
                var nearest = float.MaxValue;
                for (var p = 0; p < outline.Length; p++)
                    nearest = Mathf.Min(nearest, Vector2.Distance(outline[p], corners[c]));

                if (nearest <= worst)
                    continue;

                worst = nearest;
                corner = corners[c];
            }

            return worst > 0.5f;
        }

        /// <summary>
        ///     Radius histogram of the SIDEWALK verts nearest a corner-arc centre, split by quadrant, which
        ///     is the direct comparison between one corner and another. A corner whose band is correct shows
        ///     its two edges at the lot line and the road edge; one that is not shows them somewhere else.
        /// </summary>
        private static void AppendCornerBlockOutline(StringBuilder sb, string label, Vector2 probeNear,
            Vector2 arcCentre, float expectedInnerRadius)
        {
            sb.AppendLine("CORNER BAND " + label);
            sb.AppendLine("  arc centre (" + F(arcCentre.x) + ", " + F(arcCentre.y) + ")  expected inner ring " +
                          F(expectedInnerRadius) + " m, outer ring " + F(expectedInnerRadius + 2.4f) + " m");

            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(CityJunctionBench.ScenePath);
            var band = CollectBandNear(scene, probeNear, 45f);
            sb.AppendLine("  band verts collected = " + band.Count);

            // Report the vertices CLOSEST TO THE ARC CENTRE directly, not just their histogram. If the
            // nearest vertex is far from the centre, the band does not pass near that corner at all -
            // which is a different fault from a band that passes at the wrong radius, and the two need
            // different fixes. The histogram alone cannot tell them apart.
            var ranked = new List<Vector2>(band);
            ranked.Sort((a, b) =>
                Vector2.Distance(a, arcCentre).CompareTo(Vector2.Distance(b, arcCentre)));

            sb.AppendLine("  five band verts nearest the arc centre:");
            for (var i = 0; i < ranked.Count && i < 5; i++)
            {
                sb.AppendLine("     (" + F(ranked[i].x) + ", " + F(ranked[i].y) + ")  radius " +
                              F(Vector2.Distance(ranked[i], arcCentre)));
            }

            var nearest = new SortedDictionary<int, int>();
            for (var i = 0; i < band.Count; i++)
            {
                var radius = Vector2.Distance(band[i], arcCentre);
                if (radius > 30f)
                    continue;
                var bucket = Mathf.FloorToInt(radius * 4f);
                nearest.TryGetValue(bucket, out var count);
                nearest[bucket] = count + 1;
            }

            if (nearest.Count == 0)
            {
                sb.AppendLine("  (no band verts within 45 m)");
                sb.AppendLine();
                return;
            }

            foreach (var pair in nearest)
            {
                var radius = pair.Key * 0.25f;
                var bar = new string('#', Mathf.Clamp(pair.Value / 3, 1, 55));
                sb.AppendLine("  " + radius.ToString("F2", CultureInfo.InvariantCulture).PadLeft(7) + " m " +
                              pair.Value.ToString(CultureInfo.InvariantCulture).PadLeft(6) + "   " + bar);
            }

            sb.AppendLine();
        }

        /// <summary>
        ///     Measures the BUILT asphalt around a corner and reports how far its vertices are from that
        ///     corner's arc centre.
        /// </summary>
        /// <remarks>
        ///     The decisive corner-to-corner comparison, and deliberately taken from the MESH rather than the
        ///     polylines. A corner polyline carries a straight lead-in and lead-out plus a blended arc, so a
        ///     circle fitted to the whole polyline describes neither. The mesh edge is what a player sees.
        ///     <para>
        ///         A corner built as a fillet of radius R reads a CONSTANT <c>R - halfWidth</c> from its arc
        ///         centre across the whole bend. A corner built as a straight chamfer cannot: a straight line
        ///         is not equidistant from a point, so its reading spreads.
        ///     </para>
        /// </remarks>
        public static void AppendAsphaltCornerProfile(StringBuilder sb, UnityEngine.SceneManagement.Scene scene,
            string label, Vector2 arcCentre, float radius)
        {
            var samples = CollectFolder(scene, ProceduralRoadNetworkNames.Asphalt);
            sb.AppendLine("ASPHALT CORNER " + label + "   arc centre (" + F(arcCentre.x) + ", " +
                          F(arcCentre.y) + ")  R=" + F(radius));
            sb.AppendLine("   (a fillet would read a CONSTANT " + F(radius - 5f) + " across the bend)");

            var nearby = new List<Vector2>();
            for (var i = 0; i < samples.Count; i++)
                if (Vector2.Distance(samples[i], arcCentre) < radius * 1.9f)
                    nearby.Add(samples[i]);

            if (nearby.Count < 8)
            {
                sb.AppendLine("   only " + nearby.Count + " verts near this centre - skipped");
                sb.AppendLine();
                return;
            }

            var buckets = new SortedDictionary<int, int>();
            for (var i = 0; i < nearby.Count; i++)
            {
                var bucket = Mathf.FloorToInt(Vector2.Distance(nearby[i], arcCentre) * 2f);
                buckets.TryGetValue(bucket, out var count);
                buckets[bucket] = count + 1;
            }

            sb.AppendLine("   verts within " + F(radius * 1.9f) + " m = " + nearby.Count);
            foreach (var pair in buckets)
            {
                var r = pair.Key * 0.5f;
                var bar = new string('#', Mathf.Clamp(pair.Value / 4, 1, 50));
                sb.AppendLine("     " + r.ToString("F1", CultureInfo.InvariantCulture).PadLeft(6) + " m " +
                              pair.Value.ToString(CultureInfo.InvariantCulture).PadLeft(6) + "   " + bar);
            }

            sb.AppendLine();
        }

        /// <summary>
        ///     For each corner, partitions the nearby asphalt vertices by WHICH ROAD they belong to, then
        ///     reports each road's angular span about the corner's arc centre.
        /// </summary>
        /// <remarks>
        ///     The histogram above shows both top and bottom corners carry a correct 23 m fillet edge, so the
        ///     shapes are not the difference. This says what IS: whether the corner is completed by a single
        ///     arc road spanning the whole quadrant, or by a chamfer that cuts across it. That is a
        ///     topological difference between the corners, which a radius measurement cannot see.
        /// </remarks>
        public static void AppendCornerArcSpans(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            string label, Vector2 arcCentre)
        {
            sb.AppendLine("CORNER ARC SPANS " + label + "   centre (" + F(arcCentre.x) + ", " +
                          F(arcCentre.y) + ")");

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var pts = road?.pointsXZ;
                if (pts == null || pts.Count < 2)
                    continue;

                // Only roads that actually come near this corner.
                var nearest = float.MaxValue;
                for (var i = 0; i < pts.Count; i++)
                    nearest = Mathf.Min(nearest, Vector2.Distance(pts[i], arcCentre));
                if (nearest > 45f)
                    continue;

                var onArc = 0;
                var minAngle = float.MaxValue;
                var maxAngle = float.MinValue;
                var minDist = float.MaxValue;
                var maxDist = 0f;

                for (var i = 0; i < pts.Count; i++)
                {
                    var offset = pts[i] - arcCentre;
                    var distance = offset.magnitude;
                    minDist = Mathf.Min(minDist, distance);
                    maxDist = Mathf.Max(maxDist, distance);

                    // Count only vertices sitting on the road edge arc, where the fillet would be.
                    if (Mathf.Abs(distance - 23f) > 0.75f)
                        continue;

                    onArc++;
                    var angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
                    minAngle = Mathf.Min(minAngle, angle);
                    maxAngle = Mathf.Max(maxAngle, angle);
                }

                sb.AppendLine("   road " + road.id.ToString("D4") + " " + road.roadClass.ToString().PadRight(8) +
                              " pts=" + pts.Count.ToString().PadLeft(3) +
                              " dist " + F(minDist).PadLeft(8) + ".." + F(maxDist).PadLeft(8) +
                              "  onEdgeArc=" + onArc.ToString().PadLeft(3) +
                              (onArc > 0
                                  ? "  angles " + F(minAngle) + ".." + F(maxAngle)
                                  : string.Empty));
            }

            sb.AppendLine();
        }

        private static List<Vector2> CollectFolder(UnityEngine.SceneManagement.Scene scene, string folderName)
        {
            var result = new List<Vector2>();
            foreach (var root in scene.GetRootGameObjects())
            {
                var folder = FindDeep(root.transform, folderName);
                if (folder == null)
                    continue;

                for (var c = 0; c < folder.childCount; c++)
                {
                    var child = folder.GetChild(c);
                    var filter = child.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null)
                        continue;

                    var verts = filter.sharedMesh.vertices;
                    var localToWorld = child.localToWorldMatrix;
                    for (var v = 0; v < verts.Length; v++)
                    {
                        var world = localToWorld.MultiplyPoint3x4(verts[v]);
                        result.Add(new Vector2(world.x, world.z));
                    }
                }

                return result;
            }

            return result;
        }
    }
}
#endif
