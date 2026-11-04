// One reused world-space job pip (PLAN §8.7): a small flat quad on the ground at the posted brush centre,
// tinted with the op colour. Same rule as the decal: one mesh created once, moved on post, no per-frame work.
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class LandscapeJobPip
    {
        private const float SizeMeters = 1.6f;
        private const float LiftMeters = 1.4f;

        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly GameObject _root;
        private readonly MeshRenderer _renderer;
        private readonly Vector3[] _vertices = new Vector3[4];
        private readonly int[] _triangles = { 0, 1, 2, 0, 2, 3 };

        public LandscapeJobPip(Transform parent)
        {
            _root = new GameObject("LandscapeJobPip");
            _root.transform.SetParent(parent, false);
            _mesh = new Mesh { name = "LandscapeJobPipMesh" };
            _mesh.MarkDynamic();
            MeshFilter filter = _root.AddComponent<MeshFilter>();
            filter.sharedMesh = _mesh;
            _renderer = _root.AddComponent<MeshRenderer>();
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Transparent");
            }

            _material = new Material(shader) { name = "LandscapeJobPipMaterial" };
            _material.mainTexture = Texture2D.whiteTexture;
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            BuildQuad();
            _root.SetActive(false);
        }

        public void Show(float worldX, float worldY, float worldZ, float yawDegrees, LandscapeOp op)
        {
            LandscapeDecalColor color = LandscapeDecalPalette.ForOp(op);
            _material.color = new Color32(color.R, color.G, color.B, 255);
            _root.transform.position = new Vector3(worldX, worldY + LiftMeters, worldZ);
            _root.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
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
                Object.Destroy(_root);
            }

            if (_material != null)
            {
                Object.Destroy(_material);
            }

            if (_mesh != null)
            {
                Object.Destroy(_mesh);
            }
        }

        private void BuildQuad()
        {
            float half = SizeMeters * 0.5f;
            _vertices[0] = new Vector3(-half, 0f, -half);
            _vertices[1] = new Vector3(-half, 0f, half);
            _vertices[2] = new Vector3(half, 0f, half);
            _vertices[3] = new Vector3(half, 0f, -half);
            _mesh.SetVertices(_vertices);
            _mesh.SetTriangles(_triangles, 0);
            _mesh.RecalculateBounds();
        }
    }
}
