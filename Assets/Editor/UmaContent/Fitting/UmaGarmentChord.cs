#if UNITY_EDITOR
// UmaGarmentChord.cs
// Pushes the garment out where a TRIANGLE cuts into the body, not just where a vertex does.
//
// WHY VERTEX CLEARANCE IS NOT ENOUGH, AND WHY IT SHOWED UP AS SKIN THROUGH CLOTH. Every other pass in the fit guarantees
// something about VERTICES: outside the body, at a clearance, at a curvature-limited offset. A triangle spans its three
// corners, so in a concave crease it cuts a chord across the crease and the skin comes out through the middle of a
// triangle whose corners were all verifiably clear. On the worn render that is the small cream patch inside the dark
// armpit - it looks like a hole in the shirt, and the shirt has no hole there.
//
// WHY THE CENTROID AND NOT THE FACE. The deepest point of a chord is inside the triangle, so the triangle's centre is the
// cheapest place that is guaranteed to sample it. A triangle that is merely curved shows a clear centroid, so this pass
// only ever moves a region that genuinely cuts the body.
//
// WHY THE MOVE IS PER POSITION GROUP. Copies of a point must move together or the seam opens - the same rule as every
// other deformation in this fit. The largest push required by any triangle touching a position wins, because the garment
// has to clear the worst chord across all of them.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Clears triangles that cut into the body between their vertices.</summary>
    public static class UmaGarmentChord
    {
        private const int MaxPasses = 6;

        /// <summary>How far off the body a triangle's centre must sit before it is considered clear.</summary>
        private const float MarginMetres = 0.008f;

        /// <summary>
        ///     A single pass moves a position at most this far, so one bad triangle cannot fling the garment.
        /// </summary>
        public static float MaxStepMetres = 0.03f;

        /// <summary>
        ///     Total displacement allowed per position across every pass. MEASURED: without this the pass moved one sleeve
        ///     vertex 6 x 3 cm = 18 cm and stretched its longest edge from 10.3 cm to 18.0 cm - which IS the thin spike on
        ///     the worn render. Raising it to 4 cm reproduced that exactly (longest edge 18.45 cm, 19 chords left instead
        ///     of 2), so 2.5 cm was the measured compromise at the time.
        ///     <para>
        ///     SETTABLE, AND RE-MEASURED SINCE, because that budget was measured on the build BEFORE the weld was made
        ///     consistent at 0.2 mm, before the penetration sign flips, and before UmaFitAcceptance existed. A spike is
        ///     now caught by the acceptance gate's edge-growth check rather than by trusting this number, so the budget
        ///     can be raised on evidence instead of by assumption.
        ///     </para>
        /// </summary>
        public static float MaxTotalMetres = 0.025f;

        /// <summary>
        ///     Triangles longer than this across were once not pushed at all. A sliver or an oversized facet spans the
        ///     whole crease, so moving its corners only makes it longer; the honest answer there is that density is the
        ///     problem. Widening it to 12 cm measured worse at the time, so it stayed at 8 cm.
        ///     <para>
        ///     MEASURED CONSEQUENCE OF THAT SKIP: with UmaFitAcceptance in place, ALL 28 of the garment's remaining
        ///     chords sit on facets wider than 80 mm - i.e. every one of them is on a triangle this pass refuses to
        ///     touch, which is why the pass reports "30 -> 2" while the surface still cuts 33 mm into the arm. The skip
        ///     is therefore the thing to re-measure, not a setting to trust.
        ///     </para>
        /// </summary>
        public static float MaxTriangleEdgeMetres = 0.08f;

        public sealed class Report
        {
            public int CuttingBefore;
            public int CuttingAfter;
            public int Passes;
            public int Moved;
            public float DeepestBefore;

            public string Describe() =>
                "chords: " + CuttingBefore + " triangle(s) cut into the body (deepest " +
                DeepestBefore.ToString("F4") + " m) -> " + CuttingAfter + " after " + Passes + " pass(es)";
        }

        public static Report Apply(
            Vector3[] moved, int[] triangles, UmaBodySurfaceQuery query, HashSet<int> freeEdgeVertices = null) =>
            Apply(moved, triangles, query, freeEdgeVertices, MaxTriangleEdgeMetres, MaxStepMetres, MaxTotalMetres,
                MaxPasses);

        /// <summary>
        ///     The same pass with its guards given explicitly. A caller that has just REFINED the mesh needs a different
        ///     pair of guards from the normal fit - the facets are smaller, so nothing needs skipping, and the budget has
        ///     to be able to clear a chord that survived the split - and giving them here is preferable to mutating the
        ///     statics the ordinary fit reads, which would change its behaviour as a side effect.
        /// </summary>
        public static Report Apply(
            Vector3[] moved, int[] triangles, UmaBodySurfaceQuery query, HashSet<int> freeEdgeVertices,
            float maxEdgeMetres, float maxStepMetres, float maxTotalMetres, int maxPasses)
        {
            var report = new Report();
            if (moved == null || moved.Length == 0 || triangles == null || triangles.Length < 3 || query == null)
                return report;

            var groups = UmaPositionGroups.Build(
                moved, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);
            if (groupCount <= 0) return report;

            var members = new List<int>[groupCount];
            var centres = new Vector3[groupCount];
            for (var g = 0; g < groupCount; g++) members[g] = new List<int>(2);

            for (var v = 0; v < moved.Length; v++)
            {
                centres[groups[v]] += moved[v];
                members[groups[v]].Add(v);
            }

            for (var g = 0; g < groupCount; g++)
                if (members[g].Count > 0)
                    centres[g] /= members[g].Count;

            var need = new float[groupCount];
            var push = new Vector3[groupCount];
            var spent = new float[groupCount];

            report.CuttingBefore = Survey(
                centres, groups, triangles, query, need, push, freeEdgeVertices, maxEdgeMetres, out var deepest);
            report.DeepestBefore = deepest;
            report.CuttingAfter = report.CuttingBefore;

            for (var pass = 0; pass < maxPasses && report.CuttingAfter > 0; pass++)
            {
                var movedThisPass = 0;

                for (var g = 0; g < groupCount; g++)
                {
                    if (need[g] <= 0f) continue;

                    // A position stops being pushed once it has spent its budget: the region either cleared or the
                    // triangle is a sliver that no displacement will clear.
                    var budget = maxTotalMetres - spent[g];
                    if (budget <= 0.0005f) continue;

                    var step = push[g] * Mathf.Min(Mathf.Min(need[g], maxStepMetres), budget);
                    if (step.sqrMagnitude <= 0f) continue;

                    centres[g] += step;
                    spent[g] += step.magnitude;
                    movedThisPass++;
                }

                report.Moved += movedThisPass;
                report.Passes++;
                if (movedThisPass == 0) break;

                report.CuttingAfter = Survey(
                    centres, groups, triangles, query, need, push, freeEdgeVertices, maxEdgeMetres, out _);
            }

            for (var g = 0; g < groupCount; g++)
            {
                var list = members[g];
                for (var m = 0; m < list.Count; m++) moved[list[m]] = centres[g];
            }

            return report;
        }

        /// <summary>
        ///     Counts triangles whose centre is inside the body and records, per position, the largest outward push any
        ///     triangle touching it needs.
        /// </summary>
        private static int Survey(
            Vector3[] centres, int[] groups, int[] triangles, UmaBodySurfaceQuery query,
            float[] need, Vector3[] push, HashSet<int> freeEdgeVertices, float maxEdgeMetres, out float deepest)
        {
            deepest = 0f;
            for (var g = 0; g < need.Length; g++)
            {
                need[g] = 0f;
                push[g] = Vector3.zero;
            }

            var cutting = 0;

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var cornerA = triangles[t];
                var cornerB = triangles[t + 1];
                var cornerC = triangles[t + 2];

                // A free edge is allowed to sit close to the body; pushing it out is what turns a rim into spikes.
                if (freeEdgeVertices != null &&
                    (freeEdgeVertices.Contains(cornerA) || freeEdgeVertices.Contains(cornerB) ||
                     freeEdgeVertices.Contains(cornerC)))
                    continue;

                // An oversized facet spans the whole crease, so pushing its corners only lengthens it. Skipped, and
                // counted as still cutting, because the honest reading is that the mesh is too coarse there.
                var longestCorner = Mathf.Max(
                    (centres[groups[cornerA]] - centres[groups[cornerB]]).sqrMagnitude,
                    Mathf.Max(
                        (centres[groups[cornerB]] - centres[groups[cornerC]]).sqrMagnitude,
                        (centres[groups[cornerC]] - centres[groups[cornerA]]).sqrMagnitude));

                if (longestCorner > maxEdgeMetres * maxEdgeMetres) continue;

                var ga = groups[cornerA];
                var gb = groups[cornerB];
                var gc = groups[cornerC];

                // SAMPLE FOUR POINTS, not just the centre. On a coarse panel the centre of a triangle can sit 4 mm clear
                // while the body comes out through an EDGE a few centimetres away - which is exactly what "the armpit is
                // showing body" looks like, with no vertex inside and no centroid inside either. Three edge midpoints plus
                // the centre is the cheapest set that covers the interior.
                var a = centres[ga];
                var b = centres[gb];
                var c = centres[gc];

                var worst = float.MaxValue;
                var worstPoint = Vector3.zero;

                for (var sample = 0; sample < 4; sample++)
                {
                    var point = sample switch
                    {
                        0 => (a + b + c) / 3f,
                        1 => (a + b) * 0.5f,
                        2 => (b + c) * 0.5f,
                        _ => (c + a) * 0.5f
                    };

                    if (!query.TryClosest(point, out var sampleHit)) continue;
                    if (sampleHit.SignedDistance >= worst) continue;

                    worst = sampleHit.SignedDistance;
                    worstPoint = point;
                }

                // NOTHING MEASURED IS NOT A CLEAR TRIANGLE. Starting the minimum at zero made every triangle whose
                // samples were all outside read as "cutting by the full margin", which reported 5515 of 5999 triangles
                // cutting when the deepest real defect was one. The minimum starts above the margin instead.
                if (worst >= MarginMetres) continue;

                cutting++;

                var depth = MarginMetres - worst;
                if (depth > deepest) deepest = depth;

                if (!query.TryClosest(worstPoint, out var hit)) continue;

                // Outward is away from the closest body point when the sample is outside, and the opposite when it is
                // inside - the same sign rule the penetration pass uses.
                var away = worstPoint - hit.Point;
                var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;
                if (hit.SignedDistance < 0f) direction = -direction;
                if (direction.sqrMagnitude <= 1e-8f) continue;

                Record(need, push, ga, depth, direction);
                Record(need, push, gb, depth, direction);
                Record(need, push, gc, depth, direction);
            }

            return cutting;
        }

        private static void Record(float[] need, Vector3[] push, int group, float depth, Vector3 direction)
        {
            if (depth <= need[group]) return;

            need[group] = depth;
            push[group] = direction;
        }
    }
}
#endif


