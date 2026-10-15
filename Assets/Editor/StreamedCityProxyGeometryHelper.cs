#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    internal sealed partial class StreamedCityProxyGeometryHelper
    {
        private readonly bool disableShadowsOnProxyRenderers;

        internal StreamedCityProxyGeometryHelper(bool disableShadowsOnProxyRenderers)
        {
            this.disableShadowsOnProxyRenderers = disableShadowsOnProxyRenderers;
        }

        /// <summary>
        ///     Collapses every mesh renderer into one combined mesh PER MATERIAL, emitting one child renderer
        ///     each. This is the original behaviour and stays byte-for-byte in effect for its callers.
        /// </summary>
        internal bool TryCollapseMeshRenderers(
            GameObject proxyRoot,
            string outputMeshAssetPath,
            out string failureReason)
        {
            return Collapse(proxyRoot, outputMeshAssetPath, null, out failureReason);
        }

        /// <summary>
        ///     Collapses into at most TWO multi-submesh meshes: everything <paramref name="isInteriorNode"/>
        ///     accepts becomes one interior renderer the caller can cull at distance, and everything else
        ///     becomes one shell renderer. At distance the building is a hollow shell; up close the interior
        ///     draws again.
        /// </summary>
        /// <remarks>
        ///     A separate entry point rather than a flag on the method above, so the unsplit behaviour is
        ///     untouched for the other callers. Passing null falls back to it.
        ///     NOTE: two renderers do NOT mean two draw calls - each keeps one submesh per material, and every
        ///     submesh is its own draw. What this buys is renderer count (10-14 down to 2 per building), the
        ///     per-frame culling/traversal work that scales with it, and far more effective GPU instancing.
        ///     The classifier takes a TRANSFORM and not a material on purpose: a material can legitimately be
        ///     used by both an interior and an exterior part (Door_3_Milk is), so grouping by material alone
        ///     could not separate them.
        /// </remarks>
        internal bool TryCollapseMeshRenderersSplit(
            GameObject proxyRoot,
            string outputMeshAssetPath,
            System.Func<Transform, bool> isInteriorNode,
            out string failureReason)
        {
            return Collapse(proxyRoot, outputMeshAssetPath, isInteriorNode, out failureReason);
        }

        private bool Collapse(
            GameObject proxyRoot,
            string outputMeshAssetPath,
            System.Func<Transform, bool> isInteriorNode,
            out string failureReason)
        {
            failureReason = string.Empty;

            if (proxyRoot == null)
            {
                failureReason = "Proxy root is null.";
                return false;
            }

            List<ProxyOutput> outputs;
            if (isInteriorNode == null)
            {
                Dictionary<Material, List<CombineInstance>> grouped;
                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: group renderers"))
                    grouped = BuildMeshCombineGroups(proxyRoot.transform);

                if (grouped.Count == 0)
                {
                    failureReason = "No combineable MeshRenderer/MeshFilter pairs were found for proxy generation.";
                    return false;
                }

                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: combine per material"))
                    outputs = BuildPerMaterialOutputs(MergePerMaterial(grouped, "ProxyMesh_"));
            }
            else
            {
                Dictionary<Material, List<CombineInstance>> shellGroups;
                Dictionary<Material, List<CombineInstance>> interiorGroups;
                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: group renderers"))
                    BuildClassifiedCombineGroups(proxyRoot.transform, isInteriorNode, out shellGroups, out interiorGroups);

                if (shellGroups.Count == 0 && interiorGroups.Count == 0)
                {
                    failureReason = "No combineable MeshRenderer/MeshFilter pairs were found for proxy generation.";
                    return false;
                }

                outputs = new List<ProxyOutput>(2);
                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: combine shell"))
                {
                    var shellParts = MergePerMaterial(shellGroups, "ProxyMesh_Shell_");
                    if (shellParts.Count > 0)
                    {
                        var shell = BuildBucket("ProxyMesh_Shell", shellParts);
                        if (shell.HasValue)
                            outputs.Add(shell.Value);
                    }
                }

                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: combine interior"))
                {
                    var interiorParts = MergePerMaterial(interiorGroups, "ProxyMesh_Interior_");
                    if (interiorParts.Count > 0)
                    {
                        var interior = BuildBucket("ProxyMesh_Interior", interiorParts);
                        if (interior.HasValue)
                            outputs.Add(interior.Value);
                    }
                }
            }

            if (outputs.Count == 0)
            {
                failureReason = "Mesh combine produced no valid output meshes.";
                return false;
            }

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: write mesh asset"))
                WriteMeshAsset(outputMeshAssetPath, outputs);

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: respawn renderers"))
            {
                DestroyAllChildren(proxyRoot.transform);
                SpawnOutputs(proxyRoot, outputs);
            }

            return true;
        }

        /// <summary>One mesh to write into the proxy: a name, the mesh, and its per-submesh materials.</summary>
        private readonly struct ProxyOutput
        {
            internal readonly string Name;
            internal readonly Mesh Mesh;
            internal readonly Material[] Materials;

            internal ProxyOutput(string name, Mesh mesh, Material[] materials)
            {
                Name = name;
                Mesh = mesh;
                Materials = materials;
            }
        }

        /// <summary>Merges each material's instances into one single-submesh mesh.</summary>
        private static List<(Material material, Mesh mesh)> MergePerMaterial(
            Dictionary<Material, List<CombineInstance>> groups, string meshNamePrefix)
        {
            var merged = new List<(Material material, Mesh mesh)>(groups.Count);
            var index = 0;
            foreach (var kvp in groups)
            {
                var mesh = CombineMaterialGroup(kvp.Value, meshNamePrefix + index);
                if (mesh != null)
                {
                    merged.Add((kvp.Key, mesh));
                    index++;
                }
            }

            return merged;
        }

        /// <summary>Merges every instance of ONE material into a single-submesh mesh, or null if empty.</summary>
        private static Mesh CombineMaterialGroup(List<CombineInstance> instances, string meshName)
        {
            if (instances == null || instances.Count == 0)
                return null;

            var estimatedVertexCount = 0;
            for (var i = 0; i < instances.Count; i++)
                if (instances[i].mesh != null)
                    estimatedVertexCount += instances[i].mesh.vertexCount;

            var combinedMesh = new Mesh { name = meshName };
            if (estimatedVertexCount > 65535)
                combinedMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            combinedMesh.CombineMeshes(instances.ToArray(), true, true, false);
            combinedMesh.RecalculateBounds();

            if (combinedMesh.vertexCount == 0)
            {
                Object.DestroyImmediate(combinedMesh);
                return null;
            }

            return combinedMesh;
        }

        /// <summary>The original layout: one renderer per material.</summary>
        private static List<ProxyOutput> BuildPerMaterialOutputs(List<(Material material, Mesh mesh)> perMaterial)
        {
            var outputs = new List<ProxyOutput>(perMaterial.Count);
            for (var i = 0; i < perMaterial.Count; i++)
                outputs.Add(new ProxyOutput(perMaterial[i].mesh.name, perMaterial[i].mesh,
                    new[] { perMaterial[i].material }));

            return outputs;
        }

        /// <summary>
        ///     One bucket (shell or interior) as a single mesh holding one submesh per material, so the
        ///     renderer's material array still lines up with submesh indices. Returns null for an empty
        ///     combine rather than emitting a renderer with no geometry.
        /// </summary>
        private static ProxyOutput? BuildBucket(string name, List<(Material material, Mesh mesh)> parts)
        {
            var combine = new CombineInstance[parts.Count];
            var materials = new Material[parts.Count];
            var estimatedVertexCount = 0;

            for (var i = 0; i < parts.Count; i++)
            {
                combine[i] = new CombineInstance
                {
                    mesh = parts[i].mesh,
                    subMeshIndex = 0,
                    transform = Matrix4x4.identity
                };

                materials[i] = parts[i].material;
                estimatedVertexCount += parts[i].mesh.vertexCount;
            }

            var mesh = new Mesh { name = name };
            if (estimatedVertexCount > 65535)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            // mergeSubMeshes:false is the point - it keeps ONE SUBMESH PER MATERIAL so materials[i] stays
            // aligned with submesh i on the renderer.
            mesh.CombineMeshes(combine, false, true, false);
            mesh.RecalculateBounds();

            // The intermediates are ONLY needed for the combine above. Destroying them before this point
            // leaves the CombineInstances pointing at destroyed meshes and silently yields an empty mesh.
            for (var i = 0; i < parts.Count; i++)
                Object.DestroyImmediate(parts[i].mesh);

            if (mesh.vertexCount == 0)
            {
                Object.DestroyImmediate(mesh);
                return null;
            }

            return new ProxyOutput(name, mesh, materials);
        }

        private static void WriteMeshAsset(string outputMeshAssetPath, List<ProxyOutput> outputs)
        {
            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh delete old"))
            {
                var existingMeshAsset = AssetDatabase.LoadAssetAtPath<Object>(outputMeshAssetPath);
                if (existingMeshAsset != null)
                    AssetDatabase.DeleteAsset(outputMeshAssetPath);
            }

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh create asset"))
                AssetDatabase.CreateAsset(outputs[0].Mesh, outputMeshAssetPath);

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh add sub-assets"))
                for (var i = 1; i < outputs.Count; i++)
                    AssetDatabase.AddObjectToAsset(outputs[i].Mesh, outputMeshAssetPath);

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh persist"))
            {
                // FORCEUPDATE IS CHEAPER THAN SAVING, WHICH IS THE OPPOSITE OF WHAT IT LOOKS LIKE.
                //
                // It reads as redundant — CreateAsset has just created and imported the file, and DeleteAsset
                // already made Unity notice the change — so it was replaced with SaveAssetIfDirty on the mesh
                // objects. MEASURED: that cost 1416 ms for this method against 1267 ms with ForceUpdate, because
                // CreateAsset's import has already happened either way and the save is work ON TOP of it,
                // whereas ForceUpdate only re-runs the importer over a file Unity just read.
                //
                // The real cost here is CreateAsset at 828 ms — writing an 82,000-vertex, 26-submesh mesh into
                // an asset. Reordering cannot avoid it; only writing less mesh would.
                AssetDatabase.ImportAsset(outputMeshAssetPath, ImportAssetOptions.ForceUpdate);
            }
        }

        private void SpawnOutputs(GameObject proxyRoot, List<ProxyOutput> outputs)
        {
            for (var i = 0; i < outputs.Count; i++)
            {
                var child = new GameObject(outputs[i].Name);
                child.transform.SetParent(proxyRoot.transform, false);

                var filter = child.AddComponent<MeshFilter>();
                filter.sharedMesh = outputs[i].Mesh;

                var renderer = child.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = outputs[i].Materials;

                if (disableShadowsOnProxyRenderers)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }

                renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
        }

        /// <summary>The original material-only grouping. Used by the unsplit entry point.</summary>
        private static Dictionary<Material, List<CombineInstance>> BuildMeshCombineGroups(Transform root)
        {
            var groups = new Dictionary<Material, List<CombineInstance>>();
            if (root == null)
                return groups;

            var rootWorldToLocal = root.worldToLocalMatrix;
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);

            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null)
                    continue;

                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null)
                    continue;

                var materials = renderer.sharedMaterials;
                if (materials == null || materials.Length == 0)
                    continue;

                var subMeshCount = Mathf.Min(mesh.subMeshCount, materials.Length);
                if (subMeshCount <= 0)
                    continue;

                var localToRoot = rootWorldToLocal * renderer.transform.localToWorldMatrix;
                for (var subMeshIndex = 0; subMeshIndex < subMeshCount; subMeshIndex++)
                {
                    var material = materials[subMeshIndex];
                    if (material == null)
                        continue;

                    AddInstance(groups, material, mesh, subMeshIndex, localToRoot);
                }
            }

            return groups;
        }

        /// <summary>
        ///     Groups by CLASS and material, so a material used both inside and out produces one submesh in
        ///     each bucket instead of being forced into one of them.
        /// </summary>
        private static void BuildClassifiedCombineGroups(
            Transform root,
            System.Func<Transform, bool> isInteriorNode,
            out Dictionary<Material, List<CombineInstance>> shellGroups,
            out Dictionary<Material, List<CombineInstance>> interiorGroups)
        {
            shellGroups = new Dictionary<Material, List<CombineInstance>>();
            interiorGroups = new Dictionary<Material, List<CombineInstance>>();
            if (root == null)
                return;

            var rootWorldToLocal = root.worldToLocalMatrix;
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);

            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null)
                    continue;

                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null)
                    continue;

                var materials = renderer.sharedMaterials;
                if (materials == null || materials.Length == 0)
                    continue;

                var subMeshCount = Mathf.Min(mesh.subMeshCount, materials.Length);
                if (subMeshCount <= 0)
                    continue;

                var target = isInteriorNode(renderer.transform) ? interiorGroups : shellGroups;
                var localToRoot = rootWorldToLocal * renderer.transform.localToWorldMatrix;
                for (var subMeshIndex = 0; subMeshIndex < subMeshCount; subMeshIndex++)
                {
                    var material = materials[subMeshIndex];
                    if (material == null)
                        continue;

                    AddInstance(target, material, mesh, subMeshIndex, localToRoot);
                }
            }
        }

        private static void AddInstance(
            Dictionary<Material, List<CombineInstance>> groups,
            Material material, Mesh mesh, int subMeshIndex, Matrix4x4 localToRoot)
        {
            if (!groups.TryGetValue(material, out var combineList))
            {
                combineList = new List<CombineInstance>();
                groups[material] = combineList;
            }

            combineList.Add(new CombineInstance
            {
                mesh = mesh,
                subMeshIndex = subMeshIndex,
                transform = localToRoot
            });
        }

        private static void DestroyAllChildren(Transform root)
        {
            if (root == null)
                return;

            for (var i = root.childCount - 1; i >= 0; i--)
            {
                var child = root.GetChild(i);
                if (child == null)
                    continue;

                Object.DestroyImmediate(child.gameObject);
            }
        }

        private static bool TryComputeLocalRendererBounds(Transform root, out Bounds localBounds)
        {
            localBounds = default;
            if (root == null)
                return false;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
                return false;

            var hasBounds = false;
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null)
                    continue;

                var worldBounds = renderer.bounds;
                var corners = BuildBoundsCorners(worldBounds);
                for (var c = 0; c < corners.Length; c++)
                {
                    var local = root.InverseTransformPoint(corners[c]);
                    if (!hasBounds)
                    {
                        localBounds = new Bounds(local, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        localBounds.Encapsulate(local);
                    }
                }
            }

            return hasBounds;
        }

        private static Vector3[] BuildBoundsCorners(Bounds bounds)
        {
            var min = bounds.min;
            var max = bounds.max;

            return new[]
            {
                new Vector3(min.x, min.y, min.z),
                new Vector3(min.x, min.y, max.z),
                new Vector3(min.x, max.y, min.z),
                new Vector3(min.x, max.y, max.z),
                new Vector3(max.x, min.y, min.z),
                new Vector3(max.x, min.y, max.z),
                new Vector3(max.x, max.y, min.z),
                new Vector3(max.x, max.y, max.z)
            };
        }
    }
}
#endif