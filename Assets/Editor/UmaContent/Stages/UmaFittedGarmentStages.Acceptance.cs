#if UNITY_EDITOR
// UmaFittedGarmentStages.Acceptance.cs
// Partial of UmaFitToBodyStage: refine the fitted mesh, then measure it.
//
// ORDER MATTERS AND WAS MEASURED THE HARD WAY. The facet cap first went into the DECIMATION stage, before the fit, so the
// fit would see nothing wider than 60 mm. The fit's own chord pass then reported "26 -> 0" - and the finished garment was
// worse: the acceptance gate measured 24 chords on facets up to 170 mm, and a probe of the two saved meshes showed two
// vertices that were 27 mm apart before the fit ending 170 mm apart after it.
//
// The cause is the refined mesh's new midpoints. A midpoint of a long edge sits INSIDE the body, because that is what a
// chord is. Several fit passes teleport such a vertex to a shell - `ArmClearance` sets it to `nearest surface + 5.7 cm`
// outright - and for a vertex that started inside, the nearest surface can be the far wall of the arm, which moves it
// 15 cm and tears the facet it was meant to subdivide. Refining BEFORE the fit therefore feeds it exactly the input it
// handles worst.
//
// Refining AFTER the fit has none of that problem: every vertex is already on the shell, so a new midpoint is at most the
// facet's own sag inside it - about 20 mm at this size - and the projection that follows is bounded by that. The surface
// still gains the thing the refinement was for: the flat facet spanning the arm is replaced by two facets that follow it.
using UnityEngine;

namespace Zombera.Editor
{
    public sealed partial class UmaFitToBodyStage
    {
        /// <summary>
        ///     Splits facets wider than <see cref="UmaGarmentRefine.MaxFacetMetres" /> and re-seats the new midpoints on
        ///     the clearance shell. Returns how many vertices the projection moved, for the report.
        /// </summary>
        private static int RefineAndProject(
            UmaContentContext context, Mesh fitted, UmaBodySurfaceQuery query, float clearance)
        {
            var changes = 0;

            // Optional: split facets wider than the cap, seat their midpoints and trim back to the budget. OFF by default
            // because the trim collapses the repair - see UmaGarmentRefine.RefineOntoShell.
            if (UmaGarmentRefine.MaxFacetMetres > 0f)
            {
                var report = UmaGarmentRefine.RefineOntoShell(fitted, query, clearance);
                context.Line(report.Describe());
                if (report.Splits > 0)
                {
                    // THE BUDGET IS HARD. A split adds triangles, so the count is returned to what the run asked for.
                    var before = fitted.triangles.Length / 3;
                    if (UmaGarmentRefine.TrimTo(fitted, context.TriangleBudget))
                        context.Line("trim: " + before + " -> " + (fitted.triangles.Length / 3) +
                                     " tris (budget " + context.TriangleBudget + ")");
                    changes += report.Splits;
                }
            }

            // The repair a fixed budget can accept: chords cleared by moving vertices, count untouched.
            if (UmaGarmentRefine.ClearChordsAfterFit)
            {
                var cleared = UmaGarmentRefine.ClearChords(fitted, query, clearance);
                context.Line(cleared.Describe());
                changes += cleared.Rounds > 0 ? 1 : 0;
            }

            if (changes == 0) return 0;

            // The moves above leave interpolated or stale normals; the position-averaged rebuild is what the fit uses.
            fitted.normals = UmaGarmentNormals.Smooth(fitted.vertices, fitted.triangles);
            fitted.RecalculateBounds();
            return changes;
        }

        /// <summary>
        ///     Runs <see cref="UmaFitAcceptance" /> over the mesh that was just written and returns the verdict.
        ///     <para>
        ///     The reference longest edge comes from the mesh BEFORE the fit: a fit moves vertices, so "an edge is
        ///     long" only means something next to what the decimator handed over. Without it the decimator's own
        ///     anisotropy reads as a fit defect - measured at 26 edges over 6x the median on a mesh the fit had not
        ///     touched yet.
        ///     </para>
        /// </summary>
        private static UmaFitAcceptance.Result MeasureAcceptance(
            UmaContentContext context, Mesh fitted, Mesh source, UmaBodyReference body, UmaBodySurfaceQuery query,
            float clearance)
        {
            var referenceLongest = LongestEdge(source.vertices, source.triangles);

            return UmaFitAcceptance.Analyze(
                fitted.vertices, fitted.triangles, body, query, clearance, context.FitQuality, referenceLongest);
        }

        /// <summary>Longest triangle edge in the mesh, which the acceptance gate uses as its stretch baseline.</summary>
        private static float LongestEdge(Vector3[] vertices, int[] triangles)
        {
            var longest = 0f;
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                longest = Mathf.Max(longest, Vector3.Distance(vertices[triangles[t]], vertices[triangles[t + 1]]));
                longest = Mathf.Max(longest, Vector3.Distance(vertices[triangles[t + 1]], vertices[triangles[t + 2]]));
                longest = Mathf.Max(longest, Vector3.Distance(vertices[triangles[t + 2]], vertices[triangles[t]]));
            }

            return longest;
        }
    }
}
#endif
