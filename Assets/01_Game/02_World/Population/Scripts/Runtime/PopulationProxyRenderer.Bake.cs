using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Bake half of <see cref="PopulationProxyRenderer" />: one posed mesh per body (split into at most two
    ///     submesh parts), one instancing-enabled material copy per part, and the ownership rules for those
    ///     objects. Every copy is checked for instancing support at bake time; an unsupported body is skipped
    ///     for T1 and logged once, never retried per frame.
    /// </summary>
    public sealed partial class PopulationProxyRenderer
    {
        private readonly List<int>[] _triangles = { new(), new() };

        private ProxyBody BuildBody(GameObject prefab)
        {
            if (prefab == null) return null;
            var instance = Instantiate(prefab);
            instance.hideFlags = HideFlags.HideAndDontSave;
            instance.transform.SetPositionAndRotation(new Vector3(0f, -1000f, 0f), Quaternion.identity);
            TryPoseIdle(instance);

            var renderer = FindLowestLodRenderer(instance);
            if (renderer == null)
            {
                DestroyRuntimeObject(instance);
                return null;
            }

            var baked = new Mesh();
            renderer.BakeMesh(baked, true);
            var proxy = BuildParts(prefab.name, baked, renderer.sharedMaterials);
            DestroyRuntimeObject(instance);
            return proxy;
        }

        private static void TryPoseIdle(GameObject instance)
        {
            var animator = instance.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.runtimeAnimatorController == null) return;
            animator.Play(0, 0, 0f);
            animator.Update(0f);
            animator.enabled = false;
        }

        private static SkinnedMeshRenderer FindLowestLodRenderer(GameObject instance)
        {
            var group = instance.GetComponentInChildren<LODGroup>(true);
            if (group != null)
            {
                var lods = group.GetLODs();
                for (var lod = lods.Length - 1; lod >= 0; lod--)
                {
                    var renderers = lods[lod].renderers;
                    for (var r = 0; r < renderers.Length; r++)
                        if (renderers[r] is SkinnedMeshRenderer skinned) return skinned;
                }
            }

            return instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
        }

        private ProxyBody BuildParts(string bodyName, Mesh baked, Material[] materials)
        {
            if (materials == null || materials.Length == 0) materials = new[] { (Material)null };
            var split = baked.subMeshCount > 1 && materials.Length > 1;
            var parts = new List<Mesh>(MaxMaterialsPerBody);
            var copies = new List<Material>(MaxMaterialsPerBody);
            string failure = null;
            var ok = split
                ? BuildSplitParts(baked, materials, parts, copies, ref failure)
                : BuildSinglePart(baked, materials, parts, copies, ref failure);
            if (split) DestroyRuntimeObject(baked);
            if (!ok)
            {
                DestroyOwned(parts, copies);
                return new ProxyBody
                {
                    Name = bodyName,
                    Meshes = Array.Empty<Mesh>(),
                    Materials = Array.Empty<Material>(),
                    InstancingSupported = false,
                    InstancingFailure = failure ?? "has a material that cannot be GPU-instanced"
                };
            }

            if (parts.Count == 0)
            {
                DestroyOwned(parts, copies);
                return null;
            }

            return CreateBody(bodyName, parts, copies);
        }

        private static ProxyBody CreateBody(string bodyName, List<Mesh> parts, List<Material> copies)
        {
            var meshes = parts.ToArray();
            var materials = copies.ToArray();
            var localBounds = meshes[0].bounds;
            for (var i = 1; i < meshes.Length; i++) localBounds.Encapsulate(meshes[i].bounds);
            return new ProxyBody
            {
                Name = bodyName,
                Meshes = meshes,
                Materials = materials,
                LocalBounds = localBounds,
                InstancingSupported = true
            };
        }

        private static bool BuildSinglePart(Mesh baked, Material[] materials, List<Mesh> parts,
            List<Material> copies, ref string failure)
        {
            parts.Add(baked);
            return TryAddInstancedCopy(materials[0], copies, ref failure);
        }

        /// <summary>Instanced copy so the shared crowd material never has its instancing flag mutated in place.</summary>
        private static bool TryAddInstancedCopy(Material source, List<Material> copies, ref string failure)
        {
            if (source == null || source.shader == null)
            {
                failure = "has a material with no shader";
                return false;
            }

            var copy = new Material(source);
            copy.enableInstancing = true;
            if (!copy.enableInstancing)
            {
                failure = $"shader '{source.shader.name}' does not support GPU instancing";
                DestroyRuntimeObject(copy);
                return false;
            }

            copies.Add(copy);
            return true;
        }

        private bool BuildSplitParts(Mesh baked, Material[] materials, List<Mesh> parts, List<Material> copies,
            ref string failure)
        {
            var maxPart = Math.Min(MaxMaterialsPerBody, materials.Length);
            for (var part = 0; part < maxPart; part++)
            {
                _triangles[part].Clear();
                for (var subMesh = 0; subMesh < baked.subMeshCount; subMesh++)
                {
                    var target = Math.Min(subMesh, maxPart - 1);
                    if (target != part) continue;
                    _triangles[part].AddRange(baked.GetTriangles(subMesh));
                }

                if (_triangles[part].Count == 0) continue;
                if (!TryAddInstancedCopy(materials[part], copies, ref failure)) return false;
                var mesh = new Mesh();
                CopyVertexAttributes(baked, mesh);
                mesh.subMeshCount = 1;
                mesh.SetTriangles(_triangles[part], 0, true);
                mesh.RecalculateBounds();
                parts.Add(mesh);
            }

            return true;
        }

        private static void CopyVertexAttributes(Mesh source, Mesh target)
        {
            target.vertices = source.vertices;
            target.normals = source.normals;
            target.uv = source.uv;
            if (source.tangents.Length > 0) target.tangents = source.tangents;
            if (source.colors.Length > 0) target.colors = source.colors;
            target.RecalculateBounds();
        }

        private void NoteInstancingFailure(ProxyBody body)
        {
            if (body == null || body.InstancingSupported) return;
            BodiesWithoutInstancing++;
            Debug.LogWarning($"[PopulationProxyRenderer] body '{body.Name}' {body.InstancingFailure}; " +
                             "skipping it for T1.", this);
        }

        private static void DestroyOwned(List<Mesh> meshes, List<Material> materials)
        {
            for (var i = 0; i < meshes.Count; i++) DestroyRuntimeObject(meshes[i]);
            for (var i = 0; i < materials.Count; i++) DestroyRuntimeObject(materials[i]);
        }

        private static void DestroyRuntimeObject(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
