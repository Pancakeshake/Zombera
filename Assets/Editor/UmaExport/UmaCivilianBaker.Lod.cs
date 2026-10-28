#if UNITY_EDITOR
// UmaCivilianBaker.Lod.cs
// Crowd-prefab extras: Animator culling and a four-level LODGroup built with CivilianTierSimplifier.
//
// THE TIERS ARE ABSOLUTE TRIANGLE TARGETS, NOT RATIOS. LOD1 keeps every preservation flag, keeps every
// card (hair included) AND asks the simplifier for 5000. It also WELDS exact duplicate positions before
// simplifying, because without the weld SmartLink freezes a seam rim around every UV island and the
// identical 5000 request stops at 19-25k on the heavy males. The weld leaves Preservation.All in force for
// any genuine seam, but it is what makes the near-level target reachable. LOD2 (2500) and LOD3 (1000) do
// three things the near level does not:
//   1. Strip alpha-card submeshes from the mesh AND the material array (LOD2: brows/lashes; LOD3: all
//      cards), which is what takes LOD3 to one material.
//   2. Relax UV-seam and foldover preservation (rims-only at LOD2, none at LOD3).
//   3. Keep the DEFAULT eight-probe bisection, while LOD1 asks for twelve so its 5,000 target cannot
//      stop a few triangles high. All four matters are measured offline by tools/offline/lod-probe;
//      the bake report prints the achieved counts and material counts.
// The heights below are the screen-relative transitions at which Unity switches between them, and are
// the only values LODGroup itself understands.
//
// THE SIMPLIFIER'S MESHES ARE OWNED BY THE CALLER, so every successful level is saved as a project asset in
// the same folder as the prefab. A level that fails falls back to the LOD0 mesh rather than leaving a hole in
// the LOD array - the report says which happened.

using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>Screen-relative heights for LOD0..LOD3. Must be strictly descending.</summary>
        private static readonly float[] LodScreenHeights = { 0.60f, 0.30f, 0.12f, 0.04f };

        /// <summary>
        ///     Absolute LOD1 target (design §R3: ≤ 5k). Reached on all 16 bodies by welding duplicate
        ///     positions first; the unwelded 5000 request stopped at the UV-island seam floor (19-25k on
        ///     the heavy males). The bake report prints the achieved count for every body.
        /// </summary>
        private const int Lod1TargetTriangles = 5000;

        /// <summary>
        ///     LOD1 asks for twelve bisection probes instead of the default eight, because the near target
        ///     can fall between two coarse samples (e.g. 5,020 with eight). LOD2/LOD3 keep the default so
        ///     their baked meshes stay byte-identical.
        /// </summary>
        private const int Lod1BisectionIterations = 12;

        /// <summary>Absolute LOD2 target (design §R3: ≤ 2.5k). The welded 20261027 mesh reaches ~2.4k.</summary>
        private const int Lod2TargetTriangles = 2500;

        /// <summary>Absolute LOD3 target (design §R3: ≤ 1.2k). The welded 20261027 atlas reaches ~960.</summary>
        private const int Lod3TargetTriangles = 1000;

        // TUNING (AGENTS §3): the per-level preservation sets live here, not inside the builder. LOD1 keeps
        // every flag AND every card, as the nearest level; the weld is what makes its 5,000 target reachable.
        // LOD2 keeps the open rims because they are the silhouette but allows UV-seam and foldover collapses;
        // LOD3 drops all three. Changing either line changes the achieved counts, which the bake report prints.
        private static readonly CivilianTierSimplifier.Preservation Lod2Preservation =
            CivilianTierSimplifier.Preservation.RimsOnly;

        private static readonly CivilianTierSimplifier.Preservation Lod3Preservation =
            CivilianTierSimplifier.Preservation.None;

        private static void ApplyCrowdExtras(
            GameObject go, Animator animator, CivilianBakeRequest request, StringBuilder report)
        {
            if (animator != null)
            {
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                report.AppendLine("animator.cullingMode=" + animator.cullingMode);
            }

            ApplyLodGroup(go, request, report);
        }

        private static void ApplyLodGroup(GameObject go, CivilianBakeRequest request, StringBuilder report)
        {
            var sourceRenderer = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (sourceRenderer == null || sourceRenderer.sharedMesh == null)
            {
                report.AppendLine("LOD: SKIPPED - no SkinnedMeshRenderer with a mesh");
                return;
            }

            var source = sourceRenderer.sharedMesh;
            var sourceMaterials = sourceRenderer.sharedMaterials;
            var expectedBindposes = source.bindposes != null ? source.bindposes.Length : 0;

            // The RESOLVED folder, so a zombie twin's LOD meshes land beside its prefab rather than in the
            // crowd folder. For a crowd request with no override this is CrowdTargetFolder, unchanged.
            var folder = request.TargetFolder;

            // The far levels relax TWO independent limits, and both are measured in the bake report:
            //   * the UV-island seam flags, by welding exact duplicate positions before simplifying
            //     (the triangle floor: 6,189 -> ~960 on 20261027);
            //   * the alpha-card submeshes, by dropping them AND their material slots (the draw count:
            //     5 -> 1 material at LOD3). LOD2 keeps hair, drops brows/lashes.
            var keepLod2 = LodKeptSubmeshes(request, source, 2, report);
            var keepLod3 = LodKeptSubmeshes(request, source, 3, report);
            var materialsLod2 = LodKeptMaterials(sourceMaterials, keepLod2);
            var materialsLod3 = LodKeptMaterials(sourceMaterials, keepLod3);

            var meshes = new Mesh[4];
            var levelMaterials = new Material[4][];
            meshes[0] = source;
            levelMaterials[0] = sourceMaterials;

            meshes[1] = BuildLodMeshToTarget(
                source, Lod1TargetTriangles, CivilianTierSimplifier.Preservation.All, expectedBindposes,
                request.AssetId, "lod1", folder, null, true, report, Lod1BisectionIterations, true) ?? source;
            levelMaterials[1] = sourceMaterials;

            var lod2 = BuildLodMeshToTarget(
                source, Lod2TargetTriangles, Lod2Preservation, expectedBindposes,
                request.AssetId, "lod2", folder, keepLod2, true, report);
            meshes[2] = lod2 ?? source;
            // A failed level falls back to the LOD0 mesh, so it must also fall back to the LOD0 material
            // array - using the filtered array against an unfiltered mesh is exactly the misalignment the
            // keep list exists to avoid.
            levelMaterials[2] = lod2 != null ? materialsLod2 : sourceMaterials;

            var lod3 = BuildLodMeshToTarget(
                source, Lod3TargetTriangles, Lod3Preservation, expectedBindposes,
                request.AssetId, "lod3", folder, keepLod3, true, report);
            meshes[3] = lod3 ?? source;
            levelMaterials[3] = lod3 != null ? materialsLod3 : sourceMaterials;

            var lods = new LOD[LodScreenHeights.Length];
            for (var i = 0; i < lods.Length; i++)
            {
                var renderer = i == 0
                    ? sourceRenderer
                    : CreateLodRenderer(sourceRenderer, meshes[i], i, levelMaterials[i], report);
                lods[i] = new LOD(LodScreenHeights[i], new Renderer[] { renderer });
            }

            var group = go.GetComponent<LODGroup>();
            if (group == null) group = go.AddComponent<LODGroup>();
            group.SetLODs(lods);
            group.RecalculateBounds();

            report.AppendLine("LODGroup levels=" + lods.Length.ToString(CultureInfo.InvariantCulture) +
                              " heights=" + string.Join(",", LodScreenHeights) +
                              " tris=" + CivilianTierSimplifier.Triangles(meshes[0]) + "/" +
                              CivilianTierSimplifier.Triangles(meshes[1]) + "/" +
                              CivilianTierSimplifier.Triangles(meshes[2]) + "/" +
                              CivilianTierSimplifier.Triangles(meshes[3]) +
                              " mats=" + MaterialCount(levelMaterials[0]) + "/" +
                              MaterialCount(levelMaterials[1]) + "/" +
                              MaterialCount(levelMaterials[2]) + "/" +
                              MaterialCount(levelMaterials[3]));
        }

        private static int MaterialCount(Material[] materials)
        {
            return materials != null ? materials.Length : 0;
        }

        private static Mesh BuildLodMeshToTarget(
            Mesh source, int targetTriangles, CivilianTierSimplifier.Preservation preservation,
            int expectedBindposes, string assetId, string suffix, string folder,
            int[] keepSubMeshes, bool weldDuplicatePositions, StringBuilder report, int iterations = 8,
            bool preferAtOrBelow = false)
        {
            var simplified = CivilianTierSimplifier.SimplifyToTriangles(
                source, targetTriangles, preservation, keepSubMeshes, weldDuplicatePositions, iterations,
                preferAtOrBelow, report);
            return SaveLodMesh(simplified.Mesh, expectedBindposes, assetId, suffix, folder, report);
        }

        /// <summary>
        ///     Saves one simplified level as an asset in <paramref name="folder" /> (the request's resolved
        ///     target folder) and returns it, or destroys it and returns null when the mesh is unusable
        ///     (null, or bindposes that no longer match the 111-bone skeleton).
        /// </summary>
        private static Mesh SaveLodMesh(
            Mesh mesh, int expectedBindposes, string assetId, string suffix, string folder, StringBuilder report)
        {
            if (mesh == null)
            {
                report.AppendLine("  LOD " + suffix + ": simplification produced no mesh (falls back to LOD0)");
                return null;
            }

            var actualBindposes = mesh.bindposes != null ? mesh.bindposes.Length : 0;
            if (actualBindposes != expectedBindposes)
            {
                // A renderer with more bones than bindposes fails SkinnedMeshRenderer validation at save
                // time, which reads as "the prefab is corrupt" rather than "this LOD was not usable".
                report.AppendLine("  LOD " + suffix + ": bindposes " + actualBindposes + " != LOD0 " +
                                  expectedBindposes + " (falls back to LOD0)");
                UnityEngine.Object.DestroyImmediate(mesh);
                return null;
            }

            var path = folder + "/CivilianMesh_" + assetId + "_" + suffix + ".asset";
            mesh.name = "CivilianMesh_" + assetId + "_" + suffix;
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            report.AppendLine("  LOD " + suffix + ": " + CivilianTierSimplifier.Triangles(mesh) + " tris -> " + path);
            return mesh;
        }

        /// <summary>
        ///     Clones the LOD0 renderer's bone bindings onto a sibling object, so LODGroup can show the same
        ///     animated skeleton at a simplified mesh. Only the active level is skinned, so N levels do not
        ///     cost N skins per frame.
        /// </summary>
        private static SkinnedMeshRenderer CreateLodRenderer(
            SkinnedMeshRenderer source, Mesh mesh, int index, Material[] materials, StringBuilder report)
        {
            var clone = new GameObject(source.name + "_lod" + index.ToString(CultureInfo.InvariantCulture));
            var parent = source.transform.parent != null ? source.transform.parent : source.transform;
            clone.transform.SetParent(parent, false);
            clone.transform.localPosition = source.transform.localPosition;
            clone.transform.localRotation = source.transform.localRotation;
            clone.transform.localScale = source.transform.localScale;

            var lod = clone.AddComponent<SkinnedMeshRenderer>();
            lod.sharedMesh = mesh;
            lod.bones = source.bones;
            lod.rootBone = source.rootBone;
            // The FILTERED array, not source.sharedMaterials: a stripped submesh must not leave the
            // renderer's material slots shifted by one.
            lod.sharedMaterials = materials != null ? materials : source.sharedMaterials;
            lod.localBounds = source.localBounds;
            lod.updateWhenOffscreen = source.updateWhenOffscreen;

            report.AppendLine("  LOD" + index + " renderer=" + clone.name +
                              " bones=" + (lod.bones != null ? lod.bones.Length : 0) +
                              " materials=" + (lod.sharedMaterials != null ? lod.sharedMaterials.Length : 0) +
                              " subMeshes=" + mesh.subMeshCount);
            if (lod.sharedMaterials == null || lod.sharedMaterials.Length != mesh.subMeshCount)
                report.AppendLine("  WARNING LOD" + index + " material/submesh count mismatch - the stripper or" +
                                  " the fallback path produced an unaligned renderer");
            return lod;
        }
    }
}
#endif
