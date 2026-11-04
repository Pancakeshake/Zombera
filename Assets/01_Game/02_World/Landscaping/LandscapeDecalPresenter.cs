// One reused decal mesh (PLAN §8.7): the shared LandscapeDecalBuilder fills reusable buffers, this shell
// copies them into persistent Unity arrays and re-uploads the SAME mesh. Geometry is rebuilt only when the
// brush/op changes, never from Update, and the arrays are allocated once.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class LandscapeDecalPresenter
    {
        private readonly LandscapeDecalBuffers _buffers = new();
        private readonly Vector3[] _vertices = new Vector3[LandscapeDecalBuffers.MaxVertices];
        private readonly Color32[] _colors = new Color32[LandscapeDecalBuffers.MaxVertices];
        private readonly int[] _triangles = new int[LandscapeDecalBuffers.MaxTriangles * 3];
        private readonly Mesh _mesh;
        private readonly MeshRenderer _renderer;
        private readonly Material _material;
        private readonly GameObject _root;
        private readonly ITerrainSurfaceSource _surfaces;
        private readonly IProtectionSource[] _protection;

        public LandscapeDecalPresenter(Transform parent, ITerrainSurfaceSource surfaces,
                                       IProtectionSource[] protection)
        {
            _surfaces = surfaces;
            _protection = protection;
            _root = new GameObject("LandscapeDecal");
            _root.transform.SetParent(parent, false);
            _mesh = new Mesh { name = "LandscapeDecalMesh" };
            _mesh.MarkDynamic();
            MeshFilter filter = _root.AddComponent<MeshFilter>();
            filter.sharedMesh = _mesh;
            _renderer = _root.AddComponent<MeshRenderer>();
            _material = CreateMaterial();
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _root.SetActive(false);
        }

        public bool IsVisible => _root != null && _root.activeSelf;

        /// <summary>The job-pip anchor from the last built decal (world metres).</summary>
        public Vector3 Pip => new(_buffers.PipX, _buffers.PipY, _buffers.PipZ);

        public void Show(BrushShape brush, LandscapeOp op)
        {
            if (brush == null || !LandscapeDecalBuilder.BuildInto(brush, op, _surfaces, _protection, _buffers))
            {
                Hide();
                return;
            }

            int count = _buffers.VertexCount;
            for (int i = 0; i < count; i++)
            {
                _vertices[i] = new Vector3(_buffers.Positions[i * 3], _buffers.Positions[i * 3 + 1],
                                           _buffers.Positions[i * 3 + 2]);
                LandscapeDecalColor color = LandscapeDecalPalette.Tint(op, _buffers.Protection[i]);
                float alpha = _buffers.Protection[i] > 0f
                    ? 1f
                    : 0.25f + 0.75f * _buffers.Weights[i];
                _colors[i] = new Color32(color.R, color.G, color.B, (byte)(color.A * alpha));
            }

            Array.Copy(_buffers.Triangles, _triangles, _buffers.TriangleIndexCount);
            _mesh.Clear();
            _mesh.SetVertices(_vertices, 0, count);
            _mesh.SetColors(_colors, 0, count);
            _mesh.SetTriangles(_triangles, 0, _buffers.TriangleIndexCount, 0, false);
            _mesh.RecalculateBounds();
            _root.SetActive(true);
        }

        public void Hide()
        {
            if (_root != null)
            {
                _root.SetActive(false);
            }
        }

        public void Dispose()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
            }

            if (_material != null)
            {
                UnityEngine.Object.Destroy(_material);
            }

            if (_mesh != null)
            {
                UnityEngine.Object.Destroy(_mesh);
            }
        }

        private static Material CreateMaterial()
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Transparent");
            }

            var material = new Material(shader) { name = "LandscapeDecalMaterial" };
            material.mainTexture = Texture2D.whiteTexture;
            material.renderQueue = 3000;
            return material;
        }
    }
}
