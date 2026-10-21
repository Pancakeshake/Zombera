// STAGE 0 — prove the vendored UnityMeshSimplifier actually works on this mesh before anything is
// built on top of it. The whole plan is gated on this verdict.
//
// IT TESTS THE REVIEWERS' CLAIMS RATHER THAN TRUSTING THEM. A review asserted that the manual feed path
// (Vertices / Normals / UV1 / BoneWeights / AddSubMeshTriangles) nulls bindposes and drops Colors, UV
// 3D/4D and blend shapes, while Initialize(mesh) carries them. Both paths are exercised here and the
// difference is measured, because if the claim is wrong the chosen API is wrong.
//
// BONE WEIGHTS ARE THE THING TO WATCH. The simplifier's internal Vertex struct has NO bone-weight field
// (Runtime/Internal/Vertex.cs holds only index, p, tstart, tcount, q and three edge flags), and
// InterpolateVertexAttributes carries a literal
//   // TODO: How do we interpolate the bone weights? Do we have to?
// So collapsed vertices inherit a surviving vertex's weights wholesale. Every count-based check passes
// on a mesh whose weights are wrong; only the range / normalisation / fidelity numbers below can see it.
//
// Run: unity command run_script --file AgentScripts/Stage0MeshSimplifierProbe.cs --entry Stage0MeshSimplifierProbe.Run

using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityMeshSimplifier;

internal static class Stage0MeshSimplifierProbe
{
    private const string MeshPath = "Assets/00_Inbox/Characters/UmaCivilians/CivilianMesh_20260119.asset";
    private const string OutPath = @"A:\Zombera\artifacts\civilian-optimiser\stage0.txt";

    // The plan's LOD1 target against the measured 11328-tri source.
    private const int TargetTriangles = 4500;

    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("STAGE 0 - UNITYMESHSIMPLIFIER ON A REAL BAKED CIVILIAN MESH");
        sb.AppendLine("unity=" + Application.unityVersion);

        var source = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (source == null)
        {
            sb.AppendLine("FAILED: mesh not found at " + MeshPath);
            return Finish(sb, "FAILED: mesh not found");
        }

        sb.AppendLine();
        sb.AppendLine("--- source ---");
        Describe(source, "source", sb);

        var sourceTriangles = Triangles(source);
        var quality = Mathf.Clamp01((float)TargetTriangles / Mathf.Max(1, sourceTriangles));
        sb.AppendLine("requestedQuality=" + quality.ToString("F4", CultureInfo.InvariantCulture) +
                      " (target " + TargetTriangles + " tris of " + sourceTriangles + ")");

        // ---------------------------------------------------------------- path A: Initialize(mesh)
        sb.AppendLine();
        sb.AppendLine("--- PATH A: Initialize(mesh) ---");
        Mesh viaInitialize = null;
        try
        {
            var simplifier = new MeshSimplifier();
            simplifier.Initialize(source);

            var options = simplifier.SimplificationOptions;
            options.PreserveBorderEdges = true;
            options.PreserveUVSeamEdges = true;
            options.PreserveUVFoldoverEdges = true;
            options.EnableSmartLink = true;
            simplifier.SimplificationOptions = options;

            simplifier.SimplifyMesh(quality);
            viaInitialize = simplifier.ToMesh();
        }
        catch (System.Exception exception)
        {
            sb.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
        }

        if (viaInitialize == null)
        {
            sb.AppendLine("PATH A produced no mesh");
        }
        else
        {
            Describe(viaInitialize, "resultA", sb);
            Compare(source, viaInitialize, "A", sb);
        }

        // ---------------------------------------------------------------- path B: manual feed
        // Only here to falsify or confirm the reviewers' claim about bindposes and dropped attributes.
        sb.AppendLine();
        sb.AppendLine("--- PATH B: manual property feed (expected to be WORSE - this is the test) ---");
        Mesh viaManual = null;
        try
        {
            var manual = new MeshSimplifier();
            manual.Vertices = source.vertices;
            manual.Normals = source.normals;
            manual.Tangents = source.tangents;
            manual.UV1 = source.uv;
            manual.BoneWeights = source.boneWeights;
            for (var i = 0; i < source.subMeshCount; i++)
                manual.AddSubMeshTriangles(source.GetTriangles(i));

            manual.SimplifyMesh(quality);
            viaManual = manual.ToMesh();
        }
        catch (System.Exception exception)
        {
            sb.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
        }

        if (viaManual == null)
        {
            sb.AppendLine("PATH B produced no mesh");
        }
        else
        {
            Describe(viaManual, "resultB", sb);
            Compare(source, viaManual, "B", sb);
        }

        // ---------------------------------------------------------------- verdict
        sb.AppendLine();
        sb.AppendLine("--- VERDICT ---");
        var aKeptBindposes = viaInitialize != null &&
                             viaInitialize.bindposes != null &&
                             viaInitialize.bindposes.Length == source.bindposes.Length;
        var bKeptBindposes = viaManual != null &&
                             viaManual.bindposes != null &&
                             viaManual.bindposes.Length == source.bindposes.Length;

        sb.AppendLine("A_kept_bindposes=" + aKeptBindposes + "  B_kept_bindposes=" + bKeptBindposes);
        sb.AppendLine("REVIEW_CLAIM_BINDPOSES=" +
                      (aKeptBindposes && !bKeptBindposes
                          ? "CONFIRMED (Initialize keeps them, manual loses them)"
                          : "NOT_CONFIRMED - inspect the numbers above"));
        sb.AppendLine("SELECTED_API=" + (aKeptBindposes ? "Initialize(mesh)" : "NONE - investigate"));

        if (viaInitialize != null)
        {
            var achieved = Triangles(viaInitialize);
            var error = Mathf.Abs(achieved - TargetTriangles) / (float)TargetTriangles;
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "ACHIEVED tris={0} target={1} error={2:P1}", achieved, TargetTriangles, error));
        }

        return Finish(sb, "STAGE0 done");
    }

    private static void Describe(Mesh mesh, string label, StringBuilder sb)
    {
        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "{0}: verts={1} tris={2} subMeshes={3} bindposes={4} boneWeights={5} uv={6} uv2={7} colors={8} blendShapes={9} readable={10}",
            label, mesh.vertexCount, Triangles(mesh), mesh.subMeshCount,
            mesh.bindposes != null ? mesh.bindposes.Length : -1,
            mesh.boneWeights != null ? mesh.boneWeights.Length : -1,
            mesh.uv != null ? mesh.uv.Length : -1,
            mesh.uv2 != null ? mesh.uv2.Length : -1,
            mesh.colors != null ? mesh.colors.Length : -1,
            mesh.blendShapeCount,
            mesh.isReadable));

        for (var i = 0; i < mesh.subMeshCount; i++)
            sb.AppendLine("    sub[" + i + "] tris=" + (int)(mesh.GetIndexCount(i) / 3));
    }

    /// <summary>
    ///     The checks that matter. Counts alone cannot see a wrong carry, so this reports weight RANGE
    ///     and NORMALISATION too - the two failure modes that pass a "weighted == vertexCount" test.
    /// </summary>
    private static void Compare(Mesh source, Mesh result, string label, StringBuilder sb)
    {
        sb.AppendLine("  [" + label + "] subMeshCount source=" + source.subMeshCount +
                      " result=" + result.subMeshCount +
                      (source.subMeshCount == result.subMeshCount ? " OK" : " CHANGED"));

        var weights = result.boneWeights;
        if (weights == null || weights.Length == 0)
        {
            sb.AppendLine("  [" + label + "] boneWeights=MISSING");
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

            var error = Mathf.Abs(sum - 1f);
            if (error > worstSumError) worstSumError = error;
            if (error > 1e-3f) unnormalised++;

            // A weight pointing outside the skeleton is non-zero, so it passes "is it weighted?" and
            // Unity then clamps it - vertices collapse to the origin with every other check green.
            if (w.weight0 > 0f && w.boneIndex0 >= boneCount) outOfRange++;
            if (w.weight1 > 0f && w.boneIndex1 >= boneCount) outOfRange++;
            if (w.weight2 > 0f && w.boneIndex2 >= boneCount) outOfRange++;
            if (w.weight3 > 0f && w.boneIndex3 >= boneCount) outOfRange++;

            if (w.weight0 > 0f && w.boneIndex0 > maxBoneIndex) maxBoneIndex = w.boneIndex0;
            if (w.weight1 > 0f && w.boneIndex1 > maxBoneIndex) maxBoneIndex = w.boneIndex1;
            if (w.weight2 > 0f && w.boneIndex2 > maxBoneIndex) maxBoneIndex = w.boneIndex2;
            if (w.weight3 > 0f && w.boneIndex3 > maxBoneIndex) maxBoneIndex = w.boneIndex3;
        }

        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "  [{0}] weights={1} boneCount={2} maxBoneIndex={3} unweighted={4} outOfRange={5} unnormalised={6} worstSumError={7:F5}",
            label, weights.Length, boneCount, maxBoneIndex, unweighted, outOfRange, unnormalised, worstSumError));
    }

    private static int Triangles(Mesh mesh)
    {
        var total = 0;
        for (var i = 0; i < mesh.subMeshCount; i++)
            total += (int)(mesh.GetIndexCount(i) / 3);
        return total;
    }

    private static string Finish(StringBuilder sb, string message)
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(OutPath));
        System.IO.File.WriteAllText(OutPath, sb.ToString(), new UTF8Encoding(false));
        return message + "\n" + sb;
    }
}
