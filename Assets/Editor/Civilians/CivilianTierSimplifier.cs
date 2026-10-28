#if UNITY_EDITOR
// CivilianTierSimplifier.cs
// THE ONLY FILE IN THIS PROJECT THAT TOUCHES UnityMeshSimplifier.
//
// WHY THE SEAM EXISTS. The vendored package (Packages/com.whinarn.unitymeshsimplifier, MIT,
// (c) 2017-2021 Mattias Edlund, v3.1.1) is under active adoption risk - its own README says the author
// is "looking for someone to take over this repository". Keeping every call behind this one class means
// replacing it, patching it, or dropping it is a single-file change that no pipeline code notices.
//
// USE Initialize(mesh), NEVER THE MANUAL PROPERTY FEED. Both paths are exercised by
// CivilianSimplifierStage0, and the difference is not cosmetic:
//   * Initialize(mesh) copies bindposes and calls SetUVsAuto + GetMeshBlendShapes, so bone bindings,
//     3-/4-component UVs and blend shapes survive.
//   * The manual path (Vertices / Normals / UV1 / BoneWeights / AddSubMeshTriangles) runs
//     `bindposes = null;` inside the Vertices setter and there is NO public setter to put them back.
//     ToMesh() then returns a mesh whose bindposes are null while its boneWeights are populated, which
//     fails SkinnedMeshRenderer.bones' own length validation against the mesh's bindposes - the exact
//     check this repo already documents at UmaRaceBodyExporter.cs:702. It also silently drops Colors.
//
// BONE WEIGHTS ARE CARRIED, NOT INTERPOLATED. The package's internal Vertex struct has no bone-weight
// field, and InterpolateVertexAttributes carries a literal
//     // TODO: How do we interpolate the bone weights? Do we have to?
// so a collapsed vertex inherits a SURVIVING vertex's weights wholesale. Consequence for callers: no
// count-based check ("are all vertices weighted?") can detect a bad carry. Tiers must be validated by
// weight fidelity against LOD0 and by a render, not by counting.
//
// WHICH OPTION ACTUALLY SETS THE FLOOR. At LOD1 all three preservation flags are on, so they are the
// binding constraint there. At LOD2/LOD3 they are NOT enough to explain the count: even with every
// flag off, the vendored simplifier still refuses a collapse whose two endpoints carry DIFFERENT
// border/seam/foldover flags (MeshSimplifier.cs:846-854 - unconditional). EnableSmartLink welds each
// coincident UV-island border vertex into a uvSeamEdge/uvFoldoverEdge FLAG, so every UV island keeps a
// rim of seam-vs-interior triangles that no option can relax. Measured offline on 20261027 (48k tris,
// 5 submeshes): all flags off = 6,189 triangles, of which 6,171 are the atlas submesh; its 1,444
// islands make it stop at ~4.3 triangles each. The alpha cards (5,390 tris) collapse to 18 - they are
// NOT the floor. LOD2/LOD3 therefore WELD exact duplicate positions (and equal bone weights) first;
// the seam flags disappear and the triangles reach their targets. See CivilianTierSimplifier.Weld.cs.

using System.Text;
using UnityMeshSimplifier;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Reduces a mesh to a fraction of its triangles, preserving seams, weights and bindings.</summary>
    public static partial class CivilianTierSimplifier
    {
        /// <summary>
        ///     The lowest ratio the bisection will try. NOT zero: <c>SimplifyMesh</c> clamps its input, so a
        ///     quality of 0 is a legal no-op rather than "remove everything", and a probe there would waste
        ///     one bisection step reporting the source count back.
        /// </summary>
        private const float MinimumQuality = 0.01f;

        /// <summary>
        ///     Default eight halvings of 0.01..1.0, fine enough for the far levels. LOD1 passes a larger
        ///     budget because its 5,000 target can sit between two of these samples (see
        ///     SimplifyToTriangles' explicit-iterations overload).
        /// </summary>
        private const int TargetIterations = 8;

        /// <summary>
        ///     Which edge classes the simplifier must refuse to collapse. The package ties every collapse
        ///     to two vertex flags (border / UV seam / UV foldover); a level that keeps all three cannot
        ///     reduce a UMA body past the count of triangles those flags freeze.
        /// </summary>
        public readonly struct Preservation
        {
            public readonly bool Borders;
            public readonly bool UvSeams;
            public readonly bool UvFoldovers;

            public Preservation(bool borders, bool uvSeams, bool uvFoldovers)
            {
                Borders = borders;
                UvSeams = uvSeams;
                UvFoldovers = uvFoldovers;
            }

            /// <summary>Every flag kept. The highest-quality set, used for the LOD1 level.</summary>
            public static Preservation All => new Preservation(true, true, true);

            /// <summary>
            ///     Only open rims kept. Collapsing a UV seam keeps the surviving vertex's UV, so the atlas
            ///     stretches on the affected triangles; keeping the rims protects the silhouette. Used for
            ///     the far levels, where a character is a handful of pixels tall.
            /// </summary>
            public static Preservation RimsOnly => new Preservation(true, false, false);

            /// <summary>Nothing kept. The diagnostic set the LOD probe compares against.</summary>
            public static Preservation None => new Preservation(false, false, false);

            public string Describe()
            {
                if (!Borders && !UvSeams && !UvFoldovers) return "none";

                var builder = new StringBuilder(24);
                if (Borders) builder.Append("borders");
                if (UvSeams) Append(builder, "uv-seams");
                if (UvFoldovers) Append(builder, "uv-foldovers");
                return builder.ToString();
            }

            private static void Append(StringBuilder builder, string value)
            {
                if (builder.Length > 0) builder.Append(',');
                builder.Append(value);
            }
        }

        /// <summary>
        ///     The best ratio found for an ABSOLUTE triangle target, and the counts it ACTUALLY achieved -
        ///     which is what a caller must report, because the request is not the result.
        /// </summary>
        public readonly struct TriangleTarget
        {
            public readonly Mesh Mesh;
            public readonly float Quality;
            public readonly int Triangles;

            public TriangleTarget(Mesh mesh, float quality, int triangles)
            {
                Mesh = mesh;
                Quality = quality;
                Triangles = triangles;
            }

            public bool HasMesh => Mesh != null;
        }

        /// <summary>
        ///     Simplifies <paramref name="source" /> to approximately <paramref name="quality" /> of its
        ///     triangle count, preserving every flagged edge class. Returns null only if the source is
        ///     unusable.
        /// </summary>
        public static Mesh Simplify(Mesh source, float quality, StringBuilder log)
        {
            return Simplify(source, quality, Preservation.All, log);
        }

        /// <summary>
        ///     Simplifies <paramref name="source" /> to approximately <paramref name="quality" /> of its
        ///     triangle count. Returns null only if the source is unusable.
        /// </summary>
        /// <remarks>
        ///     <paramref name="quality" /> is a REQUEST. The preservation flags forbid collapses across UV
        ///     seams, borders and foldovers, so the achieved count lands above the target - the same
        ///     behaviour <c>decimate-lod-tiers.py</c> documents for the Blender chain. Callers must report
        ///     the achieved count, never the requested one.
        /// </remarks>
        public static Mesh Simplify(Mesh source, float quality, Preservation preservation, StringBuilder log)
        {
            return Simplify(source, quality, preservation, null, log);
        }

        /// <summary>
        ///     Simplifies <paramref name="source" /> over a SUBSET of its submeshes.
        /// </summary>
        /// <param name="keepSubMeshes">
        ///     Submesh indices to feed the simplifier, in output order; null means all of them. The
        ///     vertex array is untouched, so unreferenced vertices contribute no triangles and are
        ///     dropped by CompactMesh.
        /// </param>
        private static Mesh Simplify(
            Mesh source, float quality, Preservation preservation, int[] keepSubMeshes, StringBuilder log)
        {
            if (source == null)
            {
                log?.AppendLine("  simplify SKIPPED: null source mesh");
                return null;
            }

            if (!source.isReadable)
            {
                // isReadable=false blocks simplification entirely. It does NOT block LOD authoring -
                // an LOD level can reference the same mesh with a cheaper material or shadow mode.
                log?.AppendLine("  simplify SKIPPED: mesh is not readable (" + source.name + ")");
                return null;
            }

            var simplifier = new MeshSimplifier();
            simplifier.Initialize(source);

            // Feeds only the kept submeshes. Initialize already copied the attributes, so the
            // unreferenced vertices stay in the array and simply contribute no triangles; CompactMesh
            // drops them from the result.
            if (keepSubMeshes != null)
            {
                simplifier.ClearSubMeshes();
                for (var i = 0; i < keepSubMeshes.Length; i++)
                    simplifier.AddSubMeshTriangles(source.GetTriangles(keepSubMeshes[i]));
            }

            var options = simplifier.SimplificationOptions;

            // A SEAM IS A UV-ISLAND BOUNDARY, AND COLLAPSING IT MERGES TWO ISLANDS INTO ONE FACE, which
            // carries one set of UVs - the texture tears along it. That is why the near LOD keeps the
            // seam and border flags. The far LODs drop them deliberately: the alternative measured on
            // 20261027 is a 19,698-triangle floor, and at 12%/4% screen height a stretched island edge
            // is cheaper than a duplicate silhouette.
            options.PreserveBorderEdges = preservation.Borders;
            options.PreserveUVSeamEdges = preservation.UvSeams;
            options.PreserveUVFoldoverEdges = preservation.UvFoldovers;

            // Smart linking treats vertices at the same position as one vertex while keeping their
            // attributes separate. Without it, quantised positions produce holes in the decimated mesh.
            options.EnableSmartLink = true;

            simplifier.SimplificationOptions = options;

            simplifier.SimplifyMesh(Mathf.Clamp01(quality));
            var result = simplifier.ToMesh();

            if (result == null)
            {
                log?.AppendLine("  simplify produced no mesh");
                return null;
            }

            // ASSERT, DO NOT ASSIGN. If bindposes did not survive Initialize, that is a package
            // behaviour change and must be loud - silently re-assigning them here would hide it.
            var expected = source.bindposes != null ? source.bindposes.Length : 0;
            var actual = result.bindposes != null ? result.bindposes.Length : 0;
            if (actual != expected)
                log?.AppendLine("  WARNING bindposes changed: source=" + expected + " result=" + actual);

            return result;
        }

        /// <summary>
        ///     Simplifies towards an ABSOLUTE triangle count by SOLVING for the quality ratio, because this
        ///     package exposes no triangle-count entry point: the public API is <c>SimplifyMesh(float)</c> and
        ///     <c>SimplifyMeshLossless()</c>, and both take a FRACTION. Bisecting on the fraction is what turns
        ///     a ratio into a count, and it costs eight simplify passes on a clone - about a second here.
        /// </summary>
        /// <remarks>
        ///     Every probe simplifies a FRESH CLONE and destroys it, so the source is never touched, and the
        ///     losing candidates are destroyed too. The returned mesh is the closest result found and is OWNED
        ///     BY THE CALLER, who must destroy it.
        ///     <para>
        ///     The answer is the ACHIEVED count. Seam, border and foldover preservation forbid collapses, so
        ///     the floor can sit ABOVE the target and no ratio reaches it: the caller must compare
        ///     <see cref="TriangleTarget.Triangles" /> against its request and say so plainly, never report
        ///     the request as if it were the result.
        ///     </para>
        /// </remarks>
        public static TriangleTarget SimplifyToTriangles(Mesh source, int targetTriangles, StringBuilder log)
        {
            return SimplifyToTriangles(source, targetTriangles, Preservation.All, log);
        }

        /// <summary>
        ///     Simplifies towards <paramref name="targetTriangles" /> while keeping only the edge classes
        ///     named by <paramref name="preservation" />.
        /// </summary>
        public static TriangleTarget SimplifyToTriangles(
            Mesh source, int targetTriangles, Preservation preservation, StringBuilder log)
        {
            return SimplifyToTriangles(source, targetTriangles, preservation, null, false, log);
        }

        /// <summary>
        ///     Simplifies towards <paramref name="targetTriangles" /> over a SUBSET of the submeshes and,
        ///     optionally, after welding exact duplicate positions.
        /// </summary>
        /// <param name="keepSubMeshes">Submesh indices to keep, in order; null keeps all.</param>
        /// <param name="weldDuplicatePositions">
        ///     Merge vertices that share a position AND identical bone weights before simplifying.
        ///     Required for the far levels: SmartLink turns every coincident BORDER vertex into a
        ///     seam/foldover FLAG, and the package's class-equality gate (MeshSimplifier.cs:846-854)
        ///     refuses a seam-to-interior collapse even when <c>PreserveUVSeamEdges</c> is false. The
        ///     flags are what freeze the UV-island rims; removing the duplicates removes the flags.
        /// </param>
        public static TriangleTarget SimplifyToTriangles(
            Mesh source, int targetTriangles, Preservation preservation,
            int[] keepSubMeshes, bool weldDuplicatePositions, StringBuilder log)
        {
            return SimplifyToTriangles(
                source, targetTriangles, preservation, keepSubMeshes, weldDuplicatePositions,
                TargetIterations, false, log);
        }

        /// <summary>
        ///     As above, with an explicit bisection budget. LOD1 asks for a finer solve because the
        ///     default eight probes can stop a few triangles ABOVE its 5,000 target; LOD2/LOD3 keep the
        ///     default so their baked meshes do not change.
        /// </summary>
        /// <param name="preferAtOrBelow">
        ///     LOD1's budget is a CAP, not a midpoint: when true the solver keeps the HIGHEST achieved
        ///     count at or below the target and only overshoots when no probe reached it. The far levels
        ///     keep the default closest-count rule, so their baked meshes do not change.
        /// </param>
        public static TriangleTarget SimplifyToTriangles(
            Mesh source, int targetTriangles, Preservation preservation,
            int[] keepSubMeshes, bool weldDuplicatePositions, int iterations, bool preferAtOrBelow,
            StringBuilder log)
        {
            if (source == null || !source.isReadable || targetTriangles <= 0)
            {
                log?.AppendLine("  target simplify SKIPPED: unusable source or target " + targetTriangles);
                return default;
            }

            if (!ValidateKeep(source, keepSubMeshes, log)) return default;

            var input = source;
            var ownsInput = false;
            if (weldDuplicatePositions)
            {
                input = BuildWeldedMesh(source, log);
                ownsInput = input != null;
                if (input == null)
                {
                    log?.AppendLine("  weld SKIPPED: using the unwelded source (counts will sit at the seam floor)");
                    input = source;
                }
            }

            try
            {
                return Bisect(input, targetTriangles, preservation, keepSubMeshes, iterations,
                    preferAtOrBelow, log);
            }
            finally
            {
                if (ownsInput) Object.DestroyImmediate(input);
            }
        }

        /// <summary>The bisection, on the mesh it is given (which it does not own).</summary>
        private static TriangleTarget Bisect(
            Mesh input, int targetTriangles, Preservation preservation, int[] keepSubMeshes,
            int iterations, bool preferAtOrBelow, StringBuilder log)
        {
            var best = default(TriangleTarget);
            var hasBest = false;
            var low = MinimumQuality;
            var high = 1f;
            var probes = Mathf.Max(1, iterations);

            log?.AppendLine("  target " + targetTriangles + " t: preservation=" + preservation.Describe() +
                            " keep=" + DescribeKeep(keepSubMeshes) + " probes=" + probes);

            for (var i = 0; i < probes; i++)
            {
                var quality = (low + high) * 0.5f;
                var probe = ProbeAt(input, quality, preservation, keepSubMeshes, out var triangles);
                if (probe == null)
                {
                    log?.AppendLine("  target simplify: probe at quality " + quality + " produced no mesh; stopping");
                    break;
                }

                log?.AppendLine("  target " + targetTriangles + " t: probe " + (i + 1) + "/" + probes +
                                " quality=" + quality.ToString("F4") + " -> " + triangles + " t");
                if (!hasBest ||
                    IsBetterCandidate(triangles, best.Triangles, targetTriangles, preferAtOrBelow))
                {
                    if (best.Mesh != null) Object.DestroyImmediate(best.Mesh);
                    best = new TriangleTarget(probe, quality, triangles);
                    hasBest = true;
                }
                else
                {
                    Object.DestroyImmediate(probe);
                }

                // Too many triangles means the ratio was too generous, so the upper half goes - and the other
                // way round. Never trust the direction to be monotonic; the rule above keeps the best probe
                // seen regardless of which half it came from.
                if (triangles > targetTriangles) high = quality;
                else low = quality;
            }

            log?.AppendLine("  target " + targetTriangles + " t: best quality=" + best.Quality.ToString("F4") +
                            " achieved " + best.Triangles + " t (" +
                            Mathf.Abs(best.Triangles - targetTriangles) + " off)");
            return best;
        }

        /// <summary>
        ///     LOD1's cap rule keeps the highest count that does not exceed the target; the far levels keep
        ///     the closest count on either side. When the cap is unreachable the closest overshoot wins.
        /// </summary>
        private static bool IsBetterCandidate(
            int candidate, int best, int targetTriangles, bool preferAtOrBelow)
        {
            if (!preferAtOrBelow)
                return Mathf.Abs(candidate - targetTriangles) < Mathf.Abs(best - targetTriangles);

            var candidateFits = candidate <= targetTriangles;
            var bestFits = best <= targetTriangles;
            if (candidateFits != bestFits) return candidateFits;
            return candidateFits ? candidate > best : candidate < best;
        }

        /// <summary>Rejects an out-of-range submesh index before a probe is spent on it.</summary>
        private static bool ValidateKeep(Mesh source, int[] keepSubMeshes, StringBuilder log)
        {
            if (keepSubMeshes == null) return true;
            if (keepSubMeshes.Length == 0)
            {
                log?.AppendLine("  target simplify SKIPPED: no submeshes kept");
                return false;
            }

            for (var i = 0; i < keepSubMeshes.Length; i++)
            {
                if (keepSubMeshes[i] >= 0 && keepSubMeshes[i] < source.subMeshCount) continue;
                log?.AppendLine("  target simplify SKIPPED: submesh " + keepSubMeshes[i] + " is out of range");
                return false;
            }
            return true;
        }

        private static string DescribeKeep(int[] keepSubMeshes)
        {
            if (keepSubMeshes == null) return "all";
            var names = new string[keepSubMeshes.Length];
            for (var i = 0; i < names.Length; i++) names[i] = keepSubMeshes[i].ToString();
            return string.Join(",", names);
        }

        /// <summary>One bisection probe: a FRESH clone in, that clone destroyed, the simplified mesh out.</summary>
        private static Mesh ProbeAt(
            Mesh input, float quality, Preservation preservation, int[] keepSubMeshes, out int triangles)
        {
            triangles = 0;
            var clone = Object.Instantiate(input);
            try
            {
                var result = Simplify(clone, quality, preservation, keepSubMeshes, null);
                triangles = Triangles(result);
                return result;
            }
            finally
            {
                Object.DestroyImmediate(clone);
            }
        }

        /// <summary>Triangles across every submesh.</summary>
        public static int Triangles(Mesh mesh)
        {
            if (mesh == null) return 0;

            var total = 0;
            for (var i = 0; i < mesh.subMeshCount; i++)
                total += (int)(mesh.GetIndexCount(i) / 3);

            return total;
        }

        /// <summary>
        ///     DELIBERATELY BROKEN PATH. Kept only so <c>CivilianSimplifierStage0</c> can prove it is
        ///     broken rather than assert it from a code read.
        /// </summary>
        /// <remarks>
        ///     This is the API shape a reader would reach for first, and it fails quietly. The
        ///     <c>Vertices</c> setter runs <c>bindposes = null;</c> and there is no public setter to put
        ///     them back, so <c>ToMesh()</c> returns a mesh with populated <c>boneWeights</c> and null
        ///     <c>bindposes</c> - which then trips SkinnedMeshRenderer's length validation. It also
        ///     drops <c>Colors</c> (never set) and the 3-/4-component UV channels, because
        ///     <c>SetUVs(int, IList&lt;Vector2&gt;)</c> nulls <c>vertUV3D</c>/<c>vertUV4D</c>.
        ///     <para>
        ///     IF A FUTURE PACKAGE VERSION FIXES THIS, the Stage 0 report flips from
        ///     <c>CONFIRMED</c> to <c>NOT_CONFIRMED</c>: delete this method, the warning in
        ///     <see cref="Simplify" />'s header, and the Stage 0 comparison.
        ///     </para>
        /// </remarks>
        public static Mesh SimplifyViaManualFeedForDiagnosis(Mesh source, float quality)
        {
            if (source == null || !source.isReadable) return null;

            var manual = new MeshSimplifier();
            manual.Vertices = source.vertices;
            manual.Normals = source.normals;
            manual.Tangents = source.tangents;
            manual.UV1 = source.uv;
            manual.BoneWeights = source.boneWeights;
            for (var i = 0; i < source.subMeshCount; i++)
                manual.AddSubMeshTriangles(source.GetTriangles(i));

            manual.SimplifyMesh(Mathf.Clamp01(quality));
            return manual.ToMesh();
        }
    }
}
#endif
