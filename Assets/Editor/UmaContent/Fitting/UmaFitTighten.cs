#if UNITY_EDITOR
// UmaFitTighten.cs
// Pulls a loose garment in toward the body, so it stops being a tent hanging 6 cm off the chest.
//
// WHY THIS IS A SEPARATE PASS AND NOT PART OF CLEARANCE. Clearance only ever pushes OUT, because its job is to stop a
// vertex being inside the body. Nothing in the pipeline ever pulled a garment IN, so the authored shape survived
// untouched - measured on the Meshy T-shirt after placement: mean distance to the body surface 6.25 cm, with 1302 of
// 4226 vertices more than 9 cm off. A T-shirt standing 6 cm proud of the chest is why the pose test still tore: loose
// material under a raised arm has to stretch somewhere, and 40 of the 74 remaining tears were in the sleeves.
//
// WHY THE DISPLACEMENT IS SMOOTHED BEFORE IT IS APPLIED. This is the third time a per-vertex displacement has damaged
// this mesh, so the lesson is now a rule rather than a caution: a field that varies per vertex tears the surface at
// every place the nearest body part flips (armpit, under the jaw), because neighbouring vertices get very different
// corrections. Smoothing the FIELD over the mesh graph first turns it into something a surface can absorb, and the
// clearance pass runs again afterwards to catch anything the pull left inside.
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Shrinks the gap between a fitted garment and the body, without flattening it onto the skin.</summary>
    public static class UmaFitTighten
    {
        /// <summary>
        ///     Smoothing passes applied to the inward displacement field. Three is enough to remove the per-vertex
        ///     spikes at region boundaries while keeping the pull local to where it is needed.
        /// </summary>
        private const int SmoothPasses = 3;

        /// <summary>How much of a vertex's own correction survives one smoothing pass.</summary>
        private const float SelfWeight = 0.5f;

        /// <summary>
        ///     Moves every vertex further than <paramref name="maxOffsetMetres" /> from the body surface back to that
        ///     offset, along the direction to its closest surface point. Vertices already inside the offset are left
        ///     untouched, so authored drape that is already tight survives.
        /// </summary>
        public static int Tighten(
            Vector3[] vertices,
            UmaBodySurfaceQuery query,
            float maxOffsetMetres,
            UmaVertexNeighbours graph)
        {
            if (vertices == null || vertices.Length == 0 || query == null || maxOffsetMetres <= 0f) return 0;

            var displacement = new Vector3[vertices.Length];
            var touched = 0;

            for (var i = 0; i < vertices.Length; i++)
            {
                if (!query.TryClosest(vertices[i], out var hit)) continue;

                var distance = hit.SignedDistance;
                if (distance <= maxOffsetMetres) continue;

                var excess = distance - maxOffsetMetres;
                var toSurface = hit.Point - vertices[i];
                if (toSurface.sqrMagnitude < 1e-12f) continue;

                displacement[i] = toSurface.normalized * excess;
                touched++;
            }

            if (touched == 0) return 0;

            graph?.Smooth(displacement, SmoothPasses, SelfWeight);

            for (var i = 0; i < vertices.Length; i++)
            {
                if (displacement[i].sqrMagnitude <= 0f) continue;
                vertices[i] += displacement[i];
            }

            return touched;
        }
    }
}
#endif
