#if UNITY_EDITOR
// UmaGarmentRefine.Shell.cs
// Partial of UmaGarmentRefine: the shell-aware half - split, seat the midpoints, clear the chords, trim back to budget.
//
// SPLIT OUT BY SIZE. The split mechanics (which edges divide, how a triangle is re-triangulated) and the repair
// strategy (what to do about the cloth that still cuts through the body) are separate concerns; keeping them in one
// file pushed it past the 500-line limit, and the strategy is the part that gets re-measured.
using System.Collections.Generic;
using UnityMeshSimplifier;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaGarmentRefine
    {
        // ------------------------------------------------------------------ shell-aware refinement

        /// <summary>Displacement a chord sample is left with after this pass has finished with a triangle.</summary>
        private const float ChordMarginMetres = 0.008f;

        /// <summary>Total a single vertex may be displaced by the chord clear, per position.</summary>
        private const float ChordBudgetMetres = 0.05f;

        /// <summary>Per-pass step for the shell refine. Small, because a big step on a wide facet is what spikes it.</summary>
        private const float ChordStepMetres = 0.03f;
        private const int ChordPasses = 10;

        /// <summary>
        ///     Splits every facet wider than <see cref="MaxFacetMetres" />, seats the new midpoints on the clearance shell,
        ///     and then clears the chords the smaller facets expose. Repeats while it is still making progress.
        ///     <para>
        ///     THE MIDPOINT IS NOT SNAPPED TO THE NEAREST SURFACE, and that distinction is the whole reason this works.
        ///     A midpoint of a chord starts INSIDE the body, and "nearest surface" for such a point can be the far wall of
        ///     the arm: measured, two vertices 27 mm apart ended 170 mm apart, and folds went 13 -> 49. Here the midpoint
        ///     keeps its position and is pushed out along the AVERAGE OF ITS TWO ENDPOINTS' OUTWARD NORMALS, by exactly the
        ///     distance it is inside. That step is bounded by how deep the midpoint is (a few millimetres on a 50 mm
        ///     facet) and it cannot cross to the other side of a limb, because the direction comes from the two vertices
        ///     whose edge it divides rather than from a search.
        ///     </para>
        ///     <para>
        ///     The chord clear that follows is the same pass the fit runs, given the refined mesh's own guards: no facet
        ///     skip (nothing is wide any more) and a budget large enough to clear a chord that survived the split.
        ///     </para>
        /// </summary>
        public static ShellReport RefineOntoShell(Mesh mesh, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            var report = new ShellReport { LimitMetres = MaxFacetMetres };
            if (mesh == null || mesh.vertexCount == 0 || query == null || MaxFacetMetres <= 0f) return report;

            report.TrianglesBefore = mesh.triangles.Length / 3;

            for (var round = 0; round < MaxShellRounds; round++)
            {
                var split = SplitLongEdges(mesh, MaxFacetMetres);
                report.Splits += split.Splits.Count;

                var vertices = mesh.vertices;

                if (split.Splits.Count > 0)
                {
                    PlaceMidpoints(vertices, split.Splits, query, clearanceMetres);
                    report.Placed += split.Splits.Count;
                }

                var chord = UmaGarmentChord.Apply(
                    vertices, mesh.triangles, query, null, MaxFacetMetres, ChordStepMetres, ChordBudgetMetres,
                    ChordPasses);

                // ChordsBefore is the state the pass was asked to repair, not the state its last round started from:
                // taken from every round it printed the final round's input and understated the pass's own effect.
                if (round == 0) report.ChordsBefore = chord.CuttingBefore;
                report.ChordsAfter = chord.CuttingAfter;

                // THE CHORD CLEAR PUSHES CORNERS APART, so it folds cloth; unmasked, 165 triangles ended up facing into
                // the body (3.14%) against 3 before the split. The fit's own tangential relax is the pass that flattens folds,
                // so it runs here before the guarantee.
                var relax = UmaGarmentRelax.Apply(vertices, mesh.triangles, query);
                report.FoldsAfter = relax.FlippedAfter;

                report.Reseated += EnsureOutside(vertices, query, clearanceMetres);
                mesh.vertices = vertices;
                mesh.RecalculateBounds();

                report.Rounds++;

                if (chord.CuttingAfter == 0) break;

                // Nothing was split and the pass could not clear what is left: another round would repeat it exactly.
                if (split.Splits.Count == 0) break;
            }

            report.TrianglesAfter = mesh.triangles.Length / 3;
            return report;
        }

        /// <summary>
        ///     Drives the chords to zero WITHOUT changing the triangle count - cloth that cuts through the body is a
        ///     POSITION problem, and moving corners is the only repair that cannot alter the budget.
        ///     <para>
        ///     WHY THIS EXISTS. Splitting the offending facets and trimming back to the budget was measured and does not
        ///     work: the trim collapses exactly the repaired region, because quadric error does not care that those
        ///     triangles were put there on purpose. Measured at a 2,000-triangle budget: split to 2,886, trim to 2,000,
        ///     chords 45 -> 9 but folds 3 -> 116 and the longest facet back to 178 mm. So the budget stays fixed and the
        ///     repair is displacement only.
        ///     </para>
        ///     <para>
        ///     Each round is: clear chords with no facet skipped and a generous per-position budget, flatten the folds
        ///     that the push creates (the tangential relax), then restore the penetration guarantee. A round that clears
        ///     nothing ends the loop rather than repeating itself.
        ///     </para>
        /// </summary>
        public static ClearReport ClearChords(Mesh mesh, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            var report = new ClearReport();
            if (mesh == null || query == null || mesh.triangles.Length < 3) return report;

            var vertices = mesh.vertices;
            var triangles = mesh.triangles;

            for (var round = 0; round < ClearRounds; round++)
            {
                var chord = UmaGarmentChord.Apply(
                    vertices, triangles, query, null, NoFacetSkipMetres, ClearStepMetres, ClearBudgetMetres,
                    ClearPasses);

                if (round == 0) report.ChordsBefore = chord.CuttingBefore;
                report.ChordsAfter = chord.CuttingAfter;
                report.Rounds++;

                if (chord.CuttingAfter == 0) break;

                var relax = UmaGarmentRelax.Apply(vertices, triangles, query);
                report.FoldsAfter = relax.FlippedAfter;
                report.Reseated += EnsureOutside(vertices, query, clearanceMetres);
            }

            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            return report;
        }

        /// <summary>What <see cref="ClearChords" /> did.</summary>
        public sealed class ClearReport
        {
            public int Rounds;
            public int ChordsBefore;
            public int ChordsAfter;
            public int FoldsAfter;
            public int Reseated;

            public bool Clean => ChordsAfter == 0;

            public string Describe() =>
                "chord-clear(" + Rounds + " round(s)): " + ChordsBefore + " -> " + ChordsAfter + " chord(s)" +
                (Clean ? "  CHORD-FREE" : "  chords remain") + ", folds " + FoldsAfter + ", re-seated " + Reseated;
        }

        /// <summary>Rounds of clear-relax-restore. Each one only runs while the previous still left chords.</summary>
        private const int ClearRounds = 3;

        /// <summary>
        ///     No facet is skipped any more: the guard existed because pushing a 170 mm facet's corners only lengthens it,
        ///     but skipping them is exactly what left the chords in place. Spikes are caught by the acceptance gate's
        ///     edge-growth check, so this pass does not need to refuse them blind.
        /// </summary>
        private const float NoFacetSkipMetres = 10f;

        /// <summary>Per-position budget for the clear, which has to be able to reach a 40 mm chord.</summary>
        private const float ClearBudgetMetres = 0.08f;

        /// <summary>
        ///     Per-pass step of the clear. GRADED ON PURPOSE: the earlier attempt moved a vertex the whole chord depth at
        ///     once (120 mm total budget) and measured 30 vertices flung 134 mm off the surface and 346 mm edges - the
        ///     spikes a wide facet produces when one corner is dragged. Many small steps with a relax between rounds let
        ///     the surface come out to the shell instead of being thrown at it.
        /// </summary>
        private const float ClearStepMetres = 0.006f;

        /// <summary>Passes per clear round. Many, because each one now moves a vertex only a few millimetres.</summary>
        private const int ClearPasses = 12;

        /// <summary>
        ///     Simplifies the mesh back down to <paramref name="targetTriangles" />, using the same flags as the decimation
        ///     stage so the redistribution survives.
        ///     <para>
        ///     WHY THIS EXISTS: a split ADDS triangles, and the budget is a hard requirement - 1,999 triangles went to
        ///     5,252 at a 50 mm cap, which is not a 2,000-triangle garment at all. Splitting and then trimming returns the
        ///     count to what was asked for while keeping the thing the split was for: the repaired regions now carry small,
        ///     well-shaped triangles, so they are the LAST place the simplifier's quadric error wants to collapse. That is
        ///     the whole bet - spend the budget where the body bends rather than evenly - and it is measured, not assumed.
        ///     </para>
        /// </summary>
        public static bool TrimTo(Mesh mesh, int targetTriangles)
        {
            if (mesh == null || targetTriangles <= 0) return false;

            var triangles = mesh.triangles.Length / 3;
            if (triangles <= targetTriangles) return false;

            var quality = Mathf.Clamp((float)targetTriangles / triangles, 0.005f, 1f);
            Mesh reduced;

            try
            {
                var simplifier = new MeshSimplifier();
                simplifier.Initialize(mesh);
                simplifier.PreserveBorderEdges = UmaDecimateMeshStage.PreserveTopology;
                simplifier.PreserveUVSeamEdges = UmaDecimateMeshStage.PreserveTopology;
                simplifier.PreserveUVFoldoverEdges = UmaDecimateMeshStage.PreserveTopology;
                simplifier.PreserveSurfaceCurvature = UmaDecimateMeshStage.PreserveCurvature;
                simplifier.Agressiveness = 4;
                simplifier.SimplifyMesh(quality);
                reduced = simplifier.ToMesh();
            }
            catch (System.Exception)
            {
                return false;
            }

            if (reduced == null || reduced.triangles.Length == 0) return false;

            mesh.Clear();
            mesh.SetVertices(reduced.vertices);
            if (reduced.uv != null && reduced.uv.Length == reduced.vertexCount) mesh.SetUVs(0, reduced.uv);
            if (reduced.normals != null && reduced.normals.Length == reduced.vertexCount)
                mesh.SetNormals(reduced.normals);

            // THE SIMPLIFIER KEEPS EACH TRIANGLE'S SUBMESH (MeshSimplifier.ToMesh -> GetAllSubMeshTriangles), so the
            // groups are restored rather than flattened into submesh 0. Reading `reduced.triangles` and writing it
            // back as one group left a two-material garment with a single material slot - the same loss
            // UmaMeshWeld.Weld refuses.
            var subMeshCount = Mathf.Max(1, reduced.subMeshCount);
            mesh.subMeshCount = subMeshCount;
            for (var sub = 0; sub < subMeshCount; sub++) mesh.SetTriangles(reduced.GetTriangles(sub), sub);
            mesh.RecalculateBounds();

            UnityEngine.Object.DestroyImmediate(reduced);
            return true;
        }

        /// <summary>
        ///     Pushes each new midpoint out along the average of its two endpoints' outward body normals, by exactly the
        ///     distance it is inside the shell. Vertices already clear are left alone.
        /// </summary>
        private static void PlaceMidpoints(
            Vector3[] vertices, List<SplitPoint> splits, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            // Directions first, from the endpoints: the midpoint has no meaningful normal of its own until it is seated.
            var directions = new Vector3[splits.Count];
            for (var i = 0; i < splits.Count; i++)
            {
                if (!query.TryClosest(vertices[splits[i].From], out var from)) continue;
                if (!query.TryClosest(vertices[splits[i].To], out var to)) continue;

                var sum = from.Normal + to.Normal;
                directions[i] = sum.sqrMagnitude > 1e-8f ? sum.normalized : Vector3.zero;
            }

            for (var i = 0; i < splits.Count; i++)
            {
                var direction = directions[i];
                if (direction.sqrMagnitude <= 1e-8f) continue;

                var index = splits[i].Index;
                if (index < 0 || index >= vertices.Length) continue;
                if (!query.TryClosest(vertices[index], out var hit)) continue;

                var shortfall = clearanceMetres - hit.SignedDistance;
                if (shortfall <= 0f) continue;

                vertices[index] += direction * shortfall;
            }
        }

        /// <summary>
        ///     The penetration guarantee, after everything above has moved vertices: only vertices genuinely inside are
        ///     moved, and they go to the shell at the nearest outward normal. Re-seating everything was measured to push
        ///     half the garment onto a fresh shell for no gain.
        /// </summary>
        private static int EnsureOutside(Vector3[] vertices, UmaBodySurfaceQuery query, float clearanceMetres)
        {
            var fixedCount = 0;
            for (var i = 0; i < vertices.Length; i++)
            {
                if (!query.TryClosest(vertices[i], out var hit)) continue;
                if (hit.SignedDistance >= 0f) continue;
                if (hit.Normal.sqrMagnitude <= 1e-8f) continue;

                vertices[i] = hit.Point + hit.Normal * clearanceMetres;
                fixedCount++;
            }

            return fixedCount;
        }
    }
}
#endif

