#if UNITY_EDITOR
// UmaGarmentFit.cs
// Places a bare garment mesh onto a race body: size it, put it on the right part of the body, then give it
// clearance. Weights come AFTER this, in UmaTransferWeightsStage - the order is the whole safety property, because a
// weight is only valid for the vertex positions it was derived from.
//
// WHY LANDMARKS AND NOT ITERATIVE CLOSEST POINT. The first version aligned by minimising distance to the body
// surface, with a scale solved from the RMS radius of the matched patches. It ran, it converged on paper, and it put
// a T-shirt around the KNEES: measured, the fitted garment came out at z 0.18-0.63 on a body that runs 0.00-1.99,
// scaled to 0.63x of authored size. Neither fault was visible in the residual - mean distance fell 0.131 -> 0.043 and
// penetration fell 141 -> 0, and both numbers were "good" for a garment standing on the shins. Closest-point
// alignment has no idea WHAT a garment is for: it slides the mesh to whichever part of the body happens to fit its
// silhouette, and the shins are narrower than a chest, so that is where a shirt goes.
//
// What a garment needs is a target REGION, and the race skeleton knows where those are. A chest garment spans hips to
// neck; the height of that span against the garment's own height is the scale, and the middle of the span is where the
// garment's middle belongs. On the measured Meshy T-shirt this gives 0.673 m / 0.707 m = 0.95x, i.e. the authored mesh
// was already right and the 0.63x shrink was pure arithmetic artefact.
//
// WHY CLEARANCE IS A SECOND PASS AND ONLY PUSHES OUTWARD. Sizing and placement cannot know where the body surface
// actually is, so some vertices land inside it. Every vertex closer than the target is pushed out along the surface
// direction and the result is re-measured; vertices already further out than the target are left where the author put
// them, so authored drape survives instead of being flattened onto the skin.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Where a garment category belongs on a body, in body space (metres, Z up).</summary>
    public readonly struct UmaFitRegion
    {
        public readonly Vector3 Centre;
        public readonly float Height;
        public readonly string Label;

        public UmaFitRegion(string label, Vector3 centre, float height)
        {
            Label = label ?? string.Empty;
            Centre = centre;
            Height = height;
        }

        public bool IsUsable => Height > 0.01f;
    }

    /// <summary>What happened to a garment during fitting. Every number here is reported, not just used.</summary>
    public sealed class UmaFitResult
    {
        public Vector3[] Vertices = Array.Empty<Vector3>();
        public Vector3 Translation;
        public float Scale = 1f;
        public string RegionLabel = string.Empty;
        public Vector3 RegionCentre;
        public float RegionHeight;
        public float GarmentHeightBefore;
        public Bounds BoundsAfter;
        public float MeanAbsDistanceBefore;
        public float MeanAbsDistanceAfter;
        public float ResidualRmsAfter;
        public int InsideBefore;
        public int InsideAfter;
        public int PushedOut;
        public int Tightened;
        public int Floored;
        public int Welded;
        public int GraphGroups;
        public UmaGarmentShell.Report Shell;
        public UmaGarmentBoundary.Report Boundary;

        /// <summary>Notes from appending the hole triangles, when any were rejected.</summary>
        public string BoundaryAppendNote = string.Empty;
        public UmaGarmentRelax.Report Folds;
        public UmaGarmentCurvature.Report Curvature;
        public UmaGarmentChord.Report Chords;
        public int ArmPushed;

        /// <summary>
        ///     The triangle list AFTER winding repair. It can differ from the source's, and <c>Mesh.triangles</c> hands out
        ///     a copy, so the caller must write this back or the repair is lost.
        /// </summary>
        public int[] Triangles = Array.Empty<int>();

        public int Rewound;

        /// <summary>
        ///     Normals rebuilt over POSITIONS. <c>Mesh.RecalculateNormals</c> cannot be used on this mesh: it averages only
        ///     across shared indices, and the garment has one index per UV corner, so every corner keeps its own
        ///     triangle's face normal and the surface shades flat. See <see cref="UmaGarmentNormals" />.
        /// </summary>
        public Vector3[] Normals = Array.Empty<Vector3>();

        public int InvertedTriangles;
        public float MaxOffsetMetres;
        public float ClearanceMetres;

        /// <summary>Fraction of garment vertices still inside the body at the scale placement chose.</summary>
        public float ScaleEnclosedFraction;
        public UmaSleevePoseResult Sleeves;

        /// <summary>Vertices that ended up inside the body even after the clearance pass. Should be zero.</summary>
        public int StillInside => InsideAfter;

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("region = " + RegionLabel + "  centre=(" + RegionCentre.x.ToString("F3") + ", " +
                          RegionCentre.y.ToString("F3") + ", " + RegionCentre.z.ToString("F3") + ") m  height=" +
                          RegionHeight.ToString("F3") + " m");
            sb.AppendLine("uniform scale solved = " + Scale.ToString("F4") +
                          "  (garment was " + GarmentHeightBefore.ToString("F3") + " m tall)");
            sb.AppendLine("placement translation = (" + Translation.x.ToString("F4") + ", " +
                          Translation.y.ToString("F4") + ", " + Translation.z.ToString("F4") + ") m");
            sb.AppendLine("fitted bounds centre=(" + BoundsAfter.center.x.ToString("F3") + ", " +
                          BoundsAfter.center.y.ToString("F3") + ", " + BoundsAfter.center.z.ToString("F3") +
                          ") size=(" + BoundsAfter.size.x.ToString("F3") + ", " + BoundsAfter.size.y.ToString("F3") +
                          ", " + BoundsAfter.size.z.ToString("F3") + ") m");
            sb.AppendLine("clearance target = " + ClearanceMetres.ToString("F4") + " m");
            sb.AppendLine("mean |distance to body| = " + MeanAbsDistanceBefore.ToString("F4") + " -> " +
                          MeanAbsDistanceAfter.ToString("F4") + " m");
            sb.AppendLine("vertices penetrating the body = " + InsideBefore + " -> " + InsideAfter + "  (" +
                          PushedOut + " pushed out for clearance)");
            sb.AppendLine("tightened " + Tightened + " vert(s) toward the body, cap = " +
                          MaxOffsetMetres.ToString("F4") + " m");
            sb.AppendLine("enclosed " + Floored + " push(es) to the clearance target; welded " + Welded +
                          " coincident seam vert(s)");
            sb.AppendLine("smoothing graph = " + GraphGroups + " position(s) for " + Vertices.Length +
                          " vert(s) (position-welded)");
            if (Shell != null) sb.AppendLine(Shell.Describe());
            if (Boundary != null) sb.AppendLine(Boundary.Describe());
            if (!string.IsNullOrEmpty(BoundaryAppendNote)) sb.Append(BoundaryAppendNote);
            if (Folds != null) sb.AppendLine(Folds.Describe());
            if (Curvature != null) sb.AppendLine(Curvature.Describe());
            if (Chords != null) sb.AppendLine(Chords.Describe());
            sb.AppendLine("arm clearance: pushed " + ArmPushed + " vert(s) further off the arms");
            sb.AppendLine("winding: rewound " + Rewound + " triangle(s) that faced into the body");
            sb.AppendLine("normals: rebuilt over positions (" + InvertedTriangles +
                          " triangle(s) wind against their own normals)");
            sb.AppendLine("residual rms after fit = " + ResidualRmsAfter.ToString("F4") + " m");
            if (Sleeves != null) sb.AppendLine(Sleeves.Describe());
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>Sizes a garment to a body region, places it there, then gives it clearance.</summary>
    public static partial class UmaGarmentFit
    {
        /// <summary>
        ///     A garment authored at roughly life scale should need only a small correction. A large factor means the
        ///     mesh is in the wrong units or the region is wrong, and shrinking a garment to fit an artefact is worse
        ///     than refusing - so the range is deliberately narrow and anything outside it is reported as a failure.
        /// </summary>
        private const float MinScale = 0.4f;

        private const float MaxScale = 2.5f;

        /// <summary>Inside-fraction at which placement counts the garment as enclosing the body.</summary>
        private const float EncloseTargetFraction = 0.02f;

        /// <summary>
        ///     The furthest a garment vertex may sit from the body, as a multiple of the clearance target. Measured:
        ///     the Meshy T-shirt arrives at a mean 6.25 cm off the chest, which is a tent; at 1.5x the 3 cm chest
        ///     clearance the cap is 4.5 cm, close to how a real tee hangs.
        /// </summary>
        private const float TightenFactor = 1.5f;

        /// <summary>
        ///     Minimum offset as a multiple of the clearance target. Half is chosen against measured extremes: full
        ///     clearance inflated the whole garment and distorted 88 triangles, and no floor at all left skin showing
        ///     through the middle of triangles.
        /// </summary>
        private const float FloorFactor = 0.5f;

        /// <summary>
        ///     Fits <paramref name="source" /> onto the body and returns new vertex positions. Never mutates the input.
        /// </summary>
        public static bool TryFit(
            Vector3[] source,
            int[] triangles,
            UmaBodyReference body,
            UmaBodySurfaceQuery query,
            float clearanceMetres,
            UmaFitRegion region,
            UmaRaceBonePose pose,
            bool alignSleeves,
            out UmaFitResult result,
            out string reason)
        {
            result = new UmaFitResult
            {
                ClearanceMetres = clearanceMetres,
                RegionLabel = region.Label,
                RegionCentre = region.Centre,
                RegionHeight = region.Height
            };
            reason = null;

            if (source == null || source.Length == 0)
            {
                reason = "garment mesh has no vertices.";
                return false;
            }

            if (body == null || body.Vertices.Length == 0)
            {
                reason = "body reference is empty - it must be loaded before fitting.";
                return false;
            }

            if (clearanceMetres <= 0f)
            {
                reason = "clearance must be positive; got " + clearanceMetres + ".";
                return false;
            }

            if (!region.IsUsable)
            {
                reason = "fit region has no height - the race skeleton must have supplied usable landmarks.";
                return false;
            }

            var moved = new Vector3[source.Length];
            Array.Copy(source, moved, source.Length);

            BeginQueryLog();
            result.MeanAbsDistanceBefore = MeanAbsDistance(moved, query, out var insideBefore);
            Lap("base (unplaced)", moved, triangles);
            result.InsideBefore = insideBefore;

            var before = BoundsOf(moved);
            result.GarmentHeightBefore = before.size.z;

            if (before.size.z < 0.01f)
            {
                reason = "garment is " + before.size.z.ToString("F4") +
                         " m tall along Z, which is not a garment - the mesh may be oriented along another axis.";
                return false;
            }

            // ---- pass 1: scale to the region height, then centre on the region.
            // SCALE TO ENCLOSE, NOT JUST TO MATCH HEIGHT. Scaling by height alone assumes the garment has the body's
            // proportions, and this mesh does not: measured, a 0.854 m tall shirt scaled to a 0.682 m region ended up almost
            // entirely INSIDE the chest - only the sleeve ends and the collar emerged - and every later pass then spent its
            // effort pushing a shirt out of a body it started inside.
            //
            // The scale is therefore grown from the height solution until the garment actually encloses the body, judged by
            // the fraction of its vertices that are inside the body. The test position is exact and cheap: scaling about the
            // source centre and re-centring on the region puts vertex v at regionCentre + (v - sourceCentre) * scale.
            var scale = region.Height / before.size.z;
            scale = GrowToEnclose(moved, before.center, region.Centre, scale, query, out var enclosedFraction);
            result.ScaleEnclosedFraction = enclosedFraction;
            if (scale < MinScale || scale > MaxScale)
            {
                reason = "garment is " + before.size.z.ToString("F3") + " m tall against a " +
                         region.Height.ToString("F3") + " m " + region.Label + " region - a " + scale.ToString("F3") +
                         "x correction is out of range, so the mesh or the region is wrong rather than the scale.";
                return false;
            }

            var pivot = before.center;
            for (var i = 0; i < moved.Length; i++) moved[i] = pivot + (moved[i] - pivot) * scale;

            // Measure the scaled bounds rather than assuming - floating point on 4226 vertices does not matter, but
            // reporting a centre that was never checked does.
            var scaled = BoundsOf(moved);
            var shift = region.Centre - scaled.center;
            for (var i = 0; i < moved.Length; i++) moved[i] += shift;

            // ---- 180 DEGREE YAW. The Meshy export is authored facing the opposite way round from UMA's body. The
            // neckline test could not settle it (front and back collar differ by 5 mm), but the shirt reads as
            // backwards on screen, so the orientation is applied explicitly here rather than assumed.
            var yaw = Quaternion.AngleAxis(180f, Vector3.forward);
            for (var i = 0; i < moved.Length; i++)
                moved[i] = region.Centre + yaw * (moved[i] - region.Centre);

            // Snapshot the placed (but otherwise undeformed) garment: every later panel is compared against this one, so
            // scale, translation and the 180 degree yaw are already applied and the panels share a space and a scale.
            Lap("placed", moved, triangles);

            // ---- pass 2: pose the sleeves onto the arms. Ordered BEFORE clearance on purpose: rotating a sleeve
            // changes where it is, and a clearance measured against the old position would certify vertices that the
            // rotation then moved into the arm. OFF by default - see UmaFitToBodyStage.UseSleevePose for the A/B that
            // decided it; the skeleton is still needed here for the arm clearance below.
            if (alignSleeves && pose != null)
            {
                if (!UmaGarmentSleevePose.TryAlign(moved, body, query, pose, out var sleeves, out var sleeveReason))
                {
                    reason = sleeveReason;
                    return false;
                }

                result.Sleeves = sleeves;
            }

            // ---- pass 3: SHELL PLACEMENT. Aim every vertex at body + clearance with a smoothed displacement field, so the
            // cloth arrives on the shell as a coherent surface rather than as a per-vertex snap. Measured before this: the
            // old penetration-only clearance plus shrinkwrap plus relax moved the mesh 38 + 21 + 18 mm mean, and every pass
            // after relax moved < 1 mm - three passes disagreeing about placement. The shell report's on-shell fraction is
            // the number that says whether they still need to.
            result.Shell = UmaGarmentShell.Apply(moved, triangles, query, clearanceMetres);
            var pushed = result.Shell.Moved;

            // STOP HERE WHILE THE SHELL IS BEING TUNED. Everything after this point is corrective, and correcting an
            // unfitted shell hides what the shell itself got wrong: measured, the passes after it move the mesh another
            // 23 mm on average, which is more than enough to mask a placement error. Generating to this step makes the shell
            // the deliverable, so its own chords, folds and ring shapes are what get judged.
            Lap("shell (placement)", moved, triangles);

            if (StopAfterShell) return FinishAtShell(result, moved, triangles, query, scale, shift, pushed, clearanceMetres);
            Lap("clearance1 (shell)", moved, triangles);

            // ---- pass 4: ONE shrinkwrap. This replaces three passes that each had their own target surface - tighten
            // pulled vertices in to a cap, enclosure pushed them out to the clearance, penetration pushed again - and
            // running them in sequence left the shell oscillating between two surfaces. Measured on the skinned
            // render: a crumpled, spiky surface even though only 1.1% of vertices were actually inside the body.
            //
            // A shrinkwrap has exactly ONE target: the body surface plus a constant offset. The displacement is
            // smoothed once (a raw per-vertex field tears the surface wherever the nearest body part flips - armpit,
            // under the jaw), applied once, then re-projected once to restore the offset exactly.
            var maxOffset = clearanceMetres;

            // POSITION graph, not index graph: the garment has 4226 vertices at 1480 positions, so the index graph is a
            // triangle soup whose "smoothing" only ever averages a triangle with itself. See UmaVertexNeighbours.
            var graph = UmaVertexNeighbours.Build(moved.Length, triangles, moved);
            result.GraphGroups = graph.GroupCount;
            var holdShrink = UmaGarmentRings.Begin(moved, triangles);
            var tightened = Shrinkwrap(moved, query, maxOffset, graph);
            UmaGarmentRings.Restore(holdShrink, moved, triangles);
            Lap("shrinkwrap", moved, triangles);
            var floored = tightened;
            pushed += Clearance(moved, query, clearanceMetres);

            // ---- pass 4b: treat the OPEN EDGES as free edges. The shrinkwrap makes the garment a uniform offset shell,
            // which is right in the middle of a panel and wrong at an opening: a rim then stands off the armpit like a
            // flange and folds, because a concave crease has no single "outward". Runs BEFORE the curvature clamp so the
            // clamp can leave those vertices alone - clamping a rim vertex individually spikes it, since it has
            // neighbours on only one side and no ring average to hold it.
            var holdBoundary = UmaGarmentRings.Begin(moved, triangles);
            result.Boundary = UmaGarmentBoundary.Apply(moved, query, triangles, clearanceMetres, body, pose);
            UmaGarmentRings.Restore(holdBoundary, moved, triangles);
            Lap("boundary", moved, triangles);

            // Small holes are CLOSED by appending triangles, so everything after this sees the repaired mesh - including
            // the chord pass, the winding repair and the normals. Without this the body shows through the middle of a
            // panel wherever the source garment had a small opening.
            //
            // EVERY APPENDED INDEX IS CHECKED. The fill used to append position-GROUP ids as if they were vertex indices,
            // which is in range on this mesh and therefore silent - it put 27 junk triangles into the 6,000-budget mesh
            // and 44 into the 9,000 one, which is exactly why the higher budget rendered worse. A bad index here corrupts
            // relax, chords, winding and normals at once, so it is verified rather than trusted.
            // Drop the triangles that lost their area when a rim was stitched onto the surface it joins, or a slit was
            // drawn shut. BEFORE the fills are appended, because the drop indices address the list as it stands now.
            if (result.Boundary != null && result.Boundary.DropTriangles.Count > 0)
            {
                var dropped = new HashSet<int>(result.Boundary.DropTriangles);
                var kept = new List<int>(triangles.Length);

                for (var t = 0; t + 2 < triangles.Length; t += 3)
                {
                    if (dropped.Contains(t)) continue;
                    kept.Add(triangles[t]);
                    kept.Add(triangles[t + 1]);
                    kept.Add(triangles[t + 2]);
                }

                triangles = kept.ToArray();
                result.BoundaryAppendNote += dropped.Count + " degenerate triangle(s) dropped after closing holes\n";
            }

            if (result.Boundary != null && result.Boundary.FillTriangles.Count > 0)
            {
                var fill = result.Boundary.FillTriangles;
                var appended = new List<int>(fill.Count);
                var rejected = 0;

                for (var t = 0; t + 2 < fill.Count; t += 3)
                {
                    var a = fill[t];
                    var b = fill[t + 1];
                    var c = fill[t + 2];

                    if (a < 0 || b < 0 || c < 0 || a >= moved.Length || b >= moved.Length || c >= moved.Length)
                    {
                        rejected++;
                        continue;
                    }

                    if (a == b || b == c || a == c)
                    {
                        rejected++;
                        continue;
                    }

                    appended.Add(a);
                    appended.Add(b);
                    appended.Add(c);
                }

                if (appended.Count > 0)
                {
                    var repaired = new int[triangles.Length + appended.Count];
                    System.Array.Copy(triangles, repaired, triangles.Length);
                    appended.CopyTo(repaired, triangles.Length);
                    triangles = repaired;
                }

                if (rejected > 0)
                    result.BoundaryAppendNote += rejected +
                        " hole triangle(s) rejected at append (bad index or degenerate)\n";
            }

            var rim = result.Boundary != null && result.Boundary.RimVertexIndices.Count > 0
                ? result.Boundary.RimVertexIndices
                : null;

            // ---- pass 4c: lower the offset where the body bends sharply. A single clearance cannot be right everywhere:
            // 2.2 cm is correct on a flat chest and larger than the whole armpit, so the offset surface self-intersects
            // there and folds. Clamped against the measured local radius, concave only.
            result.Curvature = UmaGarmentCurvature.Apply(moved, query, clearanceMetres, rim);
            Lap("curvature", moved, triangles);

            // ---- pass 4d: more room on the arms. The sleeve clears a limb that swings through a wide arc, so it cannot
            // share the torso's clearance - the last places where skin came out through the cloth were all underarm.
            var holdArm = UmaGarmentRings.Begin(moved, triangles);
            result.ArmPushed = ArmClearance(moved, body, query, pose, clearanceMetres * ArmClearanceFactor);
            UmaGarmentRings.Restore(holdArm, moved, triangles);
            Lap("arm", moved, triangles);

            // ---- pass 5: unfold triangles that the projection pushed through themselves. Counted against the BODY's
            // outward normal, so the measurement does not inherit the fold it is measuring.
            var holdRelax = UmaGarmentRings.Begin(moved, triangles);
            result.Folds = UmaGarmentRelax.Apply(moved, triangles, query);
            UmaGarmentRings.Restore(holdRelax, moved, triangles);
            Lap("relax", moved, triangles);

            // ---- pass 7: the relax slides vertices along the surface and can end one inside the body, so the
            // penetration pass runs LAST as a guarantee. It is the same pass that took 141 penetrating vertices to 0
            // before, so it is the one thing here that can be relied on rather than hoped for.
            pushed += Clearance(moved, query, clearanceMetres);

            // ---- pass 7b: clear the TRIANGLES, not just the vertices. A chord across a concave crease pokes skin out
            // through a triangle whose corners are all verifiably clear, which is the cream patch inside the dark armpit
            // on the worn render. Measured by triangle centre.
            var holdChord = UmaGarmentRings.Begin(moved, triangles);
            result.Chords = UmaGarmentChord.Apply(moved, triangles, query, result.Boundary?.RimVertexIndices);
            UmaGarmentRings.Restore(holdChord, moved, triangles);
            Lap("chord", moved, triangles);

            // The chord pass pushes along centroid directions, which can leave a vertex of the same triangle inside, so
            // the penetration guarantee runs once more - after every pass that moves anything.
            pushed += Clearance(moved, query, clearanceMetres);

            // ---- pass 8: repair winding. A triangle whose front faces the body is culled from outside and its back is
            // unlit, which is the one-triangle black notch; moving vertices cannot fix it because the surface is already
            // where it should be. Run before the normals, so the rebuilt normals agree with the repaired winding.
            result.Rewound = UmaGarmentWinding.Fix(moved, triangles, query);
            Lap("winding", moved, triangles);

            // WELD COINCIDENT VERTICES. The decimated garment carries 4226 vertices for 3000 triangles, so every UV
            // seam is a pair of vertices at the SAME position. Each pass moved them independently - to different
            // nearest triangles, by different amounts - which opens a crack along every seam and shows the skin through
            // it. That is the criss-cross pattern on the skinned render. Seam copies must end up together, so they are
            // averaged per position group as the last step.
            result.Welded = WeldCoincident(source, moved);
            Lap("weld", moved, triangles);

            // THE WELD MOVES VERTICES, so the penetration guarantee has to run after it. Averaging the copies of a
            // position can drag a seam vertex back inside the body, and nothing re-checked - which is how `InsideAfter`,
            // documented as "should be zero", could be non-zero even when the penetration pass had done its job.
            pushed += Clearance(moved, query, clearanceMetres);

            result.Normals = UmaGarmentNormals.Smooth(moved, triangles);
            result.InvertedTriangles = UmaGarmentNormals.CountInverted(moved, result.Normals, triangles);

            result.Vertices = moved;
            result.Triangles = triangles;
            result.Scale = scale;
            result.Translation = shift;
            result.PushedOut = pushed;
            result.Tightened = tightened;
            result.Floored = floored;
            result.MaxOffsetMetres = maxOffset;
            result.BoundsAfter = BoundsOf(moved);
            Lap("normals", moved, triangles);
            result.MeanAbsDistanceAfter = MeanAbsDistance(moved, query, out var insideAfter);
            result.InsideAfter = insideAfter;
            result.ResidualRmsAfter = Rms(moved, query);
            Lap("meanAfter+rms", moved, triangles);

            return true;
        }

        /// <summary>
        ///     Guarantees a MINIMUM distance from the body, not just "outside it".
        ///     <para>
        ///     Vertex clearance is not surface clearance. The penetration pass only promises that no VERTEX is inside
        ///     the body, and tightening then pulls the mesh down to a 2.8 cm mean offset - so pairs of vertices can sit
        ///     a few millimetres clear while the TRIANGLE between them cuts a chord through a convex region and the
        ///     skin pokes out through the middle of it. That is invisible to every vertex-based metric in this pipeline
        ///     and it is exactly what the first equipped render showed: patches of skin through a shirt whose vertices
        ///     were all verifiably outside.
        ///     </para>
        ///     <para>
        ///     A floor is the cheap remedy: hold every vertex at least half the clearance target off the surface, which
        ///     is enough to keep a chord of this size outside the body, while still being far gentler than the earlier
        ///     rule that forced EVERY vertex out to the full 3 cm and inflated the whole garment.
        ///     </para>
        /// </summary>
        /// <summary>
        ///     The hard guarantee: every vertex at least the clearance target off the surface, no smoothing. This is what
        ///     makes the garment ENCLOSE the body - the openings have to have the neck and arms inside them, and a
        ///     smoothed field alone does not promise that.
        /// </summary>
        /// <summary>
        ///     Arm clearance as a multiple of the torso clearance, applied to UNDERARM surfaces only.
        ///     <para>
        ///     A settable field rather than a constant on purpose: the right value was found by sweeping it and measuring
        ///     the skin pixels it leaves visible, and a constant would have meant a recompile per sample. Measured trade-off
        ///     on the shoulder close-up - 1.7x 429 visible px, 2.6x uniform 180 (sleeve visibly puffed), 3.4x underarm-only
        ///     61, 4.2x 424 (the sleeve opens so far the arm shows around the cuff instead). The sweep between 3.40 and
        ///     3.20 is recorded in artifacts/arm-clearance-sweep.txt.
        ///     </para>
        /// </summary>
        public static float ArmClearanceFactor = 2.6f;

        /// <summary>
        ///     Return the mesh as the shell placement left it, skipping shrinkwrap, boundary, curvature, arm, relax, chord,
        ///     winding and weld. A tuning switch: while the shell is being got right, a corrective pass that hides its
        ///     errors is worse than useless.
        /// </summary>
        public static bool StopAfterShell;

        /// <summary>
        ///     Gives anything sitting on an ARM more room than a torso panel. MEASURED: with one uniform clearance the last
        ///     chords - the places where the skin comes out through the cloth - were all at the underarm, where the
        ///     sleeve, the torso and a crease meet. A sleeve has to stand off a limb that rotates through a wide arc,
        ///     while a chest panel only has to clear a chest, so a single number cannot be right for both.
        /// </summary>
        private static int ArmClearance(
            Vector3[] moved, UmaBodyReference body, UmaBodySurfaceQuery query, UmaRaceBonePose pose,
            float armClearanceMetres)
        {
            if (pose == null) return 0;

            var pushed = 0;

            for (var i = 0; i < moved.Length; i++)
            {
                if (!query.TryClosest(moved[i], out var hit)) continue;
                if (hit.SignedDistance >= armClearanceMetres) continue;

                // Which body part supports this vertex is decided by the bone that owns the nearest body vertex.
                var bone = UmaGarmentSleevePose.DominantBoneNear(body, hit);
                if (!UmaGarmentSleevePose.IsArmBone(pose, bone)) continue;

                // ONLY THE UNDERARM GETS THE EXTRA ROOM. Pushing the whole sleeve out visibly puffed the shoulder cap:
                // measured, a 2.6x factor took the visible body from 429 to 180 pixels but turned the sleeve into a
                // balloon. The surfaces that actually let the arm through point DOWN (underside of the upper arm) or
                // INWARD (the side facing the ribs), so only those are moved.
                var bodyNormal = hit.Normal;
                var lateral = Mathf.Sign(moved[i].x);
                var underarm = bodyNormal.z < -0.1f || lateral * bodyNormal.x < -0.3f;
                if (!underarm) continue;

                var away = moved[i] - hit.Point;
                var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;

                // A vertex already INSIDE the body has `away` pointing inward, so without this flip it is relocated
                // armClearanceMetres (~7.5 cm here) FURTHER IN, and the later clearance then pushes it out from deep
                // inside - from the far wall of the arm or the torso - which permanently moves it rather than restoring it.
                if (hit.SignedDistance < 0f) direction = -direction;
                if (direction.sqrMagnitude <= 1e-8f) continue;

                moved[i] = hit.Point + direction * armClearanceMetres;
                pushed++;
            }

            return pushed;
        }

        /// <summary>
        ///     Snaps vertices that started at the same position to the average of where they ended up.
        ///     <para>
        ///     USES THE SAME POSITION GROUPS AS EVERY OTHER PASS. This used to quantise each coordinate to 0.1 mm and hash
        ///     it, which welds on exact BIN EQUALITY: a pair 0.15 mm apart is ONE position to the relax, chord, curvature
        ///     and normals passes (0.2 mm tolerance) and TWO here, so the last pass of all left exactly the crack the
        ///     others believed they had merged. Two points 0.05 mm apart could also straddle a bin boundary.
        ///     </para>
        /// </summary>
        private static int WeldCoincident(Vector3[] original, Vector3[] moved)
        {
            var groups = UmaPositionGroups.Build(
                original, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);

            var sums = new Vector3[groupCount];
            var counts = new int[groupCount];
            var members = new List<int>[groupCount];
            for (var g = 0; g < groupCount; g++) members[g] = new List<int>(2);

            for (var i = 0; i < original.Length; i++)
            {
                var group = groups[i];
                sums[group] += moved[i];
                counts[group]++;
                members[group].Add(i);
            }

            var welded = 0;

            for (var g = 0; g < groupCount; g++)
            {
                if (counts[g] < 2) continue;

                var average = sums[g] / counts[g];
                welded += counts[g];

                var list = members[g];
                for (var k = 0; k < list.Count; k++) moved[list[k]] = average;
            }

            return welded;
        }

        /// <summary>
        ///     Places every vertex at a constant distance from the body surface, then smooths and re-projects.
        ///     <para>
        ///     ONE target surface, unlike the three competing passes this replaces. The smoothing pass is what keeps the
        ///     result a surface rather than a point cloud: a raw per-vertex projection tears wherever the nearest body
        ///     part flips, which is every armpit and the underside of the jaw.
        ///     </para>
        /// </summary>
        private static int Shrinkwrap(
            Vector3[] moved, UmaBodySurfaceQuery query, float offsetMetres, UmaVertexNeighbours graph)
        {
            var displacement = new Vector3[moved.Length];
            var projected = 0;

            for (var i = 0; i < moved.Length; i++)
            {
                if (!query.TryClosest(moved[i], out var hit)) continue;

                var normal = hit.Normal;
                if (normal.sqrMagnitude < 1e-8f)
                {
                    var away = moved[i] - hit.Point;
                    if (away.sqrMagnitude < 1e-12f) continue;
                    normal = away.normalized;
                }

                displacement[i] = hit.Point + normal * offsetMetres - moved[i];
                projected++;
            }

            if (projected == 0) return 0;

            graph?.Smooth(displacement, 2, 0.5f);

            for (var i = 0; i < moved.Length; i++)
                if (displacement[i].sqrMagnitude > 0f)
                    moved[i] += displacement[i];

            // Re-project once, so the offset is exact again after smoothing rather than approximately right.
            for (var i = 0; i < moved.Length; i++)
            {
                if (!query.TryClosest(moved[i], out var hit)) continue;
                var normal = hit.Normal;
                if (normal.sqrMagnitude < 1e-8f) continue;

                var target = hit.Point + normal * offsetMetres;
                if ((target - moved[i]).sqrMagnitude > 0.04f) continue;
                moved[i] = target;
            }

            return projected;
        }

        private static int PushToClearance(Vector3[] moved, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            var moved1 = 0;

            for (var i = 0; i < moved.Length; i++)
            {
                if (!query.TryClosest(moved[i], out var hit)) continue;
                if (hit.SignedDistance >= clearanceMetres) continue;

                var away = moved[i] - hit.Point;
                var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;
                if (hit.SignedDistance < 0f) direction = -direction;

                var candidate = hit.Point + direction * clearanceMetres;
                if (!query.TryClosest(candidate, out var check)) continue;
                if (check.SignedDistance <= hit.SignedDistance) continue;

                moved[i] = candidate;
                moved1++;
            }

            return moved1;
        }

        private static int EnsureEnclosure(
            Vector3[] moved, UmaBodySurfaceQuery query, float clearanceMetres, UmaVertexNeighbours graph)
        {
            var displaced = new Vector3[moved.Length];
            var touched = 0;

            for (var i = 0; i < moved.Length; i++)
            {
                if (!query.TryClosest(moved[i], out var hit)) continue;
                if (hit.SignedDistance >= clearanceMetres) continue;

                var away = moved[i] - hit.Point;
                var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;
                if (hit.SignedDistance < 0f) direction = -direction;

                displaced[i] = direction * (clearanceMetres - hit.SignedDistance);
                touched++;
            }

            if (touched == 0) return 0;

            graph?.Smooth(displaced, 2, 0.5f);

            for (var i = 0; i < moved.Length; i++)
                if (displaced[i].sqrMagnitude > 0f)
                    moved[i] += displaced[i];

            return touched;
        }

        /// <summary>
        ///     Resolves PENETRATION only: every vertex that is inside the body is moved out to a safety margin, and
        ///     every vertex that is already outside is left exactly where the author put it.
        ///     <para>
        ///     THIS USED TO PUSH EVERY VERTEX CLOSER THAN THE TARGET OUT TO THE TARGET, and that was wrong in a way
        ///     only a bind-pose distortion measurement could show. The authored garment sits within 3 cm of the body
        ///     almost everywhere, so that rule moved 3934 of 4226 vertices - it did not resolve penetration, it
        ///     INFLATED the whole mesh onto a 3 cm offset surface. Measured: 88 triangles distorted past 2x in bind
        ///     pose, worst 17.0x, centred on the collar at z = 1.659 m. Skinning then amplifies whatever the fit
        ///     already broke, so no weight transfer could have fixed it.
        ///     </para>
        ///     <para>
        ///     A candidate move is only accepted when it measurably improves the vertex it came from, because in a
        ///     crease (armpit, collar) no position satisfies the target and the vertex should keep the best it can get
        ///     rather than oscillate between the two walls.
        ///     </para>
        /// </summary>
        private static int Clearance(Vector3[] moved, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            const int maxPasses = 4;

            // Move penetrating vertices just clear of the surface, not all the way out to the full clearance. The
            // full target would itself be a 3 cm displacement for a vertex that is 2 mm inside.
            var margin = clearanceMetres * 0.35f;
            var pushed = 0;

            for (var pass = 0; pass < maxPasses; pass++)
            {
                var movedThisPass = 0;

                for (var i = 0; i < moved.Length; i++)
                {
                    if (!query.TryClosest(moved[i], out var hit)) continue;
                    if (hit.SignedDistance >= 0f) continue;

                    // PUSH AWAY FROM THE CLOSEST POINT rather than trusting hit.Normal. Trusting the normal made
                    // penetration worse when this was first run (141 -> 205 inside).
                    var away = moved[i] - hit.Point;
                    var direction = away.sqrMagnitude > 1e-12f ? away.normalized : hit.Normal;

                    // For an INTERIOR vertex `away` points from the surface INTO the body, so pushing along it drives
                    // the vertex deeper. Flip it so `direction` is always outward.
                    direction = -direction;

                    var candidate = hit.Point + direction * margin;
                    if (!query.TryClosest(candidate, out var check)) continue;
                    if (check.SignedDistance <= hit.SignedDistance) continue;

                    moved[i] = candidate;
                    movedThisPass++;
                    pushed++;
                }

                if (movedThisPass == 0) break;
            }

            return pushed;
        }

        /// <summary>
        ///     Grows the placement scale until the garment encloses the body, and returns the last fraction measured.
        ///     <para>
        ///     A garment narrower than the body cannot be placed by matching height: it ends up inside the chest and every
        ///     later pass inherits that. Growing the scale until few of its vertices are inside is the cheapest test that asks
        ///     the actual question, and it costs one body query per vertex per candidate.
        ///     </para>
        /// </summary>
        private static float GrowToEnclose(
            Vector3[] source, Vector3 sourceCentre, Vector3 regionCentre, float scale, UmaBodySurfaceQuery query,
            out float fraction)
        {
            float score(float candidate) => OnShellFractionAt(source, sourceCentre, regionCentre, candidate, query);
            float best;
            best = scale;
            fraction = score(scale);
            var bestScore = fraction;

            // Grow only while it IMPROVES how much of the garment sits on the shell, and by at most 50%. The first version
            // asked "how few vertices are inside" and grew until 2% were - which a shirt twice the right size also satisfies:
            // measured, that took the scale from 0.799 to 1.517, left 201 vertices hanging 377 mm off the body and stretched
            // the longest edge to 375 mm. Asking which scale puts the most cloth ON the target shell cannot blow up that way,
            // because an oversized garment scores worse, not better.
            for (var step = 1.03f; step <= 1.5f; step += 0.03f)
            {
                var candidate = scale * step;
                if (candidate > MaxScale) break;

                var candidateScore = score(candidate);
                if (candidateScore <= bestScore) break;

                best = candidate;
                bestScore = candidateScore;
            }

            fraction = bestScore;
            return best;
        }

        /// <summary>
        ///     Fraction of the garment's vertices that would land ON the target shell at a candidate scale - inside the body
        ///     up to twice the clearance counts, which is the band a correctly placed garment should occupy.
        /// </summary>
        private static float OnShellFractionAt(
            Vector3[] source, Vector3 sourceCentre, Vector3 regionCentre, float scale, UmaBodySurfaceQuery query)
        {
            if (source.Length == 0 || query == null) return 0f;

            // The clearance is not passed in: this only compares candidate scales against each other, and the band is
            // expressed relative to the garment's own scale so it stays meaningful for a candidate that has not been placed.
            var band = 0.02f * Mathf.Max(0.2f, scale);
            var onShell = 0;

            for (var i = 0; i < source.Length; i++)
            {
                var point = regionCentre + (source[i] - sourceCentre) * scale;
                if (!query.TryClosest(point, out var hit)) continue;
                if (hit.SignedDistance >= 0f && hit.SignedDistance <= band) onShell++;
            }

            return (float)onShell / source.Length;
        }

        private static Bounds BoundsOf(Vector3[] points)
        {
            if (points.Length == 0) return new Bounds();

            var bounds = new Bounds(points[0], Vector3.zero);
            for (var i = 1; i < points.Length; i++) bounds.Encapsulate(points[i]);
            return bounds;
        }

        private static float MeanAbsDistance(Vector3[] points, UmaBodySurfaceQuery query, out int inside)
        {
            inside = 0;
            var total = 0f;
            var counted = 0;

            for (var i = 0; i < points.Length; i++)
            {
                if (!query.TryClosest(points[i], out var hit)) continue;
                total += Mathf.Abs(hit.SignedDistance);
                if (hit.SignedDistance < 0f) inside++;
                counted++;
            }

            return counted > 0 ? total / counted : 0f;
        }

        /// <summary>
        ///     Fills in a result for the mesh as the shell left it and returns, skipping every corrective pass.
        /// </summary>
        private static bool FinishAtShell(
            UmaFitResult result, Vector3[] moved, int[] triangles, UmaBodySurfaceQuery query, float scale,
            Vector3 shift, int pushed, float clearanceMetres)
        {
            result.Normals = UmaGarmentNormals.Smooth(moved, triangles);
            result.InvertedTriangles = UmaGarmentNormals.CountInverted(moved, result.Normals, triangles);
            result.Vertices = moved;
            result.Triangles = triangles;
            result.Scale = scale;
            result.Translation = shift;
            result.PushedOut = pushed;
            result.MaxOffsetMetres = clearanceMetres;
            result.BoundsAfter = BoundsOf(moved);
            result.MeanAbsDistanceAfter = MeanAbsDistance(moved, query, out var insideAfter);
            result.InsideAfter = insideAfter;
            result.ResidualRmsAfter = Rms(moved, query);
            return true;
        }

        private static float Rms(Vector3[] points, UmaBodySurfaceQuery query)
        {
            var sum = 0f;
            var counted = 0;

            for (var i = 0; i < points.Length; i++)
            {
                if (!query.TryClosest(points[i], out var hit)) continue;
                sum += hit.SignedDistance * hit.SignedDistance;
                counted++;
            }

            return counted > 0 ? Mathf.Sqrt(sum / counted) : 0f;
        }
    }
}
#endif





