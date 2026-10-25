#if UNITY_EDITOR
// UmaGarmentShell.cs
// Puts the cloth ON the offset surface: one pass that aims every vertex at the body plus a clearance, with the
// displacement SMOOTHED across the garment rather than solved per vertex.
//
// WHY THIS REPLACES THE OLD CLEARANCE. The previous Clearance() only touched vertices that were INSIDE the body - it pushed
// them to 0.35x clearance and left everything else alone - so it never brought cloth onto the shell. Shrinkwrap then did
// the real placement vertex by vertex, and measured per-pass movement on this garment shows what that cost:
//
//     clearance1   1572 vert(s) moved, mean 38.3 mm, max 111.9 mm
//     shrinkwrap   2051 vert(s) moved, mean 21.0 mm, max 122.3 mm
//     relax        2053 vert(s) moved, mean 18.3 mm, max 115.9 mm      <- everything after it moved < 1 mm
//
// Three passes moving the cloth 2-12 cm each are three passes disagreeing about where it goes. The cause is that a
// per-vertex nearest-point projection is NOT a smooth field: two adjacent vertices can find opposite walls of a crease and
// jump apart by 10 cm, which is exactly the bumpiness the relax pass then spends 18 mm smoothing out.
//
// So the field is smoothed before it is applied. Neighbours then move together, the shell comes out smooth by
// construction, and the later passes have little left to correct - which is measurable: the number to watch is the total
// movement after this pass.
//
// IT IS DELIBERATELY DAMPED AND STEPPED. A vertex may move MaxStepMetres per iteration and the field is applied at
// Damping, so a single vertex cannot be flung even if its nearest surface is far away; it converges over iterations
// instead. Positions are welded per position group every iteration, so a UV seam cannot crack.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Places the garment on the body's offset surface with a smoothed displacement field.</summary>
    public static class UmaGarmentShell
    {
        /// <summary>Iterations. Each is one projection, one smoothing and one damped application.</summary>
        /// <summary>
        ///     Iterations. Six was not enough: the pass exited with a largest step of 18.7 mm and only 48% of vertices within
        ///     2 mm of the target, so it was still converging when it stopped - and the passes after it inherited the
        ///     remaining error.
        /// </summary>
        private const int Passes = 14;

        /// <summary>How much of the smoothed field is applied per iteration.</summary>
        /// <summary>
        ///     How much of the smoothed field is applied per iteration. Higher with more iterations: smoothing already damps
        ///     the field, so 0.75 on top of it converged too slowly.
        /// </summary>
        private const float Damping = 0.9f;

        /// <summary>
        ///     Largest move any single vertex may make in one iteration. Measured need: the un-smoothed projection moved
        ///     individual vertices up to 112 mm in one go, and those are the ones that produced the bumps relax had to fix.
        /// </summary>
        private const float MaxStepMetres = 0.025f;

        /// <summary>Smoothing passes over the displacement field, and how much of its own value a vertex keeps.</summary>
        private const int SmoothPasses = 2;

        private const float SelfWeight = 0.4f;

        /// <summary>
        ///     Whether to force each opening back to its source circumference. Off by default; see the call site for the
        ///     measurement that turned it off.
        /// </summary>
        public static bool RestoreOpeningPerimeters;

        /// <summary>
        ///     Whether to re-seat openings as rings by marching out from each ring's centroid. Off; only correct where the
        ///     centroid is inside the limb, which it is not for a collar.
        /// </summary>
        public static bool PlaceRingsByCentroid;

        /// <summary>How close to the target counts as "on the shell", for the report.</summary>
        private const float OnShellToleranceMetres = 0.002f;

        /// <summary>Passes of the hard outward guarantee. A push can expose a closer surface, so it needs to settle.</summary>
        private const int EnforcePasses = 6;

        /// <summary>No facet is skipped by the shell's chord clear: the shell owns the whole surface it produces.</summary>
        private const float NoFacetSkipMetres = 10f;

        private const float ChordStepMetres = 0.02f;
        private const float ChordBudgetMetres = 0.05f;
        private const int ChordPasses = 8;

        /// <summary>Whether the shell also flattens folds, rather than leaving them to a later pass.</summary>
        /// <summary>
        ///     Whether the shell also flattens folds. OFF, and measured: doing it here took on-shell accuracy from 72.5% to
        ///     63.8% and chords from 8 to 16, to save 6 folds - the relax pulls cloth off the shell it had just been placed
        ///     on. A separate relax pass is where this belongs, if it belongs anywhere.
        /// </summary>
        public static bool RelaxFolds;

        public sealed class Report
        {
            public int Vertices;
            public int OnShell;
            public int Passes;
            public int Moved;
            public int RimVertices;

            /// <summary>How many opening vertices had to be moved back out to restore their ring's circumference.</summary>
            public int Restored;

            /// <summary>Openings re-seated as body-hugging rings.</summary>
            public int RingsPlaced;

            /// <summary>Vertices the hard guarantee had to push out of the body after the smoothed placement.</summary>
            public int SnappedOut;

            /// <summary>Triangles the shell had to rewind after its own placement flipped them.</summary>
            public int Rewound;

            /// <summary>Triangles still cutting into the body after the shell's own chord clear.</summary>
            public int ChordsLeft;

            /// <summary>Folds left after the shell's own relax.</summary>
            public int FoldsAfter;

            /// <summary>Per opening: "0.350 m -> 0.181 m -> 0.350 m" - before, worst, after.</summary>
            public readonly List<string> OpeningReport = new List<string>();
            public float MeanDeviationMetres;
            public float MaxStepMetres;
            public float ClearanceMetres;

            public float OnShellFraction => Vertices > 0 ? (float)OnShell / Vertices : 0f;

            public string Describe() =>
                "shell: " + Passes + " pass(es), " + Moved + " vertex move(s), " + RimVertices +
                " rim vertex/vertices held out, " + SnappedOut + " snapped back out of the body, " + Rewound +
                " rewound, " + ChordsLeft + " chord(s) left cutting, " + RingsPlaced + " ring(s) re-seated, " +
                Restored + " restored to the source circumference, largest step " +
                (MaxStepMetres * 1000f).ToString("F1") + " mm; folds after " + FoldsAfter + "; on-shell " + OnShell +
                "/" + Vertices + " (" + (OnShellFraction * 100f).ToString("F1") + "%), mean deviation " +
                (MeanDeviationMetres * 1000f).ToString("F1") + " mm from the " +
                (ClearanceMetres * 1000f).ToString("F1") + " mm target" +
                (OpeningReport.Count > 0 ? "; openings: " + string.Join("; ", OpeningReport) : string.Empty);
        }

        /// <summary>Applies the shell placement in place and reports how close it got.</summary>
        public static Report Apply(
            Vector3[] moved, int[] triangles, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            var report = new Report
            {
                Vertices = moved?.Length ?? 0,
                ClearanceMetres = clearanceMetres
            };

            if (moved == null || moved.Length == 0 || triangles == null || triangles.Length < 3 || query == null)
                return report;

            var graph = UmaVertexNeighbours.Build(moved.Length, triangles, moved);
            var field = new Vector3[moved.Length];

            // AN OPENING IS NOT CLOTH TO BE PLACED. A sleeve opening or a collar is a RING whose job is to stay a ring;
            // projecting it onto the arm like any other vertex pulls the ring in and closes it - measured on the first
            // shell build, the arm rings collapsed while the neck ring (whose nearest body surface happens to sit where the
            // ring belongs) stayed right. Rims are therefore pushed OUT when they are too close, but never pulled IN.
            var rim = FindRimVertices(triangles, moved, out var rimCount);
            report.RimVertices = rimCount;

            // REMEMBER EVERY OPENING'S PERIMETER BEFORE ANYTHING MOVES. An independent nearest-point projection closes a ring
            // up - its vertices each find their own way onto the arm - and no amount of "don't pull rims inward" fixes that,
            // because a ring collapses by its vertices moving TANGENTIALLY around it, not by moving toward the body. The
            // source's own circumference is the right target: it is the opening the designer actually made.
            // BUILT ONLY WHEN ONE OF THE TWO RING FEATURES BELOW WILL READ IT. Both are off, and FindRimLoops costs a full
            // position-group build plus an edge dictionary over three times the triangle count on every fit - and the mesh
            // it measures is read by nothing else.
            List<List<int>> loops = null;
            float[] perimeters = null;
            if (PlaceRingsByCentroid || RestoreOpeningPerimeters)
            {
                loops = FindRimLoops(triangles, moved);
                if (RestoreOpeningPerimeters)
                {
                    perimeters = new float[loops.Count];
                    for (var i = 0; i < loops.Count; i++) perimeters[i] = LoopPerimeter(loops[i], moved);
                }
            }

            for (var pass = 0; pass < Passes; pass++)
            {
                var movedThisPass = BuildField(moved, query, clearanceMetres, field, rim);

                // Smoothed BEFORE it is applied: this is the whole difference from a per-vertex projection.
                graph.Smooth(field, SmoothPasses, SelfWeight);
                HoldRingsRigid(field, rim, graph);
                WeldField(field, moved);

                var largest = ApplyField(moved, field);
                report.Moved += movedThisPass;

                if (largest > report.MaxStepMetres) report.MaxStepMetres = largest;
                report.Passes++;

                // Converged: nothing left to move at a scale that matters.
                if (largest < 0.0005f) break;
            }

            // Each opening is re-seated as a RING THAT FOLLOWS THE BODY in its own plane: for every rim vertex, march out
            // from the ring centre along that vertex's radial direction until the body is left behind, and put the vertex
            // at arm-surface + clearance. This is the constraint the user described - "the top of the loop at the top of the
            // arm and the bottom at the underside" - expressed as a rule instead of hoped for: a nearest-surface
            // projection does not preserve which side of the arm a vertex is on, this does, because the direction comes
            // from the ring itself.
            // OFF BY DEFAULT, and measured. Marching outward from the ring's CENTRE only finds the correct surface where that
            // centre is inside the limb. It is not: the collar's centroid sits inside the neck and chest, so the march crosses
            // the torso interior and leaves at ~190 mm - the ring came out at 1203 mm against a 454 mm source, and the sleeve
            // rings at 1218 mm. What this needs is the ARM AXIS (arm bone head to forearm bone head), so "outward" is
            // measured from the limb the opening belongs to rather than from a centroid that may be inside the torso.
            if (PlaceRingsByCentroid)
                PlaceRingsOnBody(loops, moved, query, clearanceMetres, report);

            // OFF BY DEFAULT. Measured: scaling each ring back to its source circumference in its own plane took the fitted
            // mesh from 5 open loops to 80 and folds from 6 to 17, because the ring's vertices are welded to the rest of the
            // garment - moving them radially tears every triangle that touches the rim. Kept so the idea can be tested
            // again with a constraint that moves the ring WITH its border, and off until then.
            if (RestoreOpeningPerimeters)
                report.Restored = RestorePerimeters(loops, perimeters, moved, query, clearanceMetres, report);

            // THE GUARANTEE, UNSMOOTHED. The damped field above places the cloth well but CANNOT promise the body is out of
            // it: the smoothing averages a lone deep vertex's correction away against its neighbours, so 14 iterations left
            // 102 vertices up to 75 mm INSIDE the body. The whole point of the shell is that it satisfies the body by itself,
            // so the last thing it does is push every remaining interior vertex straight out - the one operation that must
            // not be smoothed.
            report.SnappedOut = EnforceOutside(moved, query, clearanceMetres);

            // WINDING BELONGS HERE TOO. The hard pushes cross vertices over each other in tight places, which flips triangles:
            // measured on the shell alone, 288 of 1982 (14.5%) faced into the body. Rewinding is not a cosmetic fix - a
            // backwards triangle is culled from outside, so it shows the body through the cloth.
            // CHORDS, HERE RATHER THAN LATER. Every vertex can be outside the body while the TRIANGLE between three of them
            // cuts through it, which on this garment's 200 mm facets is the largest remaining defect: 26 triangles, deepest
            // 57 mm, all of them at the collar. A pass that only guarantees vertices is therefore not a complete placement,
            // so the shell clears its own chords and re-establishes the guarantee after the push.
            report.ChordsLeft = ClearChords(moved, triangles, query);

            // FOLDS ARE THE SHELL'S TOO. Flattening a triangle that faces into the body is the last thing the old pipeline's
            // relax pass did, and leaving it out is what left 23 folds. It runs INSIDE the shell so placement, penetration,
            // winding, chords and folds all come from one pass and the later ones have nothing left to correct.
            if (RelaxFolds) report.FoldsAfter = UmaGarmentRelax.Apply(moved, triangles, query).FlippedAfter;

            report.SnappedOut += EnforceOutside(moved, query, clearanceMetres);
            report.Rewound = UmaGarmentWinding.Fix(moved, triangles, query);

            Measure(moved, query, clearanceMetres, report);
            return report;
        }

        /// <summary>Desired displacement per vertex, clamped so no single iteration can fling a vertex.</summary>
        private static int BuildField(
            Vector3[] moved, UmaBodySurfaceQuery query, float clearanceMetres, Vector3[] field, bool[] rim)
        {
            var wanted = 0;

            for (var i = 0; i < moved.Length; i++)
            {
                if (!query.TryClosest(moved[i], out var hit))
                {
                    field[i] = Vector3.zero;
                    continue;
                }

                // Rims are handled AFTER this loop, as a whole ring - see HoldRingsRigid. Leaving them in the per-vertex
                // projection is what inflated the hem and collar by 51% and 97% (measured), because "push out if inside"
                // applied to a ring whose centre is off the body simply expands it.
                if (rim != null && rim[i])
                {
                    field[i] = Vector3.zero;
                    continue;
                }

                // Straight to the offset surface, ALONG THE BODY NORMAL. The normal, not the direction to the nearest
                // point: that direction points somewhere arbitrary for a vertex inside a concavity, which is how an
                // earlier version drove vertices deeper into the arm.
                var target = hit.Point + hit.Normal * clearanceMetres;
                var delta = target - moved[i];
                var length = delta.magnitude;
                if (length < 1e-6f)
                {
                    field[i] = Vector3.zero;
                    continue;
                }

                wanted++;
                field[i] = length > MaxStepMetres ? delta * (MaxStepMetres / length) : delta;
            }

            return wanted;
        }

        /// <summary>Applies the field damped, returning the largest move it actually made.</summary>
        private static float ApplyField(Vector3[] moved, Vector3[] field)
        {
            var largest = 0f;

            for (var i = 0; i < moved.Length; i++)
            {
                var step = field[i] * Damping;
                if (step.sqrMagnitude <= 0f) continue;

                moved[i] += step;
                var length = step.magnitude;
                if (length > largest) largest = length;
            }

            return largest;
        }

        /// <summary>
        ///     Assembles the garment's open boundary into closed loops of POSITION GROUPS, so a ring can be treated as one
        ///     object rather than as a set of unrelated rim vertices.
        /// </summary>
        private static List<List<int>> FindRimLoops(int[] triangles, Vector3[] vertices)
        {
            var loops = new List<List<int>>();
            if (triangles == null || vertices == null || triangles.Length < 3) return loops;

            var groups = UmaPositionGroups.Build(
                vertices, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);
            if (groupCount <= 0) return loops;

            var edges = new Dictionary<long, int>(triangles.Length);
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                CountEdge(edges, groups, triangles[t], triangles[t + 1]);
                CountEdge(edges, groups, triangles[t + 1], triangles[t + 2]);
                CountEdge(edges, groups, triangles[t + 2], triangles[t]);
            }

            var neighbours = new Dictionary<int, List<int>>();
            foreach (var pair in edges)
            {
                if (pair.Value != 1) continue;

                var a = (int)(pair.Key >> 32);
                var b = (int)(pair.Key & 0xFFFFFFFF);
                Link(neighbours, a, b);
                Link(neighbours, b, a);
            }

            var visited = new HashSet<int>();
            foreach (var start in neighbours.Keys)
            {
                if (visited.Contains(start)) continue;

                var loop = new List<int>();
                var current = start;
                while (current >= 0 && visited.Add(current))
                {
                    loop.Add(current);

                    var next = -1;
                    var list = neighbours[current];
                    for (var i = 0; i < list.Count; i++)
                        if (!visited.Contains(list[i]))
                        {
                            next = list[i];
                            break;
                        }

                    current = next;
                }

                if (loop.Count >= 3) loops.Add(loop);
            }

            return loops;
        }

        private static void Link(Dictionary<int, List<int>> map, int from, int to)
        {
            if (!map.TryGetValue(from, out var list))
            {
                list = new List<int>(2);
                map[from] = list;
            }

            if (!list.Contains(to)) list.Add(to);
        }

        /// <summary>Circumference of one opening, through its position centres.</summary>
        private static float LoopPerimeter(List<int> loop, Vector3[] vertices)
        {
            var total = 0f;
            for (var i = 0; i < loop.Count; i++)
                total += Vector3.Distance(vertices[loop[i]], vertices[loop[(i + 1) % loop.Count]]);

            return total;
        }

        /// <summary>
        ///     Scales each opening back to its source circumference, about the loop's own centre and IN ITS OWN PLANE.
        ///     <para>
        ///     THIS IS THE RING CONSTRAINT. A ring collapses by its vertices sliding tangentially, which no inward/outward
        ///     rule can prevent - the fix is to hold the circumference itself. Scaling only in the loop's plane leaves the
        ///     ring free to sit at whatever clearance the body needs, which is what makes this compatible with the shell
        ///     projection instead of fighting it.
        ///     </para>
        /// </summary>
        private static int RestorePerimeters(
            List<List<int>> loops, float[] original, Vector3[] vertices, UmaBodySurfaceQuery query,
            float clearanceMetres, Report report)
        {
            var restored = 0;

            for (var l = 0; l < loops.Count; l++)
            {
                var loop = loops[l];
                var source = original[l];
                if (loop.Count < 3 || source <= 1e-4f) continue;

                var current = LoopPerimeter(loop, vertices);
                if (current <= 1e-4f) continue;

                // A ring that is already within 3% of the source circumference is left alone: the correction is below the
                // mesh's own resolution and moving it would only add noise.
                var ratio = source / current;
                if (ratio > 0.97f && ratio < 1.03f)
                {
                    report.OpeningReport.Add("opening " + l + " held at " + source.ToString("F3") + " m");
                    continue;
                }

                ratio = Mathf.Clamp(ratio, 0.4f, 2.5f);

                var centre = Vector3.zero;
                for (var i = 0; i < loop.Count; i++) centre += vertices[loop[i]];
                centre /= loop.Count;

                var normal = LoopNormal(loop, vertices, centre);

                for (var i = 0; i < loop.Count; i++)
                    vertices[loop[i]] = centre + Vector3.ProjectOnPlane(vertices[loop[i]] - centre, normal) * ratio +
                                        Vector3.Dot(vertices[loop[i]] - centre, normal) * normal;

                restored += loop.Count;
                report.OpeningReport.Add("opening " + l + ": " + source.ToString("F3") + " m -> " +
                                         current.ToString("F3") + " m -> " +
                                         LoopPerimeter(loop, vertices).ToString("F3") + " m");
            }

            return restored;
        }

        /// <summary>Plane of a ring, from the largest triangle its centre makes with two of its points.</summary>
        private static Vector3 LoopNormal(List<int> loop, Vector3[] vertices, Vector3 centre)
        {
            var best = Vector3.zero;
            var bestArea = 0f;

            for (var i = 1; i + 1 < loop.Count; i++)
            {
                var normal = Vector3.Cross(vertices[loop[i]] - centre, vertices[loop[i + 1]] - centre);
                if (normal.sqrMagnitude <= bestArea) continue;

                bestArea = normal.sqrMagnitude;
                best = normal;
            }

            return bestArea > 1e-12f ? best.normalized : Vector3.up;
        }

        /// <summary>
        ///     Gives every rim vertex the SAME displacement as the ring it belongs to, taken from the cloth around it, so an
        ///     opening translates rigidly instead of growing, shrinking or pinching.
        ///     <para>
        ///     Measured why this matters, per opening circumference across the pass: the hem went 958 -> 1449 mm and the
        ///     collar 454 -> 896 mm under a "push out if inside, never pull in" rule, and the sleeve rings lose 22% later in
        ///     the boundary pass. Neither growing nor collapsing is right - an opening is a RING, and a ring moved by a
        ///     single translation keeps its size exactly.
        ///     </para>
        ///     <para>
        ///     The motion is taken from NON-RIM neighbours so a ring cannot drive itself, then averaged along the ring so
        ///     every vertex of it ends up agreeing; a ring is only a few dozen vertices, so this is a handful of passes over
        ///     a handful of points.
        /// </para>
        /// </summary>
        public static void HoldRingsRigid(Vector3[] field, bool[] rim, UmaVertexNeighbours graph)
        {
            if (rim == null) return;

            // 1. Each rim vertex adopts the mean motion of the cloth around it.
            for (var i = 0; i < field.Length; i++)
            {
                if (!rim[i]) continue;

                var sum = Vector3.zero;
                var count = 0;
                var neighbours = graph.CountOf(i);

                for (var n = 0; n < neighbours; n++)
                {
                    var other = graph.NeighbourAt(i, n);
                    if (other < 0 || other >= field.Length || rim[other]) continue;

                    sum += field[other];
                    count++;
                }

                field[i] = count > 0 ? sum / count : Vector3.zero;
            }

            // 2. Average along the ring so the whole opening agrees on one vector.
            const int ringPasses = 12;

            for (var pass = 0; pass < ringPasses; pass++)
            {
                for (var i = 0; i < field.Length; i++)
                {
                    if (!rim[i]) continue;

                    var sum = field[i];
                    var count = 1;
                    var neighbours = graph.CountOf(i);

                    for (var n = 0; n < neighbours; n++)
                    {
                        var other = graph.NeighbourAt(i, n);
                        if (other < 0 || other >= field.Length || !rim[other]) continue;

                        sum += field[other];
                        count++;
                    }

                    if (count > 1) field[i] = sum / count;
                }
            }
        }

        /// <summary>
        ///     Re-seats each opening as a ring hugging the body in the opening's own plane.
        ///     <para>
        ///     For each rim vertex: its radial direction is taken from the ring's centre (projected into the ring's plane),
        ///     then the body surface is found along that direction by marching outward from the centre. Placing the vertex at
        ///     that surface plus clearance means the ring keeps its ANGULAR ORDER - the top of the loop stays on the top of
        ///     the arm and the underside stays underneath - which is what a per-vertex nearest-surface projection cannot
        ///     promise, and is why the sleeve rings collapsed onto the arm.
        ///     </para>
        ///     <para>
        ///     It follows the body's actual cross-section rather than imposing a circle, so an oval arm, or a collar over a
        ///     neck that is not round, still fits.
        ///     </para>
        /// </summary>
        private static void PlaceRingsOnBody(
            List<List<int>> loops, Vector3[] vertices, UmaBodySurfaceQuery query, float clearanceMetres, Report report)
        {
            if (loops == null || loops.Count == 0 || query == null) return;

            for (var l = 0; l < loops.Count; l++)
            {
                var loop = loops[l];
                if (loop.Count < 6) continue;

                var centre = Vector3.zero;
                for (var i = 0; i < loop.Count; i++) centre += vertices[loop[i]];
                centre /= loop.Count;

                var normal = LoopNormal(loop, vertices, centre);
                var before = LoopPerimeter(loop, vertices);
                var placed = 0;

                for (var i = 0; i < loop.Count; i++)
                {
                    var index = loop[i];
                    var radial = Vector3.ProjectOnPlane(vertices[index] - centre, normal);
                    if (radial.sqrMagnitude < 1e-8f) continue;

                    var direction = radial.normalized;
                    if (!TryBodyRadiusAlong(centre, direction, query, out var radius)) continue;

                    vertices[index] = centre + direction * (radius + clearanceMetres);
                    placed++;
                }

                if (placed == 0) continue;

                report.RingsPlaced++;
                report.OpeningReport.Add("opening " + l + ": " + (before * 1000f).ToString("F0") + " -> " +
                                         (LoopPerimeter(loop, vertices) * 1000f).ToString("F0") + " mm (" +
                                         placed + "/" + loop.Count + " rim vertices)");
            }
        }

        /// <summary>
        ///     Distance from <paramref name="origin" /> along <paramref name="direction" /> to where the body surface is:
        ///     marches outward in 5 mm steps and reports the first step that is outside the body.
        /// </summary>
        private static bool TryBodyRadiusAlong(
            Vector3 origin, Vector3 direction, UmaBodySurfaceQuery query, out float radius)
        {
            radius = 0f;

            const float step = 0.005f;
            const float limit = 0.25f;

            for (var t = step; t <= limit; t += step)
            {
                if (!query.TryClosest(origin + direction * t, out var hit)) continue;
                if (hit.SignedDistance < 0f) continue;

                radius = t;
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Marks every vertex that sits on an open boundary of the garment - an edge used by exactly one triangle,
        ///     computed over WELDED positions because this mesh splits every UV corner into its own index.
        /// </summary>
        public static bool[] FindRimVertices(int[] triangles, Vector3[] vertices, out int count)
        {
            count = 0;
            if (triangles == null || vertices == null || triangles.Length < 3) return null;

            var groups = UmaPositionGroups.Build(
                vertices, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);
            if (groupCount <= 0) return null;

            var edges = new Dictionary<long, int>(triangles.Length);
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                CountEdge(edges, groups, triangles[t], triangles[t + 1]);
                CountEdge(edges, groups, triangles[t + 1], triangles[t + 2]);
                CountEdge(edges, groups, triangles[t + 2], triangles[t]);
            }

            var rimGroups = new bool[groupCount];
            foreach (var pair in edges)
            {
                if (pair.Value != 1) continue;

                var a = (int)(pair.Key >> 32);
                var b = (int)(pair.Key & 0xFFFFFFFF);
                if (a >= 0 && a < groupCount) rimGroups[a] = true;
                if (b >= 0 && b < groupCount) rimGroups[b] = true;
            }

            var rim = new bool[vertices.Length];
            for (var i = 0; i < vertices.Length; i++)
            {
                var group = groups[i];
                if (group < 0 || group >= groupCount || !rimGroups[group]) continue;

                rim[i] = true;
                count++;
            }

            return rim;
        }

        private static void CountEdge(Dictionary<long, int> edges, int[] groups, int from, int to)
        {
            var a = groups[from];
            var b = groups[to];
            if (a == b || a < 0 || b < 0) return;

            var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            edges.TryGetValue(key, out var count);
            edges[key] = count + 1;
        }

        /// <summary>
        ///     Averages the field over each position group and writes it back to every copy, so coincident seam vertices
        ///     receive the same displacement. Without this a seam moves half its vertices and opens a crack.
        /// </summary>
        private static void WeldField(Vector3[] field, Vector3[] moved)
        {
            var groups = UmaPositionGroups.Build(
                moved, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);
            if (groupCount <= 0) return;

            var sums = new Vector3[groupCount];
            var counts = new int[groupCount];

            for (var i = 0; i < field.Length; i++)
            {
                var group = groups[i];
                if (group < 0 || group >= groupCount) continue;

                sums[group] += field[i];
                counts[group]++;
            }

            for (var i = 0; i < field.Length; i++)
            {
                var group = groups[i];
                if (group < 0 || group >= groupCount || counts[group] == 0) continue;
                field[i] = sums[group] / counts[group];
            }
        }

        /// <summary>How much of the garment actually ended up within tolerance of the target shell.</summary>
        /// <summary>
        ///     Pushes triangle corners until the cloth stops cutting through the body. Runs with NO facet-size skip and a
        ///     budget that can reach the deepest chord, because the shell is responsible for the surface it produces.
        /// </summary>
        private static int ClearChords(Vector3[] moved, int[] triangles, UmaBodySurfaceQuery query)
        {
            var chord = UmaGarmentChord.Apply(
                moved, triangles, query, null, NoFacetSkipMetres, ChordStepMetres, ChordBudgetMetres, ChordPasses);

            return chord.CuttingAfter;
        }

        /// <summary>
        ///     Pushes every vertex that is still inside the body out to the clearance target, with no smoothing. Runs to a
        ///     fixed point because a push can bring a different surface closer - in a crease two walls compete and the pass
        ///     has to settle on the position that satisfies both, or neither if the gap is narrower than 2x clearance.
        /// </summary>
        private static int EnforceOutside(Vector3[] moved, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            var total = 0;

            for (var pass = 0; pass < EnforcePasses; pass++)
            {
                var movedThisPass = 0;

                for (var i = 0; i < moved.Length; i++)
                {
                    if (!query.TryClosest(moved[i], out var hit)) continue;
                    if (hit.SignedDistance >= 0f) continue;
                    if (hit.Normal.sqrMagnitude <= 1e-8f) continue;

                    // Along the surface normal: outward by definition, so this can never drive a vertex deeper. The old
                    // clearance pass used the direction to the nearest point, which points inward for an interior vertex.
                    moved[i] = hit.Point + hit.Normal * clearanceMetres;
                    movedThisPass++;
                }

                total += movedThisPass;
                if (movedThisPass == 0) break;
            }

            return total;
        }

        private static void Measure(Vector3[] moved, UmaBodySurfaceQuery query, float clearanceMetres, Report report)
        {
            var total = 0f;
            var counted = 0;
            var onShell = 0;

            for (var i = 0; i < moved.Length; i++)
            {
                if (!query.TryClosest(moved[i], out var hit)) continue;

                var deviation = Mathf.Abs(hit.SignedDistance - clearanceMetres);
                total += deviation;
                counted++;
                if (deviation <= OnShellToleranceMetres) onShell++;
            }

            report.OnShell = onShell;
            report.MeanDeviationMetres = counted > 0 ? total / counted : 0f;
        }
    }
}
#endif
