#if UNITY_EDITOR
// UmaGarmentRefine.cs
// Caps how large a single facet may be, by splitting long edges before the fit.
//
// WHY THIS EXISTS. Chords - cloth that cuts through the body between three verifiably-clear corners - were chased with
// displacement for a long time, and displacement cannot fix them. Measured with UmaFitAcceptance on the 6,000-triangle
// T-shirt: the triangles that still chorded had a MEDIAN longest edge of 152 mm against a mesh median of 20.6 mm. A flat
// facet of length L across a surface of radius r sags L^2/8r into it, so 152 mm across a ~150 mm-radius shoulder sags
// about 19 mm - which is the 20.8 mm actually measured. Pushing its corners outward by that does not remove the sag: it
// balloons the sleeve and lengthens the longest edge in the mesh from 167 mm to 232 mm (+39%). Widening the chord
// pass's facet guard was measured both ways and bottomed out at 11-12 chords, because the facets are the problem.
//
// So the fix is a smaller facet there. This pass splits edges rather than reseeding a decimation, so it costs triangles
// only where the mesh is already coarse: measured on this garment, 114 of 9,043 edges exceed 60 mm, so the whole change
// is a couple of hundred triangles against 6,000 - and at 60 mm the sag over a 150 mm-radius shoulder is ~3 mm, below
// the 4 mm chord threshold.
//
// IT RUNS ON THE MESH, NOT ON THE FIT'S VERTEX ARRAY, because a split introduces vertices and therefore UVs and normals
// too, and the slot build reads UV0. Interpolating all three at the split is what keeps the texture right across the new
// triangles.
//
// IT DOES NOT SHARE MIDPOINTS BETWEEN NEIGHBOURS, deliberately: this garment is a triangle soup where almost every corner
// owns a unique UV (22,296 distinct position+UV corners against 15,717 positions), so one shared midpoint per edge would
// drag one side's UVs across a seam. Each split gets its own vertex carrying its own triangle's interpolated UVs. The
// new vertices are position-coincident pairs, which the fit already treats as one point - every deformation in it works
// per position group - so clearance and weights stay consistent.
//
// NO T-JUNCTIONS. Every edge over the limit is split in the same round, and each triangle is re-triangulated according to
// HOW MANY of its own edges were split (one, two or three). That is conforming subdivision: the neighbour of a split
// edge splits it too, because the decision is a property of the edge, not of the triangle.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Splits over-long facet edges so no triangle is wider than the caller allows.</summary>
    public static partial class UmaGarmentRefine
    {
        /// <summary>
        ///     Longest facet edge the fit will be asked to bend round the body. 60 mm is where the sag over a shoulder
        ///     drops below the chord threshold, and it costs ~600 edge splits on the fitted mesh.
        ///     <para>
        ///     DEFAULT OFF (0), and that is the measurement rather than caution. Enabled at 60 mm it takes chords from 28
        ///     to 14 but folds from 13 to 49 and costs 603 triangles - a trade, not a win, and shipping it on would ship
        ///     the worse half. It is kept because the budget ladder (artifacts/budget-ladder-gate.txt) refuted the
        ///     alternative: the chorded facets stay 122-128 mm wide at 2,500, 4,000, 6,000 AND 9,000 triangles, so no
        ///     amount of density removes them. Splitting is the only mechanism that has moved the number at all, and it
        ///     needs the midpoint placement fixed first - see UmaFittedGarmentStages.Acceptance.cs for what went wrong.
        ///     Re-measure with this set before believing it.
        ///     </para>
        /// </summary>
        public static float MaxFacetMetres;

        /// <summary>
        ///     Drives chords to zero by DISPLACEMENT only, leaving the triangle count untouched. This is the repair that a
        ///     fixed budget can accept: splitting facets and trimming back to the budget was measured to collapse the
        ///     repair (2,000-triangle run: chords 45 -> 9 but folds 3 -> 116 and facets back to 178 mm), so the budget
        ///     stays as it is and the geometry moves instead.
        /// </summary>
        public static bool ClearChordsAfterFit;

        /// <summary>A split halves an edge, so a 167 mm facet needs more than one round to come under 60 mm.</summary>
        private const int MaxRounds = 4;

        /// <summary>Split-then-clear rounds. Each one only runs while the previous still left chords.</summary>
        private const int MaxShellRounds = 3;

        /// <summary>Edge lengths whose counts are worth reporting, in metres. Diagnostic, not a limit.</summary>
        private static readonly float[] ReportThresholds = { 0.04f, 0.06f, 0.08f, 0.10f, 0.15f };

        public sealed class Report
        {
            public int TrianglesBefore;
            public int TrianglesAfter;
            public int VerticesBefore;
            public int VerticesAfter;
            public int EdgesSplit;
            public float MaxEdgeBefore;
            public float MaxEdgeAfter;
            public float LimitMetres;

            /// <summary>One entry per vertex this split appended, naming the edge endpoints it came from.</summary>
            public readonly List<SplitPoint> Splits = new List<SplitPoint>();

            public string Describe() =>
                "refine(" + (LimitMetres * 1000f).ToString("F0") + " mm): tris " + TrianglesBefore + " -> " +
                TrianglesAfter + " (+" + (TrianglesAfter - TrianglesBefore) + "), verts " + VerticesBefore + " -> " +
                VerticesAfter + ", split " + EdgesSplit + " edge(s), longest edge " +
                (MaxEdgeBefore * 1000f).ToString("F0") + " -> " + (MaxEdgeAfter * 1000f).ToString("F0") + " mm";
        }

        /// <summary>A vertex the split appended, and the two vertices whose edge it divides.</summary>
        public readonly struct SplitPoint
        {
            public SplitPoint(int index, int from, int to)
            {
                Index = index;
                From = from;
                To = to;
            }

            public int Index { get; }
            public int From { get; }
            public int To { get; }
        }

        /// <summary>What <see cref="RefineOntoShell" /> did: the split, the placement and the chord clear that followed.</summary>
        public sealed class ShellReport
        {
            public int Rounds;
            public int Splits;
            public int Placed;
            public int ChordsBefore;
            public int ChordsAfter;
            public int Reseated;
            public int FoldsAfter;
            public int TrianglesBefore;
            public int TrianglesAfter;
            public float LimitMetres;

            public bool Clean => ChordsAfter == 0;

            public string Describe() =>
                "refine-shell(" + (LimitMetres * 1000f).ToString("F0") + " mm, " + Rounds + " round(s)): tris " +
                TrianglesBefore + " -> " + TrianglesAfter + ", " + Splits + " split(s), " + Placed +
                " midpoint(s) seated, chords " + ChordsBefore + " -> " + ChordsAfter + ", re-seated " + Reseated + ", folds " + FoldsAfter +
                (Clean ? "  CHORD-FREE" : "  chords remain");
        }

        /// <summary>How many edges exceed each threshold, so a split limit can be chosen from data.</summary>
        public static string EdgeHistogram(Vector3[] vertices, int[] triangles)
        {
            if (vertices == null || triangles == null || triangles.Length < 3) return "edges: (no mesh)";

            var groups = UmaPositionGroups.Build(
                vertices, UmaPositionGroups.DefaultToleranceMetres, out _, out _);
            var seen = new HashSet<long>(triangles.Length);
            var counts = new int[ReportThresholds.Length];
            var longest = 0f;
            var edges = 0;

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            for (var e = 0; e < 3; e++)
            {
                var from = triangles[t + e];
                var to = triangles[t + (e + 1) % 3];
                var key = Key(groups[from], groups[to]);
                if (key < 0 || !seen.Add(key)) continue;

                edges++;
                var length = Vector3.Distance(vertices[from], vertices[to]);
                if (length > longest) longest = length;
                for (var i = 0; i < ReportThresholds.Length; i++)
                    if (length > ReportThresholds[i])
                        counts[i]++;
            }

            var text = "edges: " + edges + " unique, longest " + (longest * 1000f).ToString("F0") + " mm (";
            for (var i = 0; i < ReportThresholds.Length; i++)
                text += (i > 0 ? ", " : "") + ">" + (ReportThresholds[i] * 1000f).ToString("F0") + "mm " + counts[i];
            return text + ")";
        }

        /// <summary>
        ///     Splits every edge longer than <paramref name="limitMetres" />, interpolating UVs and normals, and rewrites
        ///     the mesh in place. Returns what it did; a mesh already under the limit is left untouched.
        /// </summary>
        public static Report SplitLongEdges(Mesh mesh, float limitMetres, int maxRounds = MaxRounds)
        {
            var report = new Report { LimitMetres = limitMetres };
            if (mesh == null || mesh.vertexCount == 0 || mesh.triangles.Length < 3) return report;

            var positions = new List<Vector3>(mesh.vertices);
            var uvs = new List<Vector2>(mesh.uv ?? System.Array.Empty<Vector2>());
            var normals = new List<Vector3>(mesh.normals ?? System.Array.Empty<Vector3>());

            // MATERIAL GROUPS ARE PART OF THE ASSET. `mesh.triangles` concatenates every submesh, so rebuilding the mesh
            // from that one list came back with one submesh and one material slot - the per-material assignment was gone.
            // UmaMeshWeld.Weld keeps `source.subMeshCount` for exactly this reason. Each group's list is split on its
            // own instead: SplitEdgesOnce keys a split per TRIANGLE CORNER and never shares a midpoint with a
            // neighbour, so which list a triangle sits in cannot change how it is split.
            var subMeshCount = Mathf.Max(1, mesh.subMeshCount);
            var subTriangles = new List<int>[subMeshCount];
            for (var sub = 0; sub < subMeshCount; sub++) subTriangles[sub] = new List<int>(mesh.GetTriangles(sub));

            var hasUvs = uvs.Count == positions.Count;
            var hasNormals = normals.Count == positions.Count;

            report.VerticesBefore = positions.Count;
            report.TrianglesBefore = CountTriangles(subTriangles);
            report.MaxEdgeBefore = LongestEdge(positions, subTriangles);

            for (var round = 0; round < maxRounds; round++)
            {
                var splitThisRound = 0;

                for (var sub = 0; sub < subMeshCount; sub++)
                {
                    var splits = SplitEdgesOnce(positions, uvs, normals, hasUvs, hasNormals, subTriangles[sub],
                        limitMetres, report.Splits);
                    if (splits.Count == 0) continue;

                    splitThisRound += splits.Count;
                    subTriangles[sub] = RebuildTriangles(subTriangles[sub], splits);
                }

                if (splitThisRound == 0) break;
                report.EdgesSplit += splitThisRound;
            }

            report.VerticesAfter = positions.Count;
            report.TrianglesAfter = CountTriangles(subTriangles);
            report.MaxEdgeAfter = LongestEdge(positions, subTriangles);

            if (report.TrianglesAfter == report.TrianglesBefore) return report;

            mesh.Clear();
            mesh.SetVertices(positions);
            if (hasUvs) mesh.SetUVs(0, uvs);
            if (hasNormals) mesh.SetNormals(normals);
            mesh.subMeshCount = subMeshCount;
            for (var sub = 0; sub < subMeshCount; sub++) mesh.SetTriangles(subTriangles[sub], sub);
            mesh.RecalculateBounds();
            return report;
        }

        /// <summary>
        ///     One round: appends a midpoint for every corner whose edge is too long, keyed by triangle-corner so the two
        ///     sides of a UV seam each get their own.
        /// </summary>
        private static Dictionary<int, int> SplitEdgesOnce(
            List<Vector3> positions, List<Vector2> uvs, List<Vector3> normals, bool hasUvs, bool hasNormals,
            List<int> triangles, float limitMetres, List<SplitPoint> record)
        {
            var splits = new Dictionary<int, int>();
            var snapshot = positions.ToArray();
            if (snapshot.Length == 0) return splits;

            var groups = UmaPositionGroups.Build(
                snapshot, UmaPositionGroups.DefaultToleranceMetres, out _, out _);
            var limitSq = limitMetres * limitMetres;

            for (var t = 0; t + 2 < triangles.Count; t += 3)
            for (var e = 0; e < 3; e++)
            {
                var from = triangles[t + e];
                var to = triangles[t + (e + 1) % 3];

                // Welded-identical corners are a crease, not an edge: splitting between them would divide by zero.
                if (groups[from] == groups[to]) continue;
                if ((snapshot[to] - snapshot[from]).sqrMagnitude <= limitSq) continue;

                var index = positions.Count;
                positions.Add((snapshot[from] + snapshot[to]) * 0.5f);
                if (hasUvs) uvs.Add((uvs[from] + uvs[to]) * 0.5f);
                if (hasNormals)
                {
                    var normal = (normals[from] + normals[to]).normalized;
                    normals.Add(normal.sqrMagnitude > 0f ? normal : Vector3.up);
                }

                splits[t * 3 + e] = index;
                record.Add(new SplitPoint(index, from, to));
            }

            return splits;
        }

        private static List<int> RebuildTriangles(List<int> triangles, Dictionary<int, int> splits)
        {
            var rebuilt = new List<int>(triangles.Count + splits.Count * 3);

            for (var t = 0; t + 2 < triangles.Count; t += 3)
            {
                var a = triangles[t];
                var b = triangles[t + 1];
                var c = triangles[t + 2];

                var ab = splits.TryGetValue(t * 3, out var mab);
                var bc = splits.TryGetValue(t * 3 + 1, out var mbc);
                var ca = splits.TryGetValue(t * 3 + 2, out var mca);

                Patch(rebuilt, a, b, c, ab, mab, bc, mbc, ca, mca);
            }

            return rebuilt;
        }

        /// <summary>
        ///     Re-triangulates one triangle from the set of its edges that were split. Every case keeps the original
        ///     winding, which is why each fan starts at the same corner it came from.
        /// </summary>
        private static void Patch(
            List<int> output, int a, int b, int c, bool ab, int mab, bool bc, int mbc, bool ca, int mca)
        {
            if (ab && bc && ca)
            {
                Add(output, a, mab, mca);
                Add(output, mab, b, mbc);
                Add(output, mca, mbc, c);
                Add(output, mab, mbc, mca);
                return;
            }

            if (ab && bc)
            {
                Add(output, a, mab, c);
                Add(output, mab, b, mbc);
                Add(output, mab, mbc, c);
                return;
            }

            if (ab && ca)
            {
                Add(output, a, mab, mca);
                Add(output, mab, b, c);
                Add(output, mab, c, mca);
                return;
            }

            if (bc && ca)
            {
                Add(output, a, b, mbc);
                Add(output, a, mbc, mca);
                Add(output, mca, mbc, c);
                return;
            }

            if (ab)
            {
                Add(output, a, mab, c);
                Add(output, mab, b, c);
                return;
            }

            if (bc)
            {
                Add(output, a, b, mbc);
                Add(output, a, mbc, c);
                return;
            }

            if (ca)
            {
                Add(output, a, b, mca);
                Add(output, mca, b, c);
                return;
            }

            Add(output, a, b, c);
        }

        private static void Add(List<int> output, int a, int b, int c)
        {
            output.Add(a);
            output.Add(b);
            output.Add(c);
        }

        private static int CountTriangles(List<int>[] groups)
        {
            var total = 0;
            for (var i = 0; i < groups.Length; i++) total += groups[i].Count / 3;
            return total;
        }

        /// <summary>Longest edge over every material group - `mesh.triangles` concatenates them, so this must too.</summary>
        private static float LongestEdge(List<Vector3> positions, List<int>[] groups)
        {
            var longest = 0f;
            for (var i = 0; i < groups.Length; i++) longest = Mathf.Max(longest, LongestEdge(positions, groups[i]));
            return longest;
        }

        private static float LongestEdge(List<Vector3> positions, List<int> triangles)
        {
            var longest = 0f;
            for (var t = 0; t + 2 < triangles.Count; t += 3)
            {
                longest = Mathf.Max(longest, Vector3.Distance(positions[triangles[t]], positions[triangles[t + 1]]));
                longest = Mathf.Max(longest, Vector3.Distance(positions[triangles[t + 1]], positions[triangles[t + 2]]));
                longest = Mathf.Max(longest, Vector3.Distance(positions[triangles[t + 2]], positions[triangles[t]]));
            }

            return longest;
        }

        private static long Key(int a, int b)
        {
            if (a == b || a < 0 || b < 0) return -1;
            return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        }
    }
}
#endif
