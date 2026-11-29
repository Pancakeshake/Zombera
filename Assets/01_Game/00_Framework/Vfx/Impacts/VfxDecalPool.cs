using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Ring of URP DecalProjectors. The 97th write reuses the oldest projector.</summary>
    public sealed class VfxDecalPool
    {
        private readonly Transform _root;
        private readonly Material _material;
        private readonly DecalProjector[] _projectors;
        private readonly DecalRing _ring;

        public VfxDecalPool(Transform root, Material material, int capacity = DecalRing.DefaultCapacity)
        {
            _root = root;
            _material = material;
            _ring = new DecalRing(capacity);
            _projectors = new DecalProjector[capacity < 1 ? 1 : capacity];

            for (var i = 0; i < _projectors.Length; i++) _projectors[i] = CreateProjector(i);
        }

        public int Capacity => _projectors.Length;

        /// <summary>DecalAtlasRecipe paints the soot stamp in this cell; bullet holes cycle the other 15.</summary>
        public const int ScorchCell = 15;

        public void Write(Vector3 point, Vector3 normal, float size) => Write(point, normal, size, -1);

        public void WriteScorch(Vector3 point, Vector3 normal, float size) => Write(point, normal, size, ScorchCell);

        private void Write(Vector3 point, Vector3 normal, float size, int cell)
        {
            var slot = _ring.Allocate();
            var projector = _projectors[slot];
            if (projector == null || _material == null) return;

            var transform = projector.transform;
            transform.position = point + normal * 0.01f;
            transform.rotation = Quaternion.FromToRotation(Vector3.forward, -normal);
            projector.size = new Vector3(size, size, size * 2f);
            projector.pivot = new Vector3(0f, 0f, size);
            projector.fadeFactor = 1f;
            projector.uvBias = CellBias(cell < 0 ? slot % ScorchCell : cell);
            projector.gameObject.SetActive(true);
        }

        public void Clear()
        {
            _ring.Clear();
            for (var i = 0; i < _projectors.Length; i++)
            {
                if (_projectors[i] != null) _projectors[i].gameObject.SetActive(false);
            }
        }

        private DecalProjector CreateProjector(int index)
        {
            if (_material == null) return null;

            var gameObject = new GameObject("VfxDecal_" + index);
            gameObject.transform.SetParent(_root, false);
            var projector = gameObject.AddComponent<DecalProjector>();
            projector.material = _material;
            projector.size = new Vector3(0.25f, 0.25f, 0.5f);
            projector.fadeFactor = 1f;
            // The material is a 4x4 atlas (DecalAtlasRecipe), so each slot shows one cell.
            projector.uvScale = new Vector2(0.25f, 0.25f);
            projector.uvBias = CellBias(index % ScorchCell);
            gameObject.SetActive(false);
            return projector;
        }

        private static Vector2 CellBias(int cell) => new(cell % 4 * 0.25f, cell / 4 % 4 * 0.25f);
    }
}
