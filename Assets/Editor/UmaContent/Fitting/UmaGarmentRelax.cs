#if UNITY_EDITOR
// UmaGarmentRelax.cs
// Removes FOLDED triangles - triangles whose winding ends up facing into the body after the shrinkwrap.
//
// HOW THIS WAS FOUND. Once `Mesh.RecalculateNormals` was replaced with position-averaged normals the shading became
// smooth, and the last defect on the worn render was a dark wedge under the sleeve: not a hole, but triangles that face
// the wrong way, so the camera sees their unlit back. Counted against the BODY's own outward normal - an independent
// reference, unlike the garment's own normals, which a fold averages into agreement with itself - 237 of 3000 triangles
// were flipped.
//
// WHY THEY FLIP. The shrinkwrap moves every vertex onto "body surface + clearance" INDEPENDENTLY. In a concave crease
// such as the armpit two neighbouring vertices have their nearest surface on opposite walls, so they are pushed in
// opposite directions and the triangle between them folds through itself. Smoothing the displacement field reduces this
// but cannot remove it, because the field is smoothed before projection while the fold is created by the projection.
//
// THE FIX IS LOCAL AND ITERATIVE: move a folded triangle's vertices toward the mean of their NEIGHBOURS' positions -
// deliberately ignoring the other vertices of the same fold, which would average the fold with itself - then re-project
// any vertex that this pulled inside the body. Repeat, re-counting each pass, and report the count so the effect is
// measured rather than assumed.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Unfolds triangles that the fit pushed through themselves.</summary>
    public static class UmaGarmentRelax
    {
        /// <summary>
        ///     Passes of the unfold stage that follows the tangential relaxation. Six left 260 triangles still facing into
        ///     the body, which are the creases visible across the shoulder cap; those are folds, not facets, so they need
        ///     this stage rather than more tangential smoothing.
        /// </summary>
        private const int MaxPasses = 10;

        /// <summary>How far a folded vertex moves toward its neighbours per pass.</summary>
        private const float RelaxWeight = 0.5f;

        /// <summary>A single pass may not move a vertex further than this, so a fold cannot be "fixed" by tearing it.</summary>
        private const float MaxStepMetres = 0.02f;

        /// <summary>
        ///     Tangential relaxation passes. Five was not enough: the worn render still showed crease lines across the
        ///     shoulder cap, because five passes at half weight only propagates a neighbour's position about two edges.
        ///     A shoulder facet on this mesh is 3-8 edges across, so it needs far more than that to flatten. Fourteen is
        ///     where the creases disappeared without the sleeve edges melting; the tether below is what makes that
        ///     affordable, because it stops the sliding from migrating the whole panel.
        /// </summary>
        private const int TangentialPasses = 14;

        /// <summary>How far a vertex may drift from where the fit put it, however many relaxation passes run.</summary>
        private const float MaxTetherMetres = 0.02f;

        /// <summary>After relaxing, a vertex this close to the body is pushed back out to the rim margin.</summary>
        private const float FloorMetres = 0.005f;

        public sealed class Report
        {
            public int FlippedBefore;
            public int FlippedAfter;
            public int Passes;
            public int Moved;
            public int TangentialPasses;

            public string Describe() =>
                "folds: " + FlippedBefore + " triangle(s) faced into the body -> " + FlippedAfter + " after " +
                TangentialPasses + " tangential + " + Passes + " unfold pass(es) (" + Moved + " position(s) moved)";
        }

        public static Report Apply(Vector3[] moved, int[] triangles, UmaBodySurfaceQuery query)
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

            var neighbours = BuildGroupNeighbours(triangles, groups, groupCount);
            report.FlippedBefore = CountFlipped(centres, groups, triangles, query);

            var originals = (Vector3[])centres.Clone();
            RelaxTangentially(centres, neighbours, query, originals);
            report.TangentialPasses = TangentialPasses;

            // From here on this is the RUNNING count, not the "before" figure.
            var flipped = CountFlipped(centres, groups, triangles, query);

            for (var pass = 0; pass < MaxPasses && flipped > 0; pass++)
            {
                var folded = Folded(groups, triangles, centres, query);
                if (folded.Count == 0) break;

                var targets = new Dictionary<int, Vector3>(folded.Count);
                foreach (var group in folded)
                {
                    var list = neighbours[group];
                    if (list.Count == 0) continue;

                    var sum = Vector3.zero;
                    var votes = 0;

                    for (var i = 0; i < list.Count; i++)
                    {
                        // Only neighbours that are NOT part of the fold may define where the surface should be.
                        if (folded.Contains(list[i])) continue;
                        sum += centres[list[i]];
                        votes++;
                    }

                    if (votes == 0) continue;
                    targets[group] = sum / votes;
                }

                if (targets.Count == 0) break;

                foreach (var pair in targets)
                {
                    var step = (pair.Value - centres[pair.Key]) * RelaxWeight;
                    if (step.sqrMagnitude > MaxStepMetres * MaxStepMetres)
                        step = step.normalized * MaxStepMetres;

                    centres[pair.Key] += step;
                    report.Moved++;
                }

                // Relaxing pulls vertices inward, which can push one into the body; a garment must not do that.
                for (var g = 0; g < groupCount; g++)
                    PushOutOfBody(centres, g, query);

                report.Passes++;
                flipped = CountFlipped(centres, groups, triangles, query);
            }

            report.FlippedAfter = flipped;

            for (var g = 0; g < groupCount; g++)
            {
                var list = members[g];
                for (var m = 0; m < list.Count; m++) moved[list[m]] = centres[g];
            }

            return report;
        }

        /// <summary>
        ///     Slides each position toward the mean of its neighbours with the component ALONG the surface normal removed,
        ///     so the shell's offset is untouched and the clearance floor is not fought. This is what flattens the
        ///     armpit: a folded triangle is a vertex that moved further than its neighbours, and the tangential part of
        ///     "toward your neighbours" is exactly the redistribution that unfolds it while staying on the surface.
        /// </summary>
        private static void RelaxTangentially(
            Vector3[] centres, List<int>[] neighbours, UmaBodySurfaceQuery query, Vector3[] originals)
        {
            var count = centres.Length;
            if (count == 0) return;

            var scratch = new Vector3[count];
            var tetherSquared = MaxTetherMetres * MaxTetherMetres;

            for (var pass = 0; pass < TangentialPasses; pass++)
            {
                for (var g = 0; g < count; g++)
                {
                    var list = neighbours[g];
                    if (list.Count == 0)
                    {
                        scratch[g] = centres[g];
                        continue;
                    }

                    var sum = Vector3.zero;
                    for (var i = 0; i < list.Count; i++) sum += centres[list[i]];
                    var toward = sum / list.Count - centres[g];

                    // Take the tangential part only. The normal is the BODY's, so it is a stable reference even inside a
                    // fold, where the garment's own geometric normal would point whichever way the fold does.
                    if (query.TryClosest(centres[g], out var hit) && hit.Normal.sqrMagnitude > 1e-8f)
                        toward -= hit.Normal * Vector3.Dot(toward, hit.Normal);

                    var step = toward * RelaxWeight;
                    if (step.sqrMagnitude > MaxStepMetres * MaxStepMetres)
                        step = step.normalized * MaxStepMetres;

                    var candidate = centres[g] + step;

                    // TETHER. Fourteen passes without this would walk a whole panel along the surface, taking the sleeve
                    // edge and the hem with it. The vertex may be smoothed, not relocated.
                    var drift = candidate - originals[g];
                    if (drift.sqrMagnitude > tetherSquared)
                        candidate = originals[g] + drift.normalized * MaxTetherMetres;

                    scratch[g] = candidate;
                }

                System.Array.Copy(scratch, centres, count);
            }

            // Sliding along a curved surface gains a radial component; put anything that ended up inside back out.
            for (var g = 0; g < count; g++)
                PushOutOfBody(centres, g, query);
        }

        /// <summary>
        ///     Counts triangles whose face normal points INTO the body. The body's own outward normal is the reference:
        ///     the garment's normals are derived from the geometry being judged, so a fold would agree with itself.
        /// </summary>
        public static int CountFlipped(
            Vector3[] centres, int[] groups, int[] triangles, UmaBodySurfaceQuery query)
        {
            var flipped = 0;

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = centres[groups[triangles[t]]];
                var b = centres[groups[triangles[t + 1]]];
                var c = centres[groups[triangles[t + 2]]];

                var face = Vector3.Cross(b - a, c - a);
                if (face.sqrMagnitude <= 1e-12f) continue;

                var centroid = (a + b + c) / 3f;
                if (!query.TryClosest(centroid, out var hit)) continue;
                if (hit.Normal.sqrMagnitude <= 1e-8f) continue;

                if (Vector3.Dot(face, hit.Normal) < 0f) flipped++;
            }

            return flipped;
        }

        private static HashSet<int> Folded(
            int[] groups, int[] triangles, Vector3[] centres, UmaBodySurfaceQuery query)
        {
            var folded = new HashSet<int>();

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var ga = groups[triangles[t]];
                var gb = groups[triangles[t + 1]];
                var gc = groups[triangles[t + 2]];

                var face = Vector3.Cross(centres[gb] - centres[ga], centres[gc] - centres[ga]);
                if (face.sqrMagnitude <= 1e-12f) continue;

                var centroid = (centres[ga] + centres[gb] + centres[gc]) / 3f;
                if (!query.TryClosest(centroid, out var hit)) continue;
                if (Vector3.Dot(face, hit.Normal) >= 0f) continue;

                folded.Add(ga);
                folded.Add(gb);
                folded.Add(gc);
            }

            return folded;
        }

        /// <summary>
        ///     Moves one position out to <see cref="FloorMetres" /> if it is inside the body.
        ///     <para>
        ///     THE SIGN FLIP IS THE POINT. For a vertex inside the body `(vertex - closestPoint)` points INWARD, so writing
        ///     `closestPoint + inward * FloorMetres` puts it a further 5 mm inside - which is exactly what both of this
        ///     file's "a garment must not do that" blocks did. Every other clearance pass in the fit flips the direction for
        ///     an interior point; this helper exists so this file cannot forget again.
        ///     </para>
        /// </summary>
        private static void PushOutOfBody(Vector3[] centres, int group, UmaBodySurfaceQuery query)
        {
            if (!query.TryClosest(centres[group], out var hit)) return;
            if (hit.SignedDistance >= FloorMetres) return;

            var away = centres[group] - hit.Point;
            var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;
            if (hit.SignedDistance < 0f) direction = -direction;
            if (direction.sqrMagnitude <= 1e-8f) return;

            centres[group] = hit.Point + direction * FloorMetres;
        }

        private static List<int>[] BuildGroupNeighbours(int[] triangles, int[] groups, int groupCount)
        {
            var neighbours = new List<int>[groupCount];
            for (var g = 0; g < groupCount; g++) neighbours[g] = new List<int>(6);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                Link(neighbours, groups[triangles[t]], groups[triangles[t + 1]]);
                Link(neighbours, groups[triangles[t + 1]], groups[triangles[t + 2]]);
                Link(neighbours, groups[triangles[t + 2]], groups[triangles[t]]);
            }

            return neighbours;
        }

        private static void Link(List<int>[] neighbours, int a, int b)
        {
            if (a == b) return;
            if (!neighbours[a].Contains(b)) neighbours[a].Add(b);
            if (!neighbours[b].Contains(a)) neighbours[b].Add(a);
        }
    }
}
#endif

