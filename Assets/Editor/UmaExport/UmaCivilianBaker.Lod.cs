#if UNITY_EDITOR
// UmaCivilianBaker.Lod.cs
// Crowd-prefab extras: Animator culling and a four-level LODGroup built with CivilianTierSimplifier.
//
// THE TIERS ARE TRIANGLE RATIOS, NOT SCREEN HEIGHTS. The mesh levels are 1.0 / 0.5 / 0.25 of LOD0 plus the
// lowest triangle count the simplifier will actually accept (target 1000, measured to land at ~1548 because
// seam/border preservation forbids the rest). The heights below are the screen-relative transitions at which
// Unity switches between them, and are the only values LODGroup itself understands.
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

        /// <summary>The measured "lowest the simplifier accepts" request, from civilian-optimiser/stage0.txt.</summary>
        private const int LodLowestTargetTriangles = 1000;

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
            var expectedBindposes = source.bindposes != null ? source.bindposes.Length : 0;

            // The RESOLVED folder, so a zombie twin's LOD meshes land beside its prefab rather than in the
            // crowd folder. For a crowd request with no override this is CrowdTargetFolder, unchanged.
            var folder = request.TargetFolder;

            var meshes = new Mesh[4];
            meshes[0] = source;
            meshes[1] = BuildLodMesh(source, 0.5f, expectedBindposes, request.AssetId, "lod1", folder, report) ?? source;
            meshes[2] = BuildLodMesh(source, 0.25f, expectedBindposes, request.AssetId, "lod2", folder, report) ?? source;

            var lowest = CivilianTierSimplifier.SimplifyToTriangles(source, LodLowestTargetTriangles, report);
            meshes[3] = SaveLodMesh(lowest.Mesh, expectedBindposes, request.AssetId, "lod3", folder, report) ?? source;

            var lods = new LOD[LodScreenHeights.Length];
            for (var i = 0; i < lods.Length; i++)
            {
                var renderer = i == 0
                    ? sourceRenderer
                    : CreateLodRenderer(sourceRenderer, meshes[i], i, report);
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
                              CivilianTierSimplifier.Triangles(meshes[3]));
        }

        private static Mesh BuildLodMesh(
            Mesh source, float quality, int expectedBindposes, string assetId, string suffix, string folder,
            StringBuilder report)
        {
            // A FRESH mesh per level: Simplify clones internally, so a failed save must destroy ours.
            var simplified = CivilianTierSimplifier.Simplify(source, quality, report);
            return SaveLodMesh(simplified, expectedBindposes, assetId, suffix, folder, report);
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
            SkinnedMeshRenderer source, Mesh mesh, int index, StringBuilder report)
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
            lod.sharedMaterials = source.sharedMaterials;
            lod.localBounds = source.localBounds;
            lod.updateWhenOffscreen = source.updateWhenOffscreen;

            report.AppendLine("  LOD" + index + " renderer=" + clone.name +
                              " bones=" + (lod.bones != null ? lod.bones.Length : 0));
            return lod;
        }
    }
}
#endif
