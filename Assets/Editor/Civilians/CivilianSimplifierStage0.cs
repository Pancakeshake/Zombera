#if UNITY_EDITOR
// CivilianSimplifierStage0.cs
// STAGE 0 of the civilian optimisation plan: the verdict everything else is gated on.
//
// Two questions, both answered by measurement rather than by reading the package source:
//   1. Does the vendored UnityMeshSimplifier actually work on a real baked UMA civilian mesh?
//   2. Which API path is correct - Initialize(mesh), or the manual property feed?
//
// WHY BOTH PATHS ARE RUN. A review claimed Initialize keeps bindposes/Colors/UV3D-4D/blend shapes and
// the manual feed loses them. That claim determines the API the whole optimiser is built on, so it is
// falsified here rather than trusted. If the report says NOT_CONFIRMED, the seam's API choice is wrong.
//
// WHY WEIGHT *RANGE* AND *NORMALISATION* ARE REPORTED, NOT JUST COUNTS. The simplifier carries bone
// weights through a vertex index and never interpolates them, so a collapsed vertex inherits a survivor's
// weights wholesale. Three concrete broken rigs pass a "every vertex is weighted" check:
//   * every vertex on one bone at weight 1  -> a rigid statue that still moves when posed
//   * boneIndex0 = 200 on a 111-bone rig    -> non-zero, counted, then clamped by Unity
//   * four weights of 0.1 each (sum 0.4)    -> non-zero, counted, mesh contracts toward the origin
// Only out-of-range and unnormalised counts expose those.
//
// Run: scripts\Run-UnityJob.ps1 -EvalFile AgentScripts\queue-stage0-simplifier.cs

using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>Queues the Stage 0 validation of the vendored mesh simplifier.</summary>
    public static class CivilianSimplifierStage0
    {
        private const string MeshPath = "Assets/00_Inbox/Characters/UmaCivilians/CivilianMesh_20260119.asset";
        private const string OutputRelativeDir = "artifacts/civilian-optimiser";

        /// <summary>The plan's LOD1 target against the measured 11328-triangle source.</summary>
        private const int TargetTriangles = 4500;

        public static string Queue() =>
            EditorJobQueue.TryBegin("civilian-simplifier-stage0", Run, out var error)
                ? "queued"
                : "refused: " + error;

        private static EditorJobResult Run()
        {
            var log = new StringBuilder();
            log.AppendLine("STAGE 0 - VENDORED UNITYMESHSIMPLIFIER ON A REAL BAKED CIVILIAN MESH");
            log.AppendLine("unity=" + Application.unityVersion);
            log.AppendLine("mesh=" + MeshPath);

            var source = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (source == null)
                return Finish(log, "FAILED: mesh not found at " + MeshPath);

            log.AppendLine();
            log.AppendLine("--- source ---");
            Describe(source, "source", log);

            var sourceTriangles = CivilianTierSimplifier.Triangles(source);
            if (sourceTriangles <= 0)
                return Finish(log, "FAILED: source mesh has no triangles");

            var quality = Mathf.Clamp01((float)TargetTriangles / sourceTriangles);
            log.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "requested quality={0:F4} (target {1} tris of {2})", quality, TargetTriangles, sourceTriangles));

            // ------------------------------------------------------------ path A: the seam's real API
            log.AppendLine();
            log.AppendLine("--- PATH A: Initialize(mesh)  [the API the optimiser will use] ---");
            var viaInitialize = CivilianTierSimplifier.Simplify(source, quality, log);
            var aOk = viaInitialize != null;
            if (aOk)
            {
                Describe(viaInitialize, "resultA", log);
                CompareWeights(source, viaInitialize, "A", log);
            }
            else
            {
                log.AppendLine("PATH A produced no mesh");
            }

            // ------------------------------------------------------------ path B: the falsification
            log.AppendLine();
            log.AppendLine("--- PATH B: manual property feed  [expected WORSE; this is the test] ---");
            var viaManual = CivilianTierSimplifier.SimplifyViaManualFeedForDiagnosis(source, quality);
            var bOk = viaManual != null;
            if (bOk)
            {
                Describe(viaManual, "resultB", log);
                CompareWeights(source, viaManual, "B", log);
            }
            else
            {
                log.AppendLine("PATH B produced no mesh");
            }

            // ------------------------------------------------------------ verdict
            log.AppendLine();
            log.AppendLine("--- VERDICT ---");

            var expectedBindposes = source.bindposes != null ? source.bindposes.Length : 0;
            var aBindposes = aOk && viaInitialize.bindposes != null ? viaInitialize.bindposes.Length : 0;
            var bBindposes = bOk && viaManual.bindposes != null ? viaManual.bindposes.Length : 0;

            log.AppendLine("sourceBindposes=" + expectedBindposes);
            log.AppendLine("A_bindposes=" + aBindposes + "  B_bindposes=" + bBindposes);

            var claimConfirmed = aBindposes == expectedBindposes && expectedBindposes > 0 && bBindposes != expectedBindposes;
            log.AppendLine("REVIEW_CLAIM_BINDPOSES=" + (claimConfirmed
                ? "CONFIRMED (Initialize keeps them, manual feed loses them)"
                : "NOT_CONFIRMED - inspect the numbers above before choosing an API"));

            // The same two counts for the attributes the manual path is said to drop.
            log.AppendLine("A_uv=" + Length(aOk, viaInitialize, m => m.uv) +
                           " B_uv=" + Length(bOk, viaManual, m => m.uv) +
                           "  sourceUv=" + (source.uv != null ? source.uv.Length : 0));
            log.AppendLine("A_colors=" + Length(aOk, viaInitialize, m => m.colors) +
                           " B_colors=" + Length(bOk, viaManual, m => m.colors) +
                           "  sourceColors=" + (source.colors != null ? source.colors.Length : 0));
            log.AppendLine("A_blendShapes=" + (aOk ? viaInitialize.blendShapeCount : -1) +
                           " B_blendShapes=" + (bOk ? viaManual.blendShapeCount : -1) +
                           "  sourceBlendShapes=" + source.blendShapeCount);

            if (aOk)
            {
                var achieved = CivilianTierSimplifier.Triangles(viaInitialize);
                var error = Mathf.Abs(achieved - TargetTriangles) / (float)Mathf.Max(1, TargetTriangles);
                log.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "ACHIEVED tris={0} target={1} error={2:P1}", achieved, TargetTriangles, error));

                // The preservation flags forbid collapses across seams, so landing above target is
                // EXPECTED, not a failure - but it must be reported, never assumed away.
                log.AppendLine(achieved > TargetTriangles
                    ? "  (above target is expected: seam/border/foldover preservation limits collapse)"
                    : "  (at or below target)");
            }

            var verdict = aOk && aBindposes == expectedBindposes ? "PASS" : "FAIL";
            log.AppendLine("STAGE0_VERDICT=" + verdict +
                           " (A produced a mesh with intact bindings: " + (aOk && aBindposes == expectedBindposes) + ")");

            return Finish(log, verdict == "PASS"
                ? "Stage 0 PASS"
                : "Stage 0 FAIL - see report");
        }

        private static void Describe(Mesh mesh, string label, StringBuilder log)
        {
            log.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "{0}: verts={1} tris={2} subMeshes={3} bindposes={4} boneWeights={5} uv={6} uv2={7} colors={8} blendShapes={9} readable={10}",
                label, mesh.vertexCount, CivilianTierSimplifier.Triangles(mesh), mesh.subMeshCount,
                mesh.bindposes != null ? mesh.bindposes.Length : -1,
                mesh.boneWeights != null ? mesh.boneWeights.Length : -1,
                mesh.uv != null ? mesh.uv.Length : -1,
                mesh.uv2 != null ? mesh.uv2.Length : -1,
                mesh.colors != null ? mesh.colors.Length : -1,
                mesh.blendShapeCount,
                mesh.isReadable));

            for (var i = 0; i < mesh.subMeshCount; i++)
                log.AppendLine("    sub[" + i + "] tris=" + (int)(mesh.GetIndexCount(i) / 3));
        }

        /// <summary>
        ///     The three failure modes a naive "is every vertex weighted?" check cannot see.
        /// </summary>
        private static void CompareWeights(Mesh source, Mesh result, string label, StringBuilder log)
        {
            log.AppendLine("  [" + label + "] subMeshCount source=" + source.subMeshCount +
                           " result=" + result.subMeshCount +
                           (source.subMeshCount == result.subMeshCount ? " OK" : " CHANGED"));

            var weights = result.boneWeights;
            if (weights == null || weights.Length == 0)
            {
                log.AppendLine("  [" + label + "] boneWeights=MISSING");
                return;
            }

            var boneCount = source.bindposes != null ? source.bindposes.Length : 0;
            var outOfRange = 0;
            var unnormalised = 0;
            var unweighted = 0;
            var worstSumError = 0f;
            var maxBoneIndex = -1;

            for (var i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                var sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                if (sum <= 0f) unweighted++;

                var sumError = Mathf.Abs(sum - 1f);
                if (sumError > worstSumError) worstSumError = sumError;
                if (sumError > 1e-3f) unnormalised++;

                // A weight pointing outside the skeleton is non-zero, so it passes "is it weighted?" and
                // Unity then clamps it. Vertices collapse to the origin with every other check green.
                if (w.weight0 > 0f && w.boneIndex0 >= boneCount) outOfRange++;
                if (w.weight1 > 0f && w.boneIndex1 >= boneCount) outOfRange++;
                if (w.weight2 > 0f && w.boneIndex2 >= boneCount) outOfRange++;
                if (w.weight3 > 0f && w.boneIndex3 >= boneCount) outOfRange++;

                if (w.weight0 > 0f && w.boneIndex0 > maxBoneIndex) maxBoneIndex = w.boneIndex0;
                if (w.weight1 > 0f && w.boneIndex1 > maxBoneIndex) maxBoneIndex = w.boneIndex1;
                if (w.weight2 > 0f && w.boneIndex2 > maxBoneIndex) maxBoneIndex = w.boneIndex2;
                if (w.weight3 > 0f && w.boneIndex3 > maxBoneIndex) maxBoneIndex = w.boneIndex3;
            }

            log.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  [{0}] weights={1} boneCount={2} maxBoneIndex={3} unweighted={4} outOfRange={5} unnormalised={6} worstSumError={7:F5}",
                label, weights.Length, boneCount, maxBoneIndex, unweighted, outOfRange, unnormalised, worstSumError));
        }

        private static int Length(bool ok, Mesh mesh, System.Func<Mesh, System.Array> selector) =>
            ok && mesh != null ? (selector(mesh)?.Length ?? 0) : -1;

        private static EditorJobResult Finish(StringBuilder log, string message)
        {
            log.AppendLine();
            log.AppendLine(message);

            try
            {
                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutputRelativeDir);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "stage0.txt"), log.ToString(), new UTF8Encoding(false));
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[CivilianSimplifierStage0] could not write report: " + exception.Message);
            }

            return message.StartsWith("FAILED") || message.Contains("FAIL")
                ? EditorJobResult.Failure(message, log.ToString())
                : EditorJobResult.Success(log.ToString());
        }
    }
}
#endif
