#if UNITY_EDITOR
// UmaGarmentCurvature.cs
// Lowers the clearance where the body bends sharply, which is the only place a single uniform offset has no answer.
//
// WHY. The shrinkwrap moves every vertex to "body surface + clearance" and 2.2 cm is right on a flat chest. In the
// armpit the surface folds back on itself inside a couple of centimetres, so an offset surface of 2.2 cm there
// self-intersects: neighbouring vertices are pushed to opposite walls of the crease and the triangles between them fold.
// That is the dark cavity and the surviving shards under the sleeve, and no amount of smoothing removes it while the
// target stays larger than the crease.
//
// HOW THE RADIUS IS MEASURED. Around each vertex's closest point the body's normal is sampled on a small ring. Where the
// normals turn TOWARD the centre of the ring the surface is concave and will self-intersect at a distance of about the
// local radius; the offset is then clamped to half that radius, never below a floor so the garment cannot end up inside
// the body. Convex regions - a shoulder, a knee - are left alone, because an offset surface expands cleanly outward
// there and tightening them would shrink the garment for no reason.
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Clamps the clearance to the local radius of curvature in concave creases.</summary>
    public static class UmaGarmentCurvature
    {
        /// <summary>Ring radius used to measure the local normal turn. Small enough to resolve an armpit, large enough to be stable.</summary>
        private const float SampleRadiusMetres = 0.02f;

        /// <summary>
        ///     An offset is clamped to this fraction of the local radius, which is where an offset surface stops folding.
        ///     0.5 left the armpit open enough for the body to show through the gap under the sleeve, so the crease is
        ///     drawn closer: at a 2 cm local radius this holds the cloth 6.4 mm off the skin instead of 10 mm.
        /// </summary>
        private const float RadiusFraction = 0.32f;

        /// <summary>Never draw a garment closer than this, however tight the crease.</summary>
        private const float FloorMetres = 0.004f;

        /// <summary>
        ///     Only creases tighter than this are clamped. MEASURED: clamping every concave region caught 2969 vertices -
        ///     the chest between the pectorals, the spine groove - and pulled the whole front in, which turned the shoulder
        ///     into a field of sharp creases. The armpit measures about a 2 cm radius, so 3 cm keeps it and releases
        ///     everything shallower back to the normal clearance.
        /// </summary>
        private const float DeepCreaseRadiusMetres = 0.03f;

        public sealed class Report
        {
            public int Clamped;
            public float TightestRadius;
            public float SmallestTarget;

            public string Describe() =>
                "curvature: clamped " + Clamped + " vert(s) in concave creases (tightest radius " +
                TightestRadius.ToString("F3") + " m, smallest target " + SmallestTarget.ToString("F3") + " m)";
        }

        /// <summary>Pulls crease vertices in to a curvature-limited offset. Leaves flat and convex regions untouched.</summary>
        public static Report Apply(
            Vector3[] moved, UmaBodySurfaceQuery query, float clearanceMetres, HashSet<int> excludedVertices = null)
        {
            var report = new Report { TightestRadius = float.MaxValue, SmallestTarget = clearanceMetres };
            if (moved == null || moved.Length == 0 || query == null || clearanceMetres <= 0f) return report;

            for (var i = 0; i < moved.Length; i++)
            {
                // A free edge is already handled by the boundary pass, which pulls the whole ring to one offset and
                // smooths it. Clamping the same vertex individually spikes it instead: a rim vertex has neighbours on
                // only one side, so nothing holds it to the ring.
                if (excludedVertices != null && excludedVertices.Contains(i)) continue;

                if (!query.TryClosest(moved[i], out var hit)) continue;

                // `target` is clamped up to FloorMetres, so a vertex already this close can never be clamped.
                // Deciding that here skips the four body queries LocalRadius would spend on it.
                if (Mathf.Abs(hit.SignedDistance) <= FloorMetres) continue;

                var normal = hit.Normal;
                if (normal.sqrMagnitude <= 1e-8f) continue;

                var radius = LocalRadius(hit.Point, normal, query);
                if (radius <= 0f || radius >= float.MaxValue) continue;
                if (radius > DeepCreaseRadiusMetres) continue;

                if (radius < report.TightestRadius) report.TightestRadius = radius;

                var target = Mathf.Clamp(radius * RadiusFraction, FloorMetres, clearanceMetres);
                if (target < report.SmallestTarget) report.SmallestTarget = target;

                var distance = Mathf.Abs(hit.SignedDistance);
                if (distance <= target) continue;

                // A vertex already inside the body is not a curvature case: writing it out to `target` along `away` would
                // move it deeper and report it as "clamped". The fit's own penetration pass owns those vertices.
                if (hit.SignedDistance < 0f) continue;

                var away = moved[i] - hit.Point;
                var direction = away.sqrMagnitude > 1e-12f ? away.normalized : normal;
                if (direction.sqrMagnitude <= 1e-8f) continue;

                moved[i] = hit.Point + direction * target;
                report.Clamped++;
            }

            if (report.TightestRadius >= float.MaxValue) report.TightestRadius = 0f;
            if (report.Clamped == 0) report.SmallestTarget = clearanceMetres;

            return report;
        }

        /// <summary>
        ///     Local radius of curvature, or 0 when the surface is convex or flat there. Four normal samples around the
        ///     point: if they converge toward it the surface is concave, and the turn per metre gives the radius.
        /// </summary>
        private static float LocalRadius(Vector3 point, Vector3 normal, UmaBodySurfaceQuery query)
        {
            var tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right);
            if (tangent.sqrMagnitude <= 1e-8f) return 0f;
            tangent.Normalize();

            var bitangent = Vector3.Cross(normal, tangent);

            var turn = 0f;
            var samples = 0;

            for (var k = 0; k < 4; k++)
            {
                var direction = k switch
                {
                    0 => tangent,
                    1 => -tangent,
                    2 => bitangent,
                    _ => -bitangent
                };

                var sample = point + direction * SampleRadiusMetres;
                if (!query.TryClosest(sample, out var neighbour)) continue;
                if (neighbour.Normal.sqrMagnitude <= 1e-8f) continue;

                // Concave when the normal rotates OPPOSITE to the direction we walked: the walls lean over the point.
                var convergence = Vector3.Dot(neighbour.Normal - normal, direction);
                if (convergence >= 0f) continue;

                var angle = Vector3.Angle(normal, neighbour.Normal);
                if (angle <= 0.5f) continue;

                turn += angle * Mathf.Deg2Rad;
                samples++;
            }

            if (samples == 0 || turn <= 0f) return 0f;

            var arcPerSample = SampleRadiusMetres;
            return arcPerSample * samples / turn;
        }
    }
}
#endif
