#if UNITY_EDITOR
// UmaGarmentWinding.cs
// Flips triangles whose winding ends up facing INTO the body, so the last dark notches on a rim render as fabric.
//
// WHY THIS IS A WINDING FIX AND NOT A GEOMETRY FIX. A triangle whose front faces the body is culled from the outside and
// its back is unlit, which reads as a small black notch exactly one triangle wide - the row of dark specks along the
// sleeve rim on the worn render. Moving vertices cannot repair that: the surface is where it should be, the triangle is
// simply wound the other way. Flipping two of its indices is the whole fix, and it is only safe because the reference is
// the BODY's outward normal, which the garment does not influence - the garment's own normals would agree with the fold.
//
// A threshold is required: a triangle nearly edge-on to the body (dot near zero) says nothing about which way it should
// face, so only clearly inverted ones are touched.
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Repairs triangle winding against the body's outward direction.</summary>
    public static class UmaGarmentWinding
    {
        /// <summary>
        ///     Only triangles clearly facing the body are flipped. At -0.15 the test still catches a fold that is 8 degrees
        ///     past edge-on while leaving genuinely ambiguous slivers alone.
        /// </summary>
        private const float FlipBelowDot = -0.15f;

        /// <summary>
        ///     Rewinds <paramref name="triangles" /> in place where it disagrees with the body. Returns how many were
        ///     flipped; the caller must write the array back to the mesh, because <c>Mesh.triangles</c> hands out a copy.
        /// </summary>
        public static int Fix(Vector3[] vertices, int[] triangles, UmaBodySurfaceQuery query)
        {
            if (vertices == null || triangles == null || query == null) return 0;

            var flipped = 0;

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = triangles[t];
                var b = triangles[t + 1];
                var c = triangles[t + 2];

                if (a >= vertices.Length || b >= vertices.Length || c >= vertices.Length) continue;

                var face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (face.sqrMagnitude <= 1e-12f) continue;

                var centroid = (vertices[a] + vertices[b] + vertices[c]) / 3f;
                if (!query.TryClosest(centroid, out var hit)) continue;
                if (hit.Normal.sqrMagnitude <= 1e-8f) continue;

                if (Vector3.Dot(face.normalized, hit.Normal) >= FlipBelowDot) continue;

                triangles[t + 1] = c;
                triangles[t + 2] = b;
                flipped++;
            }

            return flipped;
        }
    }
}
#endif
