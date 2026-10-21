#if UNITY_EDITOR
// UmaGarmentNormals.cs
// Rebuilds a garment's vertex normals across POSITION, not across indices.
//
// WHY NOT Mesh.RecalculateNormals. That is what the fitted slot used, and on this mesh it is wrong by construction:
// Unity averages a corner's normal only with the other triangles that share its VERTEX INDEX, and the garment has one
// index per UV/normal corner - 4226 vertices at ~1500 positions - so every corner keeps its own triangle's face normal.
// The result is a perfectly flat-shaded surface wearing sharp facets that look like torn geometry: on the worn render it
// reads as crumpled foil across the shoulder and chest, and it is the reason three rounds of geometry fixes did not
// change that appearance. Nothing was torn; the shading was.
//
// Averaging over positions gives each point ONE normal shared by all of its copies, which is what a smooth surface needs
// and what a UV seam specifically wants - the two sides of a seam then shade continuously while keeping their separate
// UVs.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Rebuilds smooth vertex normals that ignore UV splitting.</summary>
    public static class UmaGarmentNormals
    {
        /// <summary>
        ///     Passes of normal-field smoothing over the position graph. MEASURED on the shipped slot: only 12 triangles
        ///     were flat-shaded, but 3385 of 5999 had more than 12 degrees between their corner normals and the worst was
        ///     173 - which is not curvature, it is local disagreement. On a coarse, folded mesh a per-position average
        ///     still inherits every facet edge, and those edges are exactly what the worn render shows as hard creases
        ///     across the shoulder. Smoothing the normals themselves is a shading-only repair: it cannot move a vertex,
        ///     so it cannot reopen the fit.
        /// </summary>
        private const int NormalSmoothingPasses = 4;

        /// <summary>How much of a position's own normal survives each pass, against its neighbours' mean.</summary>
        private const float SelfWeight = 0.5f;

        /// <summary>
        ///     Area-weighted average of every triangle touching a position, written to every copy of it. Area weighting is
        ///     what keeps a dense fan of small triangles from outvoting one large one.
        /// </summary>
        public static Vector3[] Smooth(Vector3[] vertices, int[] triangles)
        {
            if (vertices == null || vertices.Length == 0) return System.Array.Empty<Vector3>();

            var normals = new Vector3[vertices.Length];
            if (triangles == null || triangles.Length < 3)
            {
                for (var i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
                return normals;
            }

            var groups = UmaPositionGroups.Build(
                vertices, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);

            var accumulated = new Vector3[groupCount];

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = triangles[t];
                var b = triangles[t + 1];
                var c = triangles[t + 2];

                if (a < 0 || b < 0 || c < 0) continue;
                if (a >= vertices.Length || b >= vertices.Length || c >= vertices.Length) continue;

                // The cross product's LENGTH is twice the triangle's area, so adding it unnormalised IS the area weight.
                var face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (face.sqrMagnitude <= 0f) continue;

                accumulated[groups[a]] += face;
                accumulated[groups[b]] += face;
                accumulated[groups[c]] += face;
            }

            for (var g = 0; g < groupCount; g++)
                accumulated[g] = accumulated[g].sqrMagnitude > 1e-12f ? accumulated[g].normalized : Vector3.up;

            SmoothField(accumulated, triangles, groups, groupCount);

            for (var v = 0; v < normals.Length; v++) normals[v] = accumulated[groups[v]];

            return normals;
        }

        /// <summary>Blends each position's normal with its neighbours', renormalising so the field stays unit length.</summary>
        private static void SmoothField(Vector3[] field, int[] triangles, int[] groups, int groupCount)
        {
            var neighbours = new List<int>[groupCount];
            for (var g = 0; g < groupCount; g++) neighbours[g] = new List<int>(6);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var ga = groups[triangles[t]];
                var gb = groups[triangles[t + 1]];
                var gc = groups[triangles[t + 2]];

                Link(neighbours, ga, gb);
                Link(neighbours, gb, gc);
                Link(neighbours, gc, ga);
            }

            var scratch = new Vector3[groupCount];

            for (var pass = 0; pass < NormalSmoothingPasses; pass++)
            {
                for (var g = 0; g < groupCount; g++)
                {
                    var list = neighbours[g];
                    if (list.Count == 0)
                    {
                        scratch[g] = field[g];
                        continue;
                    }

                    var sum = Vector3.zero;
                    for (var i = 0; i < list.Count; i++) sum += field[list[i]];

                    var blended = field[g] * SelfWeight + sum / list.Count * (1f - SelfWeight);
                    scratch[g] = blended.sqrMagnitude > 1e-12f ? blended.normalized : field[g];
                }

                System.Array.Copy(scratch, field, groupCount);
            }
        }

        private static void Link(List<int>[] neighbours, int a, int b)
        {
            if (a == b) return;
            if (!neighbours[a].Contains(b)) neighbours[a].Add(b);
            if (!neighbours[b].Contains(a)) neighbours[b].Add(a);
        }

        /// <summary>Counts positions whose averaged normal opposes the triangle normal, i.e. inverted winding.</summary>
        public static int CountInverted(Vector3[] vertices, Vector3[] normals, int[] triangles)
        {
            if (vertices == null || normals == null || triangles == null) return 0;

            var inverted = 0;
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = triangles[t];
                var b = triangles[t + 1];
                var c = triangles[t + 2];

                if (a >= vertices.Length || b >= vertices.Length || c >= vertices.Length) continue;

                var face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (face.sqrMagnitude <= 0f) continue;

                var corner = normals[a] + normals[b] + normals[c];
                if (Vector3.Dot(face, corner) < 0f) inverted++;
            }

            return inverted;
        }
    }
}
#endif
