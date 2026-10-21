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

using System.Text;
using UnityMeshSimplifier;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Reduces a mesh to a fraction of its triangles, preserving seams, weights and bindings.</summary>
    public static class CivilianTierSimplifier
    {
        /// <summary>
        ///     The lowest ratio the bisection will try. NOT zero: <c>SimplifyMesh</c> clamps its input, so a
        ///     quality of 0 is a legal no-op rather than "remove everything", and a probe there would waste
        ///     one of the eight iterations reporting the source count back.
        /// </summary>
        private const float MinimumQuality = 0.01f;

        /// <summary>Eight halvings of 0.01..1.0, which is finer than the preservation flags let the count move.</summary>
        private const int TargetIterations = 8;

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
        ///     triangle count. Returns null only if the source is unusable.
        /// </summary>
        /// <remarks>
        ///     <paramref name="quality" /> is a REQUEST. The preservation flags below forbid collapses
        ///     across UV seams, borders and foldovers, so the achieved count lands above the target -
        ///     the same behaviour <c>decimate-lod-tiers.py</c> documents for the Blender chain. Callers
        ///     must report the achieved count, never the requested one.
        /// </remarks>
        public static Mesh Simplify(Mesh source, float quality, StringBuilder log)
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

            var options = simplifier.SimplificationOptions;

            // SEAM PRESERVATION IS WHAT PROTECTS THE SHARED ATLAS. A collapse across a UV seam merges two
            // islands into one face, and one face carries one set of UVs - so the texture tears along it.
            // These cost reduction, which is why the achieved count is reported rather than assumed.
            options.PreserveBorderEdges = true;
            options.PreserveUVSeamEdges = true;
            options.PreserveUVFoldoverEdges = true;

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
            if (source == null || !source.isReadable || targetTriangles <= 0)
            {
                log?.AppendLine("  target simplify SKIPPED: unusable source or target " + targetTriangles);
                return default;
            }

            var best = default(TriangleTarget);
            var bestDelta = int.MaxValue;
            var low = MinimumQuality;
            var high = 1f;

            for (var i = 0; i < TargetIterations; i++)
            {
                var quality = (low + high) * 0.5f;
                var probe = ProbeAt(source, quality, out var triangles);
                if (probe == null)
                {
                    log?.AppendLine("  target simplify: probe at quality " + quality + " produced no mesh; stopping");
                    break;
                }

                var delta = Mathf.Abs(triangles - targetTriangles);
                log?.AppendLine("  target " + targetTriangles + " t: probe " + (i + 1) + "/" + TargetIterations +
                                " quality=" + quality.ToString("F4") + " -> " + triangles + " t");
                if (delta < bestDelta)
                {
                    if (best.Mesh != null) Object.DestroyImmediate(best.Mesh);
                    best = new TriangleTarget(probe, quality, triangles);
                    bestDelta = delta;
                }
                else
                {
                    Object.DestroyImmediate(probe);
                }

                // Too many triangles means the ratio was too generous, so the upper half goes - and the other
                // way round. Never trust the direction to be monotonic; the closest probe is kept regardless.
                if (triangles > targetTriangles) high = quality;
                else low = quality;
            }

            log?.AppendLine("  target " + targetTriangles + " t: best quality=" + best.Quality.ToString("F4") +
                            " achieved " + best.Triangles + " t (" + bestDelta + " off)");
            return best;
        }

        /// <summary>One bisection probe: a FRESH clone in, that clone destroyed, the simplified mesh out.</summary>
        private static Mesh ProbeAt(Mesh source, float quality, out int triangles)
        {
            triangles = 0;
            var clone = Object.Instantiate(source);
            try
            {
                var result = Simplify(clone, quality, null);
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
