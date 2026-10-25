#if UNITY_EDITOR
// UmaGarmentBoundary.cs
// Treats a garment's OPEN EDGES as free edges rather than gluing them to the body's offset shell.
//
// WHY THIS IS NEEDED. The shrinkwrap projects every vertex onto "body surface + clearance", so the finished garment is a
// uniform offset shell - measured mean offset 0.0220 m with worst 0.0220 m, i.e. every vertex exactly on it. That is
// fine in the middle of a panel and wrong at an opening: a collar, an armhole rim and a hem are FREE EDGES that a
// garment does not hold rigid against the skin. On the worn render the damage showed up as a folded, faceted armhole and
// a black cavity at the armpit, because the armpit is a concave crease where "move to the offset surface" has no single
// direction - neighbouring rim vertices get pushed opposite ways and the surface folds between them.
//
// WHAT THIS DOES, in order, and only to vertices on an open boundary:
//   1. Pulls the rim in toward the body by a fraction of the clearance, so an opening stops standing off like a flange.
//   2. Smooths each boundary LOOP along itself (1-D, using only the two neighbours in the ring), which removes the
//      zig-zag a per-vertex projection leaves on a rim.
//   3. Re-checks penetration, so pulling a rim in can never push it inside the body.
//
// WHY LOOPS ARE FOUND IN POSITION SPACE. The garment is triangle soup - 4226 vertices at ~1500 positions, neighbouring
// triangles sharing no indices - so an index-space boundary count reports 4988 of 6994 edges as open and finds 328
// "loops" where a shirt has four. Counting GROUP edges collapses the duplicates and leaves the four real openings.
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Finds a garment's real open boundaries and treats them as free edges.</summary>
    public static partial class UmaGarmentBoundary
    {
        /// <summary>An opening is drawn in to this fraction of the clearance - enough to stop it flaring, not tight.</summary>
        private const float RimClearanceFraction = 0.55f;

        /// <summary>A rim must never be inside the body; this is where it is pushed back out to.</summary>
        private const float RimMinimumMetres = 0.005f;

        /// <summary>Passes of 1-D smoothing along each loop. Two is enough to remove a zig-zag without erasing a corner.</summary>
        private const int LoopSmoothingPasses = 2;

        /// <summary>A rim vertex may not be dragged further than this from where the fit put it.</summary>
        private const float MaxTetherMetres = 0.02f;

        /// <summary>Loops shorter than this are treated as noise rather than as an opening.</summary>
        private const int MinLoopEdges = 6;

        /// <summary>
        ///     A loop this thin is a SLIT, not an opening, and is drawn shut. The measure is perimeter squared over area:
        ///     a circle is 4*pi = 12.6 and stays untouched whatever its size, while a thin crescent hundreds of times
        ///     longer than it is wide is in the hundreds. This is what separates "the hem is open" from "the underarm is
        ///     split", which look identical to a perimeter count - both are one loop of similar length - and only the
        ///     second shows skin through the shirt.
        /// </summary>
        private const float SlitThinness = 60f;

        /// <summary>Only small slits are shut; anything larger is a design opening and closing it would be wrong.</summary>
        private const float SlitMaxPerimeterMetres = 1.0f;

        /// <summary>How far a slit's rim moves toward its own centre per pass.</summary>
        private const float SlitContraction = 0.6f;

        private const int SlitPasses = 2;

        /// <summary>
        ///     Loops smaller than this are closed. MEASURED, and the history matters: at 0.6 m this capped the two CUFFS
        ///     (0.222 m and 0.281 m) and the arm burst through the cap; at 0.2 m it closed only the 0.042 m pinhole and left
        ///     the underarm gap (0.156 m, 9 edges) open, which is the patch of arm still visible on the worn render. Every
        ///     real opening measures 0.22 m or more, so 0.18 m separates them from the gaps by size alone - the "encircles
        ///     a limb" test was tried and does not work, because a loose cuff's centre falls outside the arm exactly like a
        ///     hole's does.
        /// </summary>
        private const float FillMaxPerimeterMetres = 0.18f;

        /// <summary>
        ///     A loop entirely on arm bones is a SLEEVE OPENING - the arm passes through it - and must stay open. Anything
        ///     else small enough is a hole in the middle of cloth, through which the body shows.
        /// </summary>
        private const float FillAllArmFraction = 0.9f;

        /// <summary>
        ///     Largest perimeter still treated as an armpit gap rather than a sleeve opening. MEASURED: the gaps this
        ///     rule exists for are 0.156 m and 0.199 m round, while the two cuffs are 0.222 m and 0.281 m - so the band
        ///     has to stop below the smaller cuff. It used to stop at 0.26 m, which put the 0.222 m cuff inside the rule
        ///     by size alone, and a cuff then got capped by the armpit branch.
        /// </summary>
        private const float ArmpitMaxPerimeterMetres = 0.20f;

        /// <summary>
        ///     How close to the body a loop must sit to be an armpit gap. A cuff is at the end of a sleeve, tens of
        ///     millimetres off the arm; the armpit gap is a couple of centimetres off the torso, so distance - not
        ///     perimeter - is what separates them.
        /// </summary>
        private const float ArmpitMaxBodyDistanceMetres = 0.035f;

        public sealed class Report
        {
            public int Loops;
            public int RimGroups;
            public int RimVertices;
            public int PulledIn;
            public int SlitsShut;
            public float TargetMetres;
            public List<string> Descriptions = new();

            /// <summary>
            ///     Triangles that close the small holes. Appended to the garment's triangle list, so the body stops showing
            ///     through the middle of a panel - which is what a small interior loop looks like from outside.
            /// </summary>
            public List<int> FillTriangles = new();

            public int HolesFilled;

            /// <summary>Triangles actually appended to close holes. Every index in <see cref="FillTriangles" /> is a
            /// VERTEX index; see <see cref="Fill" /> for the group-vs-vertex bug that made this a count worth reporting.</summary>
            public int FillTrianglesAdded;

            /// <summary>Holes that were sized for closing but produced no usable fan, and were left open.</summary>
            public int FillTrianglesRejected;

            /// <summary>Holes closed by joining their rim to nearby surface positions rather than capping them.</summary>
            public int HolesStitched;

            /// <summary>
            ///     Triangles that lost their area - because a rim was stitched onto the surface it joins, or because a slit
            ///     was drawn shut. Removed by the caller rather than left as zero-area faces, which would still be counted
            ///     as triangles by the budget and as slivers by the acceptance gate.
            /// </summary>
            public readonly List<int> DropTriangles = new();

            /// <summary>
            ///     Every vertex on a treated rim. Later passes read this: a free edge may legitimately sit close to the
            ///     body, so pushing it out - as the chord pass does for a triangle that cuts into the skin - turns a rim
            ///     into a row of thin spikes.
            /// </summary>
            public HashSet<int> RimVertexIndices = new();

            public string Describe()
            {
                var sb = new StringBuilder();
                sb.AppendLine("boundary: " + Loops + " open loop(s), " + RimGroups + " position(s), " + RimVertices +
                              " vert(s); pulled " + PulledIn + " rim point(s) in to " +
                              TargetMetres.ToString("F4") + " m, " + SlitsShut + " slit(s) drawn shut, " +
                              HolesStitched + " joined, " + HolesFilled + " capped (+" + FillTrianglesAdded + " triangle(s), " +
                              FillTrianglesRejected + " rejected)");

                for (var i = 0; i < Descriptions.Count; i++) sb.AppendLine("  " + Descriptions[i]);
                return sb.ToString().TrimEnd();
            }
        }

        /// <summary>
        ///     Applies the rim treatment in place. <paramref name="clearanceMetres" /> is the same target the shrinkwrap
        ///     used, so the rim is drawn in relative to the shell it is leaving.
        /// </summary>
        public static Report Apply(
            Vector3[] moved, UmaBodySurfaceQuery query, int[] triangles, float clearanceMetres,
            UmaBodyReference body = null, UmaRaceBonePose pose = null)
        {
            var report = new Report { TargetMetres = clearanceMetres * RimClearanceFraction };

            if (moved == null || moved.Length == 0 || triangles == null || triangles.Length < 3 || query == null)
                return report;

            var groups = UmaPositionGroups.Build(
                moved, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);
            if (groupCount <= 0) return report;

            var centres = new Vector3[groupCount];
            var population = new int[groupCount];
            var members = new List<int>[groupCount];
            for (var g = 0; g < groupCount; g++) members[g] = new List<int>(2);

            for (var v = 0; v < moved.Length; v++)
            {
                centres[groups[v]] += moved[v];
                population[groups[v]]++;
                members[groups[v]].Add(v);
            }

            for (var g = 0; g < groupCount; g++)
                if (population[g] > 0)
                    centres[g] /= population[g];

            var edges = CountGroupEdges(triangles, groups, groupCount);
            var boundary = new List<long>(256);
            foreach (var pair in edges)
                if (pair.Value == 1)
                    boundary.Add(pair.Key);

            if (boundary.Count == 0)
                return report;

            var loops = BuildLoops(boundary, groupCount, out var unchainedEdges);

            // A stitch must not target another loop's rim, or two punctures next to each other would pull into one
            // another instead of each closing onto real surface.
            var rimMarks = new bool[groupCount];
            for (var l = 0; l < loops.Count; l++)
            for (var i = 0; i < loops[l].Count; i++)
            {
                var g = loops[l][i];
                if (g >= 0 && g < groupCount) rimMarks[g] = true;
            }
            var originals = (Vector3[])centres.Clone();

            for (var l = 0; l < loops.Count; l++)
            {
                var loop = loops[l];

                // TINY LOOPS ARE PUNCTURES BY DEFINITION - no intended opening on a garment is three edges round - and they
                // used to be skipped before anything looked at them, which is why small holes survived into the fitted
                // mesh. A puncture is also the one case the cap test cannot judge (its perimeter is far below any
                // opening), so it is stitched unconditionally.
                if (loop.Count < MinLoopEdges)
                {
                    report.Loops++;
                    if (Stitch(loop, centres, rimMarks, groupCount, 0f) * 2 >= loop.Count)
                    {
                        report.HolesStitched++;
                        report.Descriptions.Add("tiny loop " + report.Loops + " (" + loop.Count +
                                                " edge(s)) joined to the surrounding surface");
                    }
                    else
                    {
                        report.Descriptions.Add("tiny loop " + report.Loops + " (" + loop.Count +
                                                " edge(s)) had nothing within reach to join");
                    }

                    continue;
                }

                report.Loops++;
                report.RimGroups += loop.Count;
                for (var i = 0; i < loop.Count; i++)
                {
                    report.RimVertices += population[loop[i]];

                    var rimMembers = members[loop[i]];
                    for (var m = 0; m < rimMembers.Count; m++) report.RimVertexIndices.Add(rimMembers[m]);
                }

                // MEASURED BEFORE THE DRAW-IN, WHICH IS THE WHOLE POINT OF HOISTING IT. DrawIn below pulls each rim
                // point in to clearance * 0.55 (~12 mm at the shipped 2.2 cm), so measuring afterwards read a cuff
                // standing under 32 mm off the arm as 12 mm and passed ArmpitMaxBodyDistanceMetres - and the armpit
                // branch then capped a sleeve opening over the arm, which is the defect FillAllArmFraction exists to
                // prevent. `originals` is the position the FIT produced, before any loop treatment touched it.
                var bodyDistance = LoopBodyDistance(loop, originals, query);

                report.PulledIn += DrawIn(loop, centres, originals, query, report.TargetMetres);

                var thinness = Thinness(loop, centres, out var area, out var perimeter);
                var armFraction = ArmFraction(loop, centres, body, query, pose);

                // Also require it to be an ARM loop. At the 9,000-triangle budget a 0.24 m loop on the torso scored 44
                // thinness and was drawn shut, which wrinkled the sleeve and pulled a 20 cm spike out of it - the repair
                // fired on detail that only exists at higher density. 60 thinness plus "on an arm" keeps the rule
                // independent of the mesh budget.
                var isSlit = thinness > SlitThinness && perimeter < SlitMaxPerimeterMetres && armFraction > 0.9f;

                if (isSlit)
                {
                    Shut(loop, centres, query);
                    report.SlitsShut++;
                }
                else
                {
                    SmoothLoop(loop, centres, originals, query);
                }

                // Small AND not entirely on an arm. FillAllArmFraction existed for this and was never read, so a small
                // sleeve opening was being capped with a fan laid over the arm; the arm then pokes through the cap, which
                // is the opposite of what closing holes is for.
                var fillable = perimeter < FillMaxPerimeterMetres && armFraction <= FillAllArmFraction;

                // THE ARMPIT IS A FIFTH OPENING, AND IT SHOULD NOT BE ONE. A T-shirt has four: hem, collar and two cuffs.
                // This garment reports five - measured, the extra one is 0.199 m round, sits entirely on the arm and was
                // classified "opening, kept" because it is bigger than the fill cap and the armFraction rule exists to
                // stop a CUFF being capped over the arm. A cuff ends the sleeve far from the body; this loop is a couple of
                // centimetres off it, so the two are told apart by BOTH distance to the body (measured before the rim
                // draw-in, above) and a perimeter band that stops below the smaller measured cuff.
                var armpitHole = !fillable
                                 && perimeter <= ArmpitMaxPerimeterMetres
                                 && armFraction > FillAllArmFraction
                                 && bodyDistance <= ArmpitMaxBodyDistanceMetres;

                if (fillable || armpitHole)
                {
                    // JOIN FIRST. A puncture's rim sits next to the surface it was torn out of, so moving the rim onto that
                    // surface closes the hole without adding a second layer of cloth over the first. Measured on this
                    // garment: the source mesh has 29 punctures between 2 mm and 97 mm round, and a fan cap left the
                    // armpit one folding. See UmaGarmentBoundary.Stitch.cs.
                    var joined = Stitch(loop, centres, rimMarks, groupCount, perimeter);
                    if (joined * 2 >= loop.Count)
                    {
                        report.HolesStitched++;
                        report.Descriptions.Add("loop " + report.Loops + " joined to the surrounding surface (" +
                                                joined + " of " + loop.Count + " rim point(s))");
                        continue;
                    }

                    var fan = Fill(loop, members, moved.Length, report.FillTriangles);
                    if (fan > 0)
                    {
                        report.HolesFilled++;
                        report.FillTrianglesAdded += fan;

                        // A closed hole is INTERIOR now: it is no longer a free edge, so curvature must be allowed to
                        // clamp it and the chord pass must be allowed to push it off the skin. Leaving these in the rim
                        // set exempted the fresh patch from both passes that would clear it.
                        for (var i = 0; i < loop.Count; i++)
                        {
                            var rimMembers = members[loop[i]];
                            for (var m = 0; m < rimMembers.Count; m++) report.RimVertexIndices.Remove(rimMembers[m]);
                        }
                    }
                    else
                    {
                        report.FillTrianglesRejected++;
                    }
                }

                report.Descriptions.Add("loop " + report.Loops + ": " + loop.Count + " edge(s), " +
                                        perimeter.ToString("F3") + " m, thinness " + thinness.ToString("F1") +
                                        ", " + (armFraction * 100f).ToString("F0") + "% arm" +
                                        (isSlit ? "  -> SLIT, drawn shut" : "") +
                                        (fillable ? "  -> HOLE over the body, closed" : armpitHole ? "  -> ARMPIT GAP, capped" : "  -> opening, kept"));
            }

            // Collapse artefacts of stitching and of slits drawn shut. Done on the final centres, before the delta is
            // applied, because the delta is expressed per position.
            CollectDegenerate(centres, groups, triangles, report.DropTriangles);

            // Apply the same delta to every copy of each rim position, so an opening cannot crack along its own rim.
            for (var g = 0; g < groupCount; g++)
            {
                var delta = centres[g] - originals[g];
                if (delta.sqrMagnitude <= 0f) continue;

                var list = members[g];
                for (var m = 0; m < list.Count; m++) moved[list[m]] += delta;
            }

            if (unchainedEdges > 0)
                report.Descriptions.Add(unchainedEdges + " boundary edge(s) could not be chained into a loop");

            return report;
        }

        /// <summary>Pulls a loop's points in to the rim clearance, but never closer than the body allows.</summary>
        private static int DrawIn(
            List<int> loop, Vector3[] centres, Vector3[] originals, UmaBodySurfaceQuery query, float target)
        {
            var pulled = 0;

            for (var i = 0; i < loop.Count; i++)
            {
                var group = loop[i];
                if (!query.TryClosest(centres[group], out var hit)) continue;
                if (hit.SignedDistance < 0f) continue;

                var distance = Mathf.Abs(hit.SignedDistance);
                if (distance <= target) continue;

                var away = centres[group] - hit.Point;
                var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;
                if (direction.sqrMagnitude < 1e-8f) continue;

                var candidate = hit.Point + direction * Mathf.Max(target, RimMinimumMetres);

                // Tether: the rim may be drawn in, not relocated.
                if ((candidate - originals[group]).sqrMagnitude > MaxTetherMetres * MaxTetherMetres)
                    continue;

                centres[group] = candidate;
                pulled++;
            }

            return pulled;
        }

        /// <summary>
        ///     What fraction of a loop's rim sits on an ARM. A sleeve opening is entirely arm; a hole in the middle of a
        ///     panel is not, whatever its size.
        /// </summary>
        private static float ArmFraction(
            List<int> loop, Vector3[] centres, UmaBodyReference body, UmaBodySurfaceQuery query, UmaRaceBonePose pose)
        {
            if (body == null || query == null || pose == null) return 0f;

            var arm = 0;

            for (var i = 0; i < loop.Count; i++)
            {
                if (!query.TryClosest(centres[loop[i]], out var hit)) continue;

                var bone = UmaGarmentSleevePose.DominantBoneNear(body, hit);
                if (UmaGarmentSleevePose.IsArmBone(pose, bone)) arm++;
            }

            return loop.Count > 0 ? arm / (float)loop.Count : 0f;
        }

        /// <summary>
        ///     Closes a hole with a triangle fan from its first rim vertex. No vertex is added and no UV is invented - every
        ///     new triangle reuses existing vertices, so the patch inherits their UVs and the seam stays where it was.
        ///     <para>
        ///     THE LOOP HOLDS POSITION-GROUP IDS, NOT VERTEX INDICES, and that distinction is the whole bug this method
        ///     had. `BuildLoops` recovers ids by dividing group-edge keys by the group count, so every value in
        ///     <paramref name="loop" /> addresses a POSITION. Adding those values to a triangle list therefore wires
        ///     together whichever vertices happen to carry those indices - silently, because group ids (3025) are all in
        ///     range for the vertex array (7116). Measured: 27 junk triangles at the 6,000 budget and 44 at 9,000, which
        ///     is why the higher budget rendered worse. Each id is mapped to one of its real member vertices here, and any
        ///     fan that still fails the index/area checks is dropped rather than appended.
        ///     </para>
        /// </summary>
        private static int Fill(List<int> loop, List<int>[] members, int vertexCount, List<int> triangles)
        {
            if (loop.Count < 3) return 0;

            var corners = new List<int>(loop.Count);
            for (var i = 0; i < loop.Count; i++)
            {
                var group = loop[i];
                if (group < 0 || group >= members.Length) return 0;

                var list = members[group];
                if (list == null || list.Count == 0) return 0;

                // Any member will do - every copy of a position shares it - but the FIRST is deterministic, which keeps
                // the fit reproducible run to run.
                var vertex = list[0];
                if (vertex < 0 || vertex >= vertexCount) return 0;

                if (corners.Count == 0 || corners[corners.Count - 1] != vertex) corners.Add(vertex);
            }

            // A ring that collapses to fewer than three distinct vertices cannot be filled.
            if (corners.Count < 3 || corners[0] == corners[corners.Count - 1]) corners.RemoveAt(corners.Count - 1);
            if (corners.Count < 3) return 0;

            var apex = corners[0];
            var added = 0;

            for (var i = 1; i + 1 < corners.Count; i++)
            {
                var b = corners[i];
                var c = corners[i + 1];

                if (apex == b || b == c || apex == c) continue;

                triangles.Add(apex);
                triangles.Add(b);
                triangles.Add(c);
                added++;
            }

            return added;
        }

        /// <summary>
        ///     Perimeter squared over area, and the two raw values. A ring scores about 12.6; a thin slit scores in the
        ///     hundreds, which is what makes an underarm split distinguishable from a cuff of the same perimeter.
        /// </summary>
        private static float Thinness(
            List<int> loop, Vector3[] centres, out float area, out float perimeter)
        {
            var twiceArea = Vector3.zero;
            perimeter = 0f;

            for (var i = 0; i < loop.Count; i++)
            {
                var current = centres[loop[i]];
                var next = centres[loop[(i + 1) % loop.Count]];

                twiceArea += Vector3.Cross(current, next);
                perimeter += Vector3.Distance(current, next);
            }

            area = twiceArea.magnitude * 0.5f;
            if (area < 1e-6f) return float.MaxValue;

            return perimeter * perimeter / area;
        }

        /// <summary>
        ///     Draws a slit closed by walking its rim toward its own centre. Topology is untouched - no vertex is added or
        ///     merged - so the fix cannot open a seam or lose a UV island; the triangles that spanned the slit simply
        ///     shrink. Each pass ends by pushing anything that went inside the body back out.
        /// </summary>
        private static void Shut(
            List<int> loop, Vector3[] centres, UmaBodySurfaceQuery query)
        {
            var centre = Vector3.zero;
            for (var i = 0; i < loop.Count; i++) centre += centres[loop[i]];
            centre /= Mathf.Max(1, loop.Count);

            for (var pass = 0; pass < SlitPasses; pass++)
            {
                for (var i = 0; i < loop.Count; i++)
                {
                    var group = loop[i];
                    centres[group] += (centre - centres[group]) * SlitContraction;

                    if (!query.TryClosest(centres[group], out var hit)) continue;
                    if (hit.SignedDistance >= RimMinimumMetres) continue;

                    var away = centres[group] - hit.Point;
                    var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;

                    // Inside the body `away` points INWARD, so using it unflipped writes the point RimMinimumMetres
                    // deeper. Every other clearance pass in this fit flips it; these three did not.
                    if (hit.SignedDistance < 0f) direction = -direction;
                    if (direction.sqrMagnitude <= 1e-8f) continue;

                    centres[group] = hit.Point + direction * RimMinimumMetres;
                }
            }
        }

        /// <summary>1-D Laplacian along the ring, then a penetration re-check, then the tether again.</summary>
        private static void SmoothLoop(
            List<int> loop, Vector3[] centres, Vector3[] originals, UmaBodySurfaceQuery query)
        {
            var count = loop.Count;
            if (count < 3) return;

            var scratch = new Vector3[count];

            for (var pass = 0; pass < LoopSmoothingPasses; pass++)
            {
                for (var i = 0; i < count; i++)
                {
                    var previous = centres[loop[(i + count - 1) % count]];
                    var next = centres[loop[(i + 1) % count]];
                    scratch[i] = centres[loop[i]] * 0.5f + (previous + next) * 0.25f;
                }

                for (var i = 0; i < count; i++)
                {
                    var group = loop[i];
                    var smoothed = scratch[i];

                    // Keep the loop where it was, within the tether, and outside the body.
                    var drift = smoothed - originals[group];
                    if (drift.sqrMagnitude > MaxTetherMetres * MaxTetherMetres)
                        smoothed = originals[group] + drift.normalized * MaxTetherMetres;

                    if (query.TryClosest(smoothed, out var hit) && hit.SignedDistance < RimMinimumMetres)
                    {
                        var away = smoothed - hit.Point;
                        var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;
                        if (hit.SignedDistance < 0f) direction = -direction;
                        if (direction.sqrMagnitude > 1e-8f) smoothed = hit.Point + direction * RimMinimumMetres;
                    }

                    centres[group] = smoothed;
                }
            }
        }

        private static Dictionary<long, int> CountGroupEdges(int[] triangles, int[] groups, int groupCount)
        {
            var edges = new Dictionary<long, int>(triangles.Length);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var ga = groups[triangles[t]];
                var gb = groups[triangles[t + 1]];
                var gc = groups[triangles[t + 2]];

                Count(edges, ga, gb, groupCount);
                Count(edges, gb, gc, groupCount);
                Count(edges, gc, ga, groupCount);
            }

            return edges;
        }

        private static void Count(Dictionary<long, int> edges, int a, int b, int groupCount)
        {
            if (a == b) return;

            var key = a < b ? (long)a * groupCount + b : (long)b * groupCount + a;
            edges.TryGetValue(key, out var count);
            edges[key] = count + 1;
        }

        /// <summary>
        ///     Chains boundary edges into rings, marking each edge as it is consumed so no ring is reported twice.
        ///     A point with more than two boundary edges ends that walk - which is the honest result, because the
        ///     boundary there is not a ring.
        /// </summary>
        private static List<List<int>> BuildLoops(List<long> boundary, int groupCount, out int unchainedEdges)
        {
            var neighbours = new Dictionary<int, List<int>>(boundary.Count * 2);
            for (var i = 0; i < boundary.Count; i++)
            {
                var a = (int)(boundary[i] / groupCount);
                var b = (int)(boundary[i] % groupCount);

                Add(neighbours, a, b);
                Add(neighbours, b, a);
            }

            var loops = new List<List<int>>();
            var consumed = new HashSet<long>(boundary.Count);

            for (var i = 0; i < boundary.Count; i++)
            {
                if (consumed.Contains(boundary[i])) continue;

                var start = (int)(boundary[i] / groupCount);
                var previous = start;
                var current = (int)(boundary[i] % groupCount);
                consumed.Add(boundary[i]);

                var loop = new List<int> { start, current };

                while (current != start && loop.Count <= groupCount)
                {
                    if (!neighbours.TryGetValue(current, out var options) || options.Count != 2)
                        break;

                    var step = options[0] == previous ? options[1] : options[0];
                    if (step == previous) break;

                    var key = current < step ? (long)current * groupCount + step : (long)step * groupCount + current;
                    if (!consumed.Add(key)) break;

                    loop.Add(step);
                    previous = current;
                    current = step;
                }

                if (loop.Count >= 3)
                {
                    // Drop the repeated closing vertex. The walk seeds `loop` with `start` and then appends every step
                    // including the one that returns to it, so each ring ended with loop[0] == loop[^1]. That gave the
                    // smoothing pass ITSELF as one of a point's two ring neighbours (0.75 self + 0.25 one other instead
                    // of 0.5 + 0.25 + 0.25) - a kink at one point of every opening - and double-counted the point in
                    // Shut's centroid and in the rim counts.
                    if (loop.Count > 3 && loop[0] == loop[loop.Count - 1]) loop.RemoveAt(loop.Count - 1);
                    loops.Add(loop);
                }
            }

            unchainedEdges = boundary.Count - consumed.Count;
            return loops;
        }

        private static void Add(Dictionary<int, List<int>> map, int from, int to)
        {
            if (!map.TryGetValue(from, out var list))
            {
                list = new List<int>(2);
                map[from] = list;
            }

            if (!list.Contains(to)) list.Add(to);
        }

        private static float LinearLength(List<int> loop, Vector3[] centres)
        {
            var length = 0f;
            for (var i = 0; i < loop.Count; i++)
                length += Vector3.Distance(centres[loop[i]], centres[loop[(i + 1) % loop.Count]]);
            return length;
        }

        private static float MeanZ(List<int> loop, Vector3[] centres)
        {
            var sum = 0f;
            for (var i = 0; i < loop.Count; i++) sum += centres[loop[i]].z;
            return sum / Mathf.Max(1, loop.Count);
        }
    }
}
#endif

