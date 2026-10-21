using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     In-memory per-site/folder/material mesh builder for hub combine mode.
    ///     Appends strip geometry without creating temporary strip GameObjects.
    /// </summary>
    /// <remarks>
    ///     ONE OUTPUT MESH PER (CITY, LAYER, MATERIAL). The city is part of the key so a layer can be
    ///     finalised per city and a later trim pass can delete a distant city's meshes as units. A
    ///     default <see cref="ProceduralSiteKey" /> means "no city" and keeps the old world-wide grouping
    ///     for the callers that have no block to take an identity from - asphalt strips and junction
    ///     fills, whose identity lives on the road polyline rather than on a city block.
    /// </remarks>
    public sealed class ProceduralLayerMeshAccumulator
    {
        private readonly Dictionary<LayerKey, LayerBuffers> _layers = new(32);
        private readonly Dictionary<string, Transform> _siteFolders = new(8);

        public int LayerCount => _layers.Count;
        public int TotalVertexCount { get; private set; }
        public int StripAppendCount { get; private set; }

        public void Append(
            string folderName,
            Material material,
            IReadOnlyList<Vector3> vertices,
            IReadOnlyList<Vector2> uvs,
            IReadOnlyList<int> triangles,
            IReadOnlyList<Vector3> uvs1 = null,
            ProceduralSiteKey siteKey = default)
        {
            if (string.IsNullOrEmpty(folderName) || material == null ||
                vertices == null || uvs == null || triangles == null ||
                vertices.Count < 3 || triangles.Count < 3)
                return;

            if (!TryValidateVertices(vertices))
                return;

            var key = new LayerKey(folderName, material, siteKey);
            if (!_layers.TryGetValue(key, out var buffers))
            {
                buffers = new LayerBuffers(vertices.Count, triangles.Count);
                _layers[key] = buffers;
            }

            var baseIndex = buffers.Vertices.Count;
            for (var i = 0; i < vertices.Count; i++)
            {
                buffers.Vertices.Add(vertices[i]);
                buffers.Uvs.Add(i < uvs.Count ? uvs[i] : default);

                // Always one TEXCOORD1 entry per vertex. Mesh.SetUVs rejects a channel whose length
                // does not match the vertex count, and a layer can mix meshes that carry the
                // across-road channel (asphalt) with ones that do not (kerbs, sidewalks).
                var uv1 = uvs1 != null && i < uvs1.Count ? uvs1[i] : default;
                buffers.Uvs1.Add(uv1);
                if (uv1 != default)
                    buffers.HasUvs1 = true;
            }

            for (var i = 0; i < triangles.Count; i++)
                buffers.Triangles.Add(baseIndex + triangles[i]);

            TotalVertexCount += vertices.Count;
            StripAppendCount++;
        }

        /// <summary>Appends a strip to the city-less (world-wide) layer for its folder and material.</summary>
        public void AppendMesh(string folderName, Material material, Mesh mesh) =>
            AppendMesh(folderName, material, mesh, default);

        /// <summary>Appends a strip to <paramref name="siteKey" />'s layer for its folder and material.</summary>
        public void AppendMesh(string folderName, Material material, Mesh mesh, ProceduralSiteKey siteKey)
        {
            if (mesh == null)
                return;

            var vertices = new List<Vector3>(mesh.vertexCount);
            var uvs = new List<Vector2>(mesh.vertexCount);
            var uvs1 = new List<Vector3>(mesh.vertexCount);
            var triangles = new List<int>(mesh.triangles.Length);
            mesh.GetVertices(vertices);
            mesh.GetUVs(0, uvs);
            mesh.GetUVs(1, uvs1); // stays empty for meshes that never carried TEXCOORD1
            mesh.GetTriangles(triangles, 0);
            Append(folderName, material, vertices, uvs, triangles, uvs1, siteKey);
            DestroyMesh(mesh);
        }

        public int FinalizeAll(Transform networkRoot)
        {
            if (networkRoot == null || _layers.Count == 0)
                return 0;

            var combined = 0;
            foreach (var pair in _layers)
            {
                var buffers = pair.Value;
                if (buffers.Vertices.Count < 3 || buffers.Triangles.Count < 3)
                    continue;

                if (BuildCombinedObject(networkRoot, pair.Key, buffers))
                    combined++;
            }

            _layers.Clear();
            _siteFolders.Clear();
            return combined;
        }

        /// <summary>
        ///     Materialises one layer buffer. The mesh keeps the vertices exactly as they were appended -
        ///     world space, unmodified - and only the PARENT chain differs: a city-scoped layer hangs off
        ///     <c>&lt;folder&gt;/&lt;city&gt;</c> instead of the layer folder itself. Every folder in that
        ///     chain is created with <c>SetParent(parent, false)</c>, so no node adds a transform offset.
        /// </summary>
        private bool BuildCombinedObject(Transform networkRoot, in LayerKey key, LayerBuffers buffers)
        {
            var parent = ResolveSiteFolder(networkRoot, key);
            if (parent == null)
                return false;

            var mesh = new Mesh
            {
                name = key.FolderName + "_Combined",
                indexFormat = IndexFormat.UInt32
            };
            mesh.SetVertices(buffers.Vertices);
            mesh.SetUVs(0, buffers.Uvs);
            // Only asphalt-class layers asked for the across-road channel; leaving it off the
            // others keeps sidewalk and kerb vertex buffers the size they were.
            if (buffers.HasUvs1 && buffers.Uvs1.Count == buffers.Vertices.Count)
                mesh.SetUVs(1, buffers.Uvs1);
            mesh.SetTriangles(buffers.Triangles, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (!IsFiniteBounds(mesh.bounds))
            {
                DestroyMesh(mesh);
                return false;
            }

            var go = new GameObject("Combined_" + key.Material.name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = mesh;
            mr.sharedMaterial = key.Material;
            return true;
        }

        /// <summary>
        ///     The transform the combined object hangs off: the layer folder itself for a city-less key,
        ///     or that folder's per-city child. Site folders are cached by name, so appending for forty
        ///     cities costs forty folder lookups across the whole build rather than one per strip.
        /// </summary>
        private Transform ResolveSiteFolder(Transform networkRoot, in LayerKey key)
        {
            var folder = EnsureChildFolder(networkRoot, key.FolderName);
            if (!key.SiteKey.IsResolved)
                return folder;

            var siteId = key.SiteKey.SiteId;
            if (_siteFolders.TryGetValue(siteId, out var cached) && cached != null)
                return cached;

            cached = EnsureChildFolder(folder, siteId);
            _siteFolders[siteId] = cached;
            return cached;
        }

        private static bool TryValidateVertices(IReadOnlyList<Vector3> vertices)
        {
            for (var i = 0; i < vertices.Count; i++)
            {
                var v = vertices[i];
                if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
                    float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z))
                    return false;
            }

            return true;
        }

        private static bool IsFiniteBounds(Bounds bounds) =>
            !(float.IsNaN(bounds.center.x) || float.IsNaN(bounds.center.y) || float.IsNaN(bounds.center.z) ||
              float.IsInfinity(bounds.center.x) || float.IsInfinity(bounds.center.y) ||
              float.IsInfinity(bounds.center.z) ||
              float.IsNaN(bounds.extents.x) || float.IsNaN(bounds.extents.y) || float.IsNaN(bounds.extents.z) ||
              float.IsInfinity(bounds.extents.x) || float.IsInfinity(bounds.extents.y) ||
              float.IsInfinity(bounds.extents.z) ||
              bounds.extents.x < 0f || bounds.extents.y < 0f || bounds.extents.z < 0f);

        private static Transform EnsureChildFolder(Transform parent, string folderName)
        {
            var existing = parent.Find(folderName);
            if (existing != null)
                return existing;

            var folder = new GameObject(folderName);
            folder.transform.SetParent(parent, false);
            return folder.transform;
        }

        private static void DestroyMesh(Mesh mesh)
        {
            if (mesh == null)
                return;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Object.DestroyImmediate(mesh);
                return;
            }
#endif
            Object.Destroy(mesh);
        }

        private readonly struct LayerKey
        {
            public readonly string FolderName;
            public readonly Material Material;
            public readonly ProceduralSiteKey SiteKey;

            public LayerKey(string folderName, Material material, ProceduralSiteKey siteKey)
            {
                FolderName = folderName;
                Material = material;
                SiteKey = siteKey;
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = (FolderName != null ? FolderName.GetHashCode() : 0) * 397 ^
                               (Material != null ? Material.GetHashCode() : 0);
                    return hash * 397 ^ (SiteKey.SiteId != null ? SiteKey.SiteId.GetHashCode() : 0);
                }
            }

            public override bool Equals(object obj) =>
                obj is LayerKey other &&
                FolderName == other.FolderName &&
                Material == other.Material &&
                SiteKey.SiteId == other.SiteKey.SiteId;
        }

        private sealed class LayerBuffers
        {
            public readonly List<Vector3> Vertices;
            public readonly List<Vector2> Uvs;
            public readonly List<Vector3> Uvs1;
            public readonly List<int> Triangles;
            public bool HasUvs1;

            public LayerBuffers(int vertexHint, int triangleHint)
            {
                Vertices = new List<Vector3>(Mathf.Max(64, vertexHint));
                Uvs = new List<Vector2>(Mathf.Max(64, vertexHint));
                Uvs1 = new List<Vector3>(Mathf.Max(64, vertexHint));
                Triangles = new List<int>(Mathf.Max(128, triangleHint));
            }
        }
    }
}
