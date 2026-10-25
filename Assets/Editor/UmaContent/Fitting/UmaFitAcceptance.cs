#if UNITY_EDITOR
// UmaFitAcceptance.cs
// Decides whether a fitted garment is acceptable from GEOMETRY, not from a picture.
//
// WHY THIS EXISTS. The only judgement this pipeline had for a while was a colour threshold over a render - "count
// skin-toned pixels in a box over the shoulder". It worked by accident: the garment's overlay was a neutral 4x4 flat
// texture, so fabric read as grey and skin stood out. The moment the overlay carried the authored albedo (warm white,
// with fabric shading), the test started counting LIT FABRIC as skin. The same build then measured 185, 299, 329, 198
// and 252 "skin pixels" across a clearance sweep with no usable ordering, and the visually cleanest run scored worse
// than a visibly worse one. A metric whose answer depends on the lighting of the material it is measuring cannot decide
// anything, so judgement moves here, where every number is a distance in metres on the mesh itself.
//
// FIVE FAILURES, each of which has happened in this pipeline, each measured against the body surface:
//
//   penetration  a vertex inside the body            -> the body shows through the cloth
//   suspension   a vertex far above the surface      -> a push pass flung it (one chord fix moved a vertex 18 cm)
//   chord        all corners outside, cloth between  -> the cloth cuts through the skin; measured 4.76 cm at the
//                them inside                          armpit, which is what "the armpit is showing body" was
//   inverted     a triangle facing into the body     -> a fold; the garment's OWN normals agree with a fold, so the
//                                                       body's outward normal is the only valid reference
//   coverage     body surface with no cloth over it  -> a genuine hole; the distance from the uncovered body point to
//                                                       the nearest cloth reads as the opening's radius
//
// The thresholds are limits, not opinions, and each is set from a measured baseline recorded in
// docs/uma-garment-fitting.md. Every metric is REPORTED whether it passes or not, so a run made before the thresholds
// were tuned is still comparable afterwards.
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Judges a fitted garment by measuring it against the body surface it is meant to cover.</summary>
    public static partial class UmaFitAcceptance
    {
        /// <summary>Per-metric pass limits. Two presets, differing only in how much slop they tolerate.</summary>
        public sealed class Limits
        {
            public float PenetrationToleranceMetres { get; set; } = 0.002f;
            public float PenetrationFraction { get; set; } = 0.005f;
            public float MaxPenetrationMetres { get; set; } = 0.008f;

            public float SuspensionSlackMetres { get; set; } = 0.06f;
            public float SuspensionFraction { get; set; } = 0.01f;

            public float ChordDepthMetres { get; set; } = 0.004f;
            public float ChordFraction { get; set; } = 0.0075f;

            /// <summary>
            ///     Edge length above which a triangle counts as wide for the chord split. Matches
            ///     <c>UmaGarmentChord.MaxTriangleEdgeMetres</c>, so "wide" here means "the fit's chord pass skipped it".
            /// </summary>
            public float WideTriangleMetres { get; set; } = 0.08f;

            /// <summary>
            ///     How far a triangle's furthest corner may stand from the body and still be judged for folds. Beyond
            ///     it a vertex's nearest-surface normal stops describing the surface under the triangle, so the
            ///     exclusion is real - but it is a DOMAIN, not a tolerance: it used to be the literal 0.10 inside
            ///     <c>TrianglePass</c>, outside every threshold, so a garment that legitimately stands off (the
            ///     Relaxed preset exists for "a back-pack or a cape") had folds judged on none of the region that
            ///     stands off, and no caller could widen it.
            /// </summary>
            public float FoldDomainMetres { get; set; } = 0.10f;

            public float InvertedDot { get; set; } = -0.2f;
            public float InvertedFraction { get; set; } = 0.005f;

            public float StretchFactor { get; set; } = 6f;

            /// <summary>
            ///     How much longer than the longest edge of the mesh the fit was given the longest edge may become. A fit
            ///     MOVES vertices, so it may legitimately lengthen an edge; what this rejects is a fit that creates a
            ///     spike, and a spike is a multiple rather than a percentage. Counting "edges over N x median" instead
            ///     would mostly measure the decimator's anisotropy, so that count is reported but not gated.
            /// </summary>
            public float StretchGrowth { get; set; } = 1.5f;

            public float CoverageReachMetres { get; set; } = 0.08f;
            public float CoverageGapMetres { get; set; } = 0.025f;

            public static Limits For(UmaFitQuality quality)
            {
                if (quality != UmaFitQuality.Relaxed) return new Limits();

                // A back-pack or a cape stands well off the body on purpose, so the same geometry is acceptable and
                // the coverage test cannot demand a tight shell around every body point.
                return new Limits
                {
                    PenetrationToleranceMetres = 0.006f,
                    PenetrationFraction = 0.02f,
                    MaxPenetrationMetres = 0.02f,
                    SuspensionSlackMetres = 0.10f,
                    SuspensionFraction = 0.03f,
                    ChordDepthMetres = 0.008f,
                    ChordFraction = 0.02f,
                    FoldDomainMetres = 0.25f,
                    InvertedDot = -0.35f,
                    InvertedFraction = 0.02f,
                    StretchFactor = 8f,
                    StretchGrowth = 2f,
                    CoverageGapMetres = 0.045f,
                };
            }
        }


        /// <summary>
        ///     Measures a garment against a body. <paramref name="query" /> may be null and is then built here;
        ///     <paramref name="referenceLongestEdgeMetres" /> is the longest edge of the mesh BEFORE the fit, which is
        ///     what turns "a long edge exists" into "the fit made it long".
        /// </summary>
        public static Result Analyze(
            Vector3[] vertices,
            int[] triangles,
            UmaBodyReference body,
            UmaBodySurfaceQuery query,
            float clearanceMetres,
            UmaFitQuality quality,
            float referenceLongestEdgeMetres = 0f,
            Limits limits = null)
        {
            // The thresholds come from the preset unless the caller supplies its own, which is the only way to
            // widen a DOMAIN such as FoldDomainMetres for an item that stands off the body by design.
            limits ??= Limits.For(quality);
            var result = new Result
            {
                VertexCount = vertices?.Length ?? 0,
                TriangleCount = (triangles?.Length ?? 0) / 3,
                ReferenceLongestEdgeMetres = referenceLongestEdgeMetres,
                StretchFactor = limits.StretchFactor
            };

            if (vertices == null || vertices.Length == 0 || triangles == null || triangles.Length < 3)
            {
                result.Failures.Add("no geometry to measure");
                return result;
            }

            if (body == null || body.Vertices.Length == 0)
            {
                result.Failures.Add("no body reference to measure against");
                return result;
            }

            query ??= UmaBodySurfaceQuery.Build(body);

            // One nearest-surface pass, reused by every metric below. The body query is a grid walk and by far the
            // most expensive thing here, so no metric is allowed to re-query a vertex.
            var signed = new float[vertices.Length];
            var distance = new float[vertices.Length];
            var outward = new Vector3[vertices.Length];
            NearestPass(vertices, query, signed, distance, outward);

            DistanceLimits(signed, distance, clearanceMetres, limits, result);
            ChordPass(vertices, triangles, query, signed, distance, limits, result);
            TrianglePass(vertices, triangles, distance, outward, limits, result);
            EdgePass(vertices, triangles, limits, result);
            CoveragePass(vertices, triangles, body, query, limits, result);

            Judge(result, limits);
            return result;
        }

        /// <summary>
        ///     Fills the signed and unsigned distance of every vertex to the body surface, plus the body's outward
        ///     direction there. A vertex with no hit at all is recorded as penetrating: "nothing nearby" on a garment
        ///     is not a pass. The reading is made once in <see cref="UmaBodySurfaceQuery.ClosestOrUnresolved" />, so
        ///     the fit reports the same empty result the same way.
        /// </summary>
        private static void NearestPass(
            Vector3[] vertices, UmaBodySurfaceQuery query, float[] signed, float[] distance, Vector3[] outward)
        {
            for (var v = 0; v < vertices.Length; v++)
            {
                var hit = query.ClosestOrUnresolved(vertices[v]);
                signed[v] = hit.SignedDistance;
                distance[v] = hit.Distance;
                outward[v] = hit.Normal;
            }
        }

        private static void DistanceLimits(
            float[] signed, float[] distance, float clearanceMetres, Limits limits, Result result)
        {
            for (var v = 0; v < signed.Length; v++)
            {
                if (signed[v] < -limits.PenetrationToleranceMetres)
                {
                    result.Penetrating++;
                    var depth = -signed[v];
                    if (depth > result.MaxPenetrationMetres) result.MaxPenetrationMetres = depth;
                    continue;
                }

                // The fit deliberately leaves cloth standing off the body: on the shell everywhere, and up to
                // ArmClearanceFactor x further under the arm. Suspension therefore starts only where even that leaves
                // the surface behind - it is the signature of a push pass that overshot, not of a loose garment.
                var ceiling = clearanceMetres + limits.SuspensionSlackMetres;
                if (distance[v] <= ceiling) continue;

                result.Suspended++;
                var excess = distance[v] - ceiling;
                if (excess > result.MaxSuspensionMetres) result.MaxSuspensionMetres = excess;
            }
        }

        /// <summary>
        ///     A chord is cloth spanning a concavity: all three corners outside the body, the triangle between them
        ///     cutting through it. Four samples per triangle, because a centroid-only test misses them on the ~10 cm
        ///     facets this mesh carries at the sleeve/torso junction - the same reason the fit's own chord pass
        ///     samples four points.
        /// </summary>
        private static void ChordPass(
            Vector3[] vertices, int[] triangles, UmaBodySurfaceQuery query, float[] signed, float[] distance,
            Limits limits, Result result)
        {
            var triangleCount = triangles.Length / 3;
            var chordEdges = new List<float>();
            for (var t = 0; t < triangleCount; t++)
            {
                var a = triangles[t * 3];
                var b = triangles[t * 3 + 1];
                var c = triangles[t * 3 + 2];

                var longest = LongestEdge(vertices[a], vertices[b], vertices[c]);

                // A safe skip, not a heuristic: distance-to-a-surface is 1-Lipschitz, so a triangle whose nearest
                // corner is already farther from the body than its own longest edge cannot touch the body.
                var nearestCorner = Mathf.Min(distance[a], Mathf.Min(distance[b], distance[c]));
                if (nearestCorner - longest > 0f) continue;

                // A corner already inside is reported as penetration; counting the triangle twice would double-count.
                if (Penetrates(signed, a, limits) || Penetrates(signed, b, limits) || Penetrates(signed, c, limits))
                    continue;

                // ALL FOUR SAMPLES, KEEPING THE DEEPEST. The loop used to stop at the first sample under the
                // threshold, so `depth` and `deepestAt` described whichever tripped first - sample 0 is the
                // centroid, so a chord 20 mm deep at an edge was reported as the centroid's 5 mm. The figure is
                // documented and printed as "deepest", and it feeds MaxChordDepthMetres and the worst point.
                var deepestSigned = float.MaxValue;
                var deepestAt = Vector3.zero;
                for (var s = 0; s < 4; s++)
                {
                    var sample = ChordSample(vertices, a, b, c, s);
                    if (!query.TryClosest(sample, out var hit)) continue;
                    if (hit.SignedDistance >= deepestSigned) continue;

                    deepestSigned = hit.SignedDistance;
                    deepestAt = sample;
                }

                if (deepestSigned > -limits.ChordDepthMetres) continue;

                var depth = -deepestSigned;

                result.ChordTriangles++;
                if (longest > limits.WideTriangleMetres) result.ChordWide++;
                chordEdges.Add(longest);
                if (longest > result.ChordMaxEdgeMetres) result.ChordMaxEdgeMetres = longest;
                result.ChordBoundsMin = Vector3.Min(result.ChordBoundsMin, deepestAt);
                result.ChordBoundsMax = Vector3.Max(result.ChordBoundsMax, deepestAt);

                if (depth > result.MaxChordDepthMetres)
                {
                    result.MaxChordDepthMetres = depth;
                    result.WorstChordPoint = deepestAt;
                }
            }

            if (chordEdges.Count == 0) return;

            chordEdges.Sort();
            result.ChordMedianEdgeMetres = chordEdges[chordEdges.Count / 2];
        }

        private static bool Penetrates(float[] signed, int vertex, Limits limits) =>
            signed[vertex] < -limits.PenetrationToleranceMetres;

        private static Vector3 ChordSample(Vector3[] vertices, int a, int b, int c, int sample)
        {
            var pa = vertices[a];
            var pb = vertices[b];
            var pc = vertices[c];
            switch (sample)
            {
                case 0: return (pa + pb + pc) / 3f;
                case 1: return (pa + pb) * 0.5f;
                case 2: return (pb + pc) * 0.5f;
                default: return (pc + pa) * 0.5f;
            }
        }

        /// <summary>
        ///     Folds and degenerate triangles. The reference is the BODY's outward normal averaged over the corners: a
        ///     folded triangle's own normal agrees with the fold, so using it would pass every fold. A triangle whose
        ///     corners stand farther than <c>limits.FoldDomainMetres</c> from the body is not judged, because their
        ///     nearest-surface normals do not describe the surface underneath it - so this count covers only the
        ///     near-body region, and an item that stands off by design needs that domain widened.
        /// </summary>
        private static void TrianglePass(
            Vector3[] vertices, int[] triangles, float[] distance, Vector3[] outward, Limits limits, Result result)
        {
            var triangleCount = triangles.Length / 3;
            for (var t = 0; t < triangleCount; t++)
            {
                var a = triangles[t * 3];
                var b = triangles[t * 3 + 1];
                var c = triangles[t * 3 + 2];

                var pa = vertices[a];
                var pb = vertices[b];
                var pc = vertices[c];

                var normal = Vector3.Cross(pb - pa, pc - pa);
                if (normal.magnitude * 0.5f < 1e-7f) result.Slivers++;

                if (Mathf.Max(distance[a], Mathf.Max(distance[b], distance[c])) > limits.FoldDomainMetres) continue;
                if (normal.sqrMagnitude < 1e-12f) continue;

                var reference = outward[a] + outward[b] + outward[c];
                if (reference.sqrMagnitude < 1e-12f) continue;

                if (Vector3.Dot(normal.normalized, reference.normalized) >= limits.InvertedDot) continue;
                result.InvertedTriangles++;
            }
        }

        private static void EdgePass(Vector3[] vertices, int[] triangles, Limits limits, Result result)
        {
            var triangleCount = triangles.Length / 3;
            if (triangleCount == 0) return;

            var lengths = new List<float>(triangleCount * 3);
            for (var t = 0; t < triangleCount; t++)
            {
                var a = triangles[t * 3];
                var b = triangles[t * 3 + 1];
                var c = triangles[t * 3 + 2];
                lengths.Add(Vector3.Distance(vertices[a], vertices[b]));
                lengths.Add(Vector3.Distance(vertices[b], vertices[c]));
                lengths.Add(Vector3.Distance(vertices[c], vertices[a]));
            }

            lengths.Sort();
            result.MedianEdgeMetres = lengths[lengths.Count / 2];
            result.LongestEdgeMetres = lengths[lengths.Count - 1];

            var ceiling = result.MedianEdgeMetres * limits.StretchFactor;
            for (var i = 0; i < lengths.Count; i++)
            {
                if (lengths[i] <= ceiling) continue;
                result.StretchedEdges++;
            }
        }

        private static float LongestEdge(Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = Vector3.Distance(a, b);
            var bc = Vector3.Distance(b, c);
            var ca = Vector3.Distance(c, a);
            return Mathf.Max(ab, Mathf.Max(bc, ca));
        }

        private static void Judge(Result result, Limits limits)
        {
            if (result.Penetrating > Mathf.Max(1f, result.VertexCount * limits.PenetrationFraction) ||
                result.MaxPenetrationMetres > limits.MaxPenetrationMetres)
                result.Failures.Add("penetration: " + result.Penetrating + " vertex/vertices inside the body, deepest " +
                                    Millimetres(result.MaxPenetrationMetres));

            if (result.Suspended > Mathf.Max(1f, result.VertexCount * limits.SuspensionFraction))
                result.Failures.Add("suspension: " + result.Suspended + " vertex/vertices " +
                                    Millimetres(result.MaxSuspensionMetres) + " past the clearance shell");

            if (result.ChordTriangles > Mathf.Max(1f, result.TriangleCount * limits.ChordFraction))
                result.Failures.Add("chords: " + result.ChordTriangles + " triangle(s) cut through the body, deepest " +
                                    Millimetres(result.MaxChordDepthMetres));

            if (result.InvertedTriangles > Mathf.Max(1f, result.TriangleCount * limits.InvertedFraction))
                result.Failures.Add("folds: " + result.InvertedTriangles + " triangle(s) face into the body " +
                                    "(judged only within " + Millimetres(limits.FoldDomainMetres) + " of the body)");

            if (result.EdgeGrowth > limits.StretchGrowth)
                result.Failures.Add("stretch: the longest edge went from " +
                                    Millimetres(result.ReferenceLongestEdgeMetres) + " to " +
                                    Millimetres(result.LongestEdgeMetres) + " (x" +
                                    result.EdgeGrowth.ToString("F2") + ", limit x" +
                                    limits.StretchGrowth.ToString("F1") + ") - the fit created a spike");

            // COVERAGE IS REPORTED, NOT GATED, and that is a measured decision rather than caution.
            //
            // "Is there cloth in front of this body point" cannot be answered by a nearest-point test in a concavity:
            // at the armpit the closest cloth is the chest panel beside the point rather than the sleeve over it, so
            // corrected geometry still reads as uncovered (measured 36 "behind the body" and 12 "facing the wrong
            // way" on a garment that demonstrably covers the chest). Making it decisive needs a ray cast along the
            // body normal, and even then a hole's own rim looks exactly like the hem's - which is why the rim
            // exclusion exists and why closing one gap opens another.
            //
            // What it IS good for is finding a hole INSIDE the region the garment covers, and saying WHERE. The count
            // is taken only over body points whose nearest cloth is within CoverageReachMetres, so a garment that is
            // simply not over the body at all removes itself from the denominator rather than being caught: a
            // chest-only garment reports every sampled point covered (443/443) because the uncovered body never
            // entered the domain. The number is therefore a statement about the garment's own region, never about the
            // whole body, and the defects that actually reached the render - chords and folds - are what gate.

            result.Acceptable = result.Failures.Count == 0;
        }

        private static string Millimetres(float metres) => (metres * 1000f).ToString("F1") + " mm";
    }
}
#endif
