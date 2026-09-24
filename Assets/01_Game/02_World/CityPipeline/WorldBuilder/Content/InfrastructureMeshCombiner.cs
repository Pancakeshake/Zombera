using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Fuses aligned modular infrastructure visuals into one root-local mesh.</summary>
    internal static class InfrastructureMeshCombiner
    {
        private readonly struct SourceSubMesh
        {
            public readonly CombineInstance Combine;
            public readonly Material Material;
            public readonly MaterialPropertyBlock Properties;

            public SourceSubMesh(
                CombineInstance combine,
                Material material,
                MaterialPropertyBlock properties)
            {
                Combine = combine;
                Material = material;
                Properties = properties;
            }
        }

        public static bool FuseIntoRoot(GameObject root, string meshName)
        {
            if (root == null)
                return false;

            var sources = CollectSources(root.transform);
            if (sources.Count == 0)
                return false;

            var mesh = BuildMesh(sources, meshName);
            if (mesh == null)
                return false;

            ApplyCombinedMesh(root, mesh, sources);
            DisableSourceMeshes(root.transform);
            return true;
        }

        private static List<SourceSubMesh> CollectSources(Transform root)
        {
            var sources = new List<SourceSubMesh>(12);
            var rootToWorld = root.worldToLocalMatrix;
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
                AppendRenderer(root, rootToWorld, renderers[i], sources);
            return sources;
        }

        private static void AppendRenderer(
            Transform root,
            Matrix4x4 rootToWorld,
            MeshRenderer renderer,
            List<SourceSubMesh> sources)
        {
            if (renderer == null || renderer.transform == root)
                return;
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                return;

            var mesh = filter.sharedMesh;
            var materials = renderer.sharedMaterials;
            var transform = rootToWorld * filter.transform.localToWorldMatrix;
            for (var subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                var material = subMesh < materials.Length ? materials[subMesh] : renderer.sharedMaterial;
                sources.Add(new SourceSubMesh(
                    new CombineInstance
                    {
                        mesh = mesh,
                        subMeshIndex = subMesh,
                        transform = transform
                    },
                    material,
                    block));
            }
        }

        private static Mesh BuildMesh(IReadOnlyList<SourceSubMesh> sources, string meshName)
        {
            var combines = new CombineInstance[sources.Count];
            var vertexBudget = 0;
            for (var i = 0; i < sources.Count; i++)
            {
                combines[i] = sources[i].Combine;
                vertexBudget += sources[i].Combine.mesh.vertexCount;
            }

            var mesh = new Mesh
            {
                name = meshName,
                indexFormat = vertexBudget > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
            };

            // ONE SUB-MESH PER SOURCE, DECLARED BEFORE COMBINING. <c>CombineMeshes(mergeSubMeshes: false)</c> only
            // emits a sub-mesh for a source it actually has geometry for, so a source whose mesh has zero sub-meshes
            // - or a duplicate that folds away - leaves the result with FEWER sub-meshes than sources. Callers then
            // size the material array from the source count and call SetPropertyBlock(block, index), which runs past
            // the renderer's material slots and makes Unity report "no MeshFilter on <root>" - a message that names
            // the combiner's own root and points nowhere near the real fault. Declaring the slot count up front pins
            // the sub-mesh count to the source count, so the index arithmetic below is always in range.
            mesh.subMeshCount = sources.Count;
            mesh.CombineMeshes(combines, mergeSubMeshes: false, useMatrices: true, hasLightmapData: false);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void ApplyCombinedMesh(
            GameObject root,
            Mesh mesh,
            IReadOnlyList<SourceSubMesh> sources)
        {
            // EXPLICIT NULL TESTS, NOT `??`. Unity's overloaded null compares the native pointer, so a component
            // whose native object is gone answers non-null to the operator and is then handed straight to
            // `filter.sharedMesh = mesh`, which throws from the setter. Unity reports that as "there is no
            // 'MeshFilter' attached to <root>" - naming the OBJECT rather than the component - so it reads as a
            // mesh-combining fault several frames from its cause. Testing and re-adding makes the state explicit.
            var filter = root.GetComponent<MeshFilter>();
            if (filter == null)
                filter = root.AddComponent<MeshFilter>();
            var renderer = root.GetComponent<MeshRenderer>();
            if (renderer == null)
                renderer = root.AddComponent<MeshRenderer>();
            var collider = root.GetComponent<MeshCollider>();
            if (collider == null)
                collider = root.AddComponent<MeshCollider>();

            // AddComponent can return a component that is not usable - on a GameObject whose native object is
            // already gone, or inside a prefab-stage callback that forbids structural changes. Fail loudly with the
            // object named instead of throwing from a property setter several frames from the cause.
            if (filter == null || renderer == null || collider == null)
                throw new System.InvalidOperationException(
                    "combiner_cannot_attach_components: could not attach MeshFilter/MeshRenderer/MeshCollider to '" +
                    root.name + "' (activeInHierarchy=" + root.activeInHierarchy +
                    ", inScene=" + root.scene.IsValid() + ").");

            // Size the renderer from the mesh's ACTUAL sub-mesh count, never from the source count. CombineMeshes
            // rebuilds the mesh and decides the sub-mesh count itself, so a source it has no geometry for leaves
            // fewer slots than sources - and the previous code then indexed SetPropertyBlock past the renderer's
            // material slots. Pairing both loops to `slots` keeps every index in range. This is the defect that
            // failed every bridge build; verified by a full Large-map run reaching BuildEasyRoadsMeshes clean.
            var slots = Mathf.Min(mesh.subMeshCount, sources.Count);
            var materials = new Material[slots];
            for (var i = 0; i < slots; i++)
                materials[i] = sources[i].Material;

            filter.sharedMesh = mesh;
            renderer.sharedMaterials = materials;
            for (var i = 0; i < slots; i++)
                renderer.SetPropertyBlock(sources[i].Properties, i);
            collider.sharedMesh = mesh;
            collider.convex = false;
        }

        private static void DisableSourceMeshes(Transform root)
        {
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || renderer.transform == root)
                    continue;
                renderer.enabled = false;
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter != null)
                    filter.sharedMesh = null;
            }
        }
    }
}
