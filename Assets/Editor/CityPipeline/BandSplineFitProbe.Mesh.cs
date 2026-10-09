#if UNITY_EDITOR
// BandSplineFitProbe.Mesh.cs
// The built-mesh half of BandSplineFitProbe: what the sidewalk meshes actually measure against the
// road's corner arcs, and the layout arithmetic those corners were supposed to come from.
//
// Split from BandSplineFitProbe.cs so no one file carries the whole job.

using System.Collections.Generic;
using System.Globalization;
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
        ///     Distance from each built sidewalk vertex to each of the four corner arc centres, reported as a
        ///     radius. If the band follows the road these cluster tightly at the block's lot line; a wide
        ///     spread means the band's corner is not a circle about the road's centre at all.
        /// </summary>
        private static void AppendSidewalkCornerProfile(StringBuilder sb, UnityEngine.SceneManagement.Scene scene)
        {
            sb.AppendLine("=== BUILT SIDEWALK VERTEX RADII ABOUT EACH CORNER ARC CENTRE ===");
            var corners = new[]
            {
                ("BOTTOM-LEFT ", new Vector2(-188f, -220f)),
                ("BOTTOM-RIGHT", new Vector2(188f, -220f)),
                ("TOP-RIGHT   ", new Vector2(188f, 188f)),
                ("TOP-LEFT    ", new Vector2(-188f, 188f))
            };

            var vertices = new List<Vector2>();
            foreach (var root in scene.GetRootGameObjects())
            {
                var folder = FindDeep(root.transform, ProceduralRoadNetworkNames.Sidewalks);
                if (folder != null)
                    CollectVertices(folder, vertices);
            }

            sb.AppendLine("  sidewalk vertices = " + vertices.Count);
            if (vertices.Count == 0)
            {
                sb.AppendLine();
                return;
            }

            for (var c = 0; c < corners.Length; c++)
            {
                var centre = corners[c].Item2;
                var radii = new List<float>();
                for (var v = 0; v < vertices.Count; v++)
                {
                    var radius = Vector2.Distance(vertices[v], centre);
                    if (radius < 60f)
                        radii.Add(radius);
                }

                radii.Sort();
                sb.AppendLine("  " + corners[c].Item1 + " centre (" + Pad(centre.x) + ", " + Pad(centre.y) +
                              ")   vertices within 60 m = " + radii.Count);
                if (radii.Count == 0)
                    continue;

                sb.AppendLine("      radius min " + Pad(radii[0]) + "  p25 " + Pad(Percentile(radii, 0.25f)) +
                              "  median " + Pad(Percentile(radii, 0.5f)) + "  p75 " +
                              Pad(Percentile(radii, 0.75f)) + "  max " + Pad(radii[radii.Count - 1]));
            }

            sb.AppendLine();
        }

        private static float Percentile(List<float> sorted, float fraction)
        {
            if (sorted.Count == 0)
                return 0f;
            var index = Mathf.Clamp(Mathf.RoundToInt(fraction * (sorted.Count - 1)), 0, sorted.Count - 1);
            return sorted[index];
        }

        /// <summary>
        ///     The band's own corner, isolated to the road corridor: a narrow radial window about the ring's
        ///     corner arc centre that only sidewalk running along the road can occupy.
        /// </summary>
        /// <remarks>
        ///     Wider windows catch block interiors and other streets, which is why an aggregate over 60 m once
        ///     reported a 12.6 m minimum that had nothing to do with the band. Every vertex in THIS window is
        ///     kerb, at both corners, so the two corners can be compared directly.
        /// </remarks>
        private static void AppendCornerCurbProfile(StringBuilder sb, UnityEngine.SceneManagement.Scene scene)
        {
            sb.AppendLine("=== BAND VERTICES IN THE ROAD CORRIDOR (the kerb only) ===");
            var sidewalk = new List<Vector2>();
            foreach (var root in scene.GetRootGameObjects())
            {
                var folder = FindDeep(root.transform, ProceduralRoadNetworkNames.Sidewalks);
                if (folder != null)
                    CollectVertices(folder, sidewalk);
            }

            sb.AppendLine("  sidewalk vertices = " + sidewalk.Count + "   corridor = radius " +
                          Pad(CorridorInnerLimit) + " .. " + Pad(CorridorOuterLimit) + " about each corner");
            if (sidewalk.Count == 0)
            {
                sb.AppendLine();
                return;
            }

            var corners = new[]
            {
                ("BOTTOM-LEFT ", -188f, -220f, 2),
                ("BOTTOM-RIGHT", 188f, -220f, 3),
                ("TOP-RIGHT   ", 188f, 188f, 0),
                ("TOP-LEFT    ", -188f, 188f, 1)
            };

            sb.AppendLine();
            for (var c = 0; c < corners.Length; c++)
            {
                var centre = new Vector2(corners[c].Item2, corners[c].Item3);
                var quadrant = corners[c].Item4;
                var radii = new List<float>();
                for (var v = 0; v < sidewalk.Count; v++)
                {
                    var offset = sidewalk[v] - centre;
                    var radius = offset.magnitude;
                    if (radius < CorridorInnerLimit || radius > CorridorOuterLimit)
                        continue;

                    var angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
                    if (angle < 0f)
                        angle += 360f;
                    if (Mathf.FloorToInt(angle / 90f) != quadrant)
                        continue;

                    radii.Add(radius);
                }

                radii.Sort();
                sb.AppendLine("  " + corners[c].Item1 + " centre (" + Pad(centre.x) + ", " + Pad(centre.y) +
                              ")   kerb vertices = " + radii.Count);
                if (radii.Count == 0)
                    continue;

                sb.AppendLine("      radius min " + Pad(radii[0]) + "  p25 " + Pad(Percentile(radii, 0.25f)) +
                              "  median " + Pad(Percentile(radii, 0.5f)) + "  p75 " +
                              Pad(Percentile(radii, 0.75f)) + "  max " + Pad(radii[radii.Count - 1]));
                sb.AppendLine("      a band hugging the road spans " + Pad(LotLineRadius) + " (lot line) to " +
                              Pad(RoadEdgeRadius) + " (road edge)");
            }

            sb.AppendLine();
        }

        /// <summary>
        ///     Fits the BUILT band's own corner arc at each corner, from the mesh, and reports the radius from
        ///     the road's corner arc centre per degree of the sweep. This is the measurement the whole
        ///     question reduces to, and it is per degree because a bare average hides a corner that is right
        ///     at one end of the bend and wrong at the other.
        /// </summary>
        private static void AppendCornerGapProfile(StringBuilder sb, UnityEngine.SceneManagement.Scene scene)
        {
            sb.AppendLine("=== BUILT BAND CORNER ARCS, PER DEGREE, ABOUT THE ROAD'S ARC CENTRE ===");
            var sidewalk = new List<Vector2>();
            foreach (var root in scene.GetRootGameObjects())
            {
                var folder = FindDeep(root.transform, ProceduralRoadNetworkNames.Sidewalks);
                if (folder != null)
                    CollectVertices(folder, sidewalk);
            }

            sb.AppendLine("  sidewalk vertices = " + sidewalk.Count);
            if (sidewalk.Count == 0)
            {
                sb.AppendLine();
                return;
            }

            var corners = new[]
            {
                ("BOTTOM-LEFT ", -188f, -220f, 2),
                ("BOTTOM-RIGHT", 188f, -220f, 3),
                ("TOP-RIGHT   ", 188f, 188f, 0),
                ("TOP-LEFT    ", -188f, 188f, 1)
            };

            sb.AppendLine();
            for (var c = 0; c < corners.Length; c++)
            {
                AppendCornerArcFit(sb, corners[c].Item1, sidewalk,
                    new Vector2(corners[c].Item2, corners[c].Item3), corners[c].Item4);
            }

            sb.AppendLine();
        }

        private static void AppendCornerArcFit(StringBuilder sb, string name, List<Vector2> vertices,
            Vector2 roadCentre, int quadrant)
        {
            sb.AppendLine("  " + name + "  road arc centre (" + Pad(roadCentre.x) + ", " + Pad(roadCentre.y) +
                          ")  road edge R=" + Pad(RoadEdgeRadius) + "  lot line R=" + Pad(LotLineRadius));

            var samples = new List<(float Angle, float Radius)>();
            for (var v = 0; v < vertices.Count; v++)
            {
                var offset = vertices[v] - roadCentre;
                var radius = offset.magnitude;
                if (radius < CornerInnerLimit || radius > CornerOuterLimit)
                    continue;

                var angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
                if (angle < 0f)
                    angle += 360f;
                if (Mathf.FloorToInt(angle / 90f) != quadrant)
                    continue;

                samples.Add((angle, radius));
            }

            if (samples.Count == 0)
            {
                sb.AppendLine("      no band vertices in this corner's sweep");
                return;
            }

            samples.Sort((a, b) => a.Angle.CompareTo(b.Angle));

            var minRadius = float.MaxValue;
            var maxRadius = 0f;
            var lastDegree = -1;
            var degreeMin = float.MaxValue;
            var degreeMax = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                var degree = Mathf.FloorToInt(samples[i].Angle);
                if (lastDegree >= 0 && degree != lastDegree)
                {
                    sb.AppendLine("      " + lastDegree.ToString("D3") + " deg   R " + Pad(degreeMin) + " .. " +
                                  Pad(degreeMax));
                    degreeMin = float.MaxValue;
                    degreeMax = 0f;
                }

                degreeMin = Mathf.Min(degreeMin, samples[i].Radius);
                degreeMax = Mathf.Max(degreeMax, samples[i].Radius);
                minRadius = Mathf.Min(minRadius, samples[i].Radius);
                maxRadius = Mathf.Max(maxRadius, samples[i].Radius);
                lastDegree = degree;
            }

            if (lastDegree >= 0)
                sb.AppendLine("      " + lastDegree.ToString("D3") + " deg   R " + Pad(degreeMin) + " .. " +
                              Pad(degreeMax));

            sb.AppendLine("      overall radius " + Pad(minRadius) + " .. " + Pad(maxRadius) + "  over " +
                          samples.Count + " vertices   (a concentric corner holds one value)");
        }

        private static void CollectVertices(Transform folder, List<Vector2> into)
        {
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
                    into.Add(new Vector2(world.x, world.z));
                }
            }
        }
    }
}
#endif
