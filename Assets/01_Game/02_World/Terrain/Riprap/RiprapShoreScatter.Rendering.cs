using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.World.Riprap
{
    /// <summary>
    /// Instanced drawing for <see cref="RiprapShoreScatter"/>.
    ///
    /// Instances live in one flat CPU list. When a tile is added or removed the
    /// list is re-bucketed by library entry; the draw call itself is re-issued
    /// every frame because <c>Graphics.RenderMeshInstanced</c> is immediate mode.
    /// Re-bucketing is O(instances) and only happens on tile changes - never per
    /// frame - and the per-batch Matrix4x4[] / Vector4[] arrays are reused and only
    /// grown, so a steady-state shoreline performs no per-frame allocation.
    /// </summary>
    public sealed partial class RiprapShoreScatter
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("Rendering")]
        [Tooltip("Tint each rock slightly via the instanced property block. Shape and " +
                 "material variety carry most of the variation; this softens what remains.")]
        [SerializeField] private bool _perInstanceTint = true;
        [SerializeField] private ShadowCastingMode _shadowCasting = ShadowCastingMode.On;
        [SerializeField] private bool _receiveShadows = true;

        private Batch[] _batches = System.Array.Empty<Batch>();
        private MaterialPropertyBlock _propertyBlock;
        private bool _instancesDirty = true;

        /// <summary>Draw calls issued on the last frame, for verification.</summary>
        public int BatchCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _batches.Length; i++)
                {
                    if (_batches[i] != null && _batches[i].Count > 0)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        private sealed class Batch
        {
            public Mesh Mesh;
            public Material Material;
            public Matrix4x4[] Matrices;
            public Vector4[] Tints;
            public int Count;
            public int Cursor;
            public Bounds Bounds;
        }

        private void MarkInstancesDirty()
        {
            _instancesDirty = true;
        }

        private void LateUpdate()
        {
            if (_instancesDirty)
            {
                RebuildBatches();
            }
            DrawBatches();
        }

        private void RebuildBatches()
        {
            _instancesDirty = false;

            if (_batches.Length != _library.Count)
            {
                _batches = new Batch[_library.Count];
            }
            for (int i = 0; i < _batches.Length; i++)
            {
                if (_batches[i] == null)
                {
                    _batches[i] = new Batch();
                }
                Batch batch = _batches[i];
                batch.Mesh = _library[i].Mesh;
                batch.Material = _library[i].Material;
                batch.Count = 0;
                batch.Cursor = 0;
            }

            // pass 1: count per batch
            for (int i = 0; i < _instances.Count; i++)
            {
                int li = _instances[i].LibraryIndex;
                if (li >= 0 && li < _batches.Length)
                {
                    _batches[li].Count++;
                }
            }

            // pass 2: grow once, never shrink
            for (int i = 0; i < _batches.Length; i++)
            {
                Batch batch = _batches[i];
                if (batch.Count == 0)
                {
                    continue;
                }
                if (batch.Matrices == null || batch.Matrices.Length < batch.Count)
                {
                    int capacity = Mathf.NextPowerOfTwo(batch.Count);
                    batch.Matrices = new Matrix4x4[capacity];
                    batch.Tints = new Vector4[capacity];
                }
                batch.Bounds = new Bounds(Vector3.zero, Vector3.zero);
            }

            // pass 3: fill
            for (int i = 0; i < _instances.Count; i++)
            {
                RockInstance instance = _instances[i];
                int li = instance.LibraryIndex;
                if (li < 0 || li >= _batches.Length)
                {
                    continue;
                }
                Batch batch = _batches[li];
                if (batch.Count == 0)
                {
                    continue;
                }

                int slot = batch.Cursor++;
                batch.Matrices[slot] = instance.Matrix;
                batch.Tints[slot] = instance.Tint;

                var position = new Vector3(instance.Matrix.m03, instance.Matrix.m13, instance.Matrix.m23);
                float extent = _library[li].MaxDimensionMeters * 1.5f;
                if (slot == 0)
                {
                    batch.Bounds = new Bounds(position, Vector3.one * extent);
                }
                else
                {
                    batch.Bounds.Encapsulate(new Bounds(position, Vector3.one * extent));
                }
            }
        }

        private void DrawBatches()
        {
            if (_batches.Length == 0 || _instances.Count == 0)
            {
                return;
            }
            _propertyBlock ??= new MaterialPropertyBlock();
            int layer = gameObject.layer;

            for (int i = 0; i < _batches.Length; i++)
            {
                Batch batch = _batches[i];
                if (batch == null || batch.Count == 0 || batch.Mesh == null || batch.Material == null)
                {
                    continue;
                }

                if (_perInstanceTint)
                {
                    _propertyBlock.Clear();
                    _propertyBlock.SetVectorArray(BaseColorId, batch.Tints);
                }
                else
                {
                    _propertyBlock = null;
                }

                var renderParams = new RenderParams(batch.Material)
                {
                    worldBounds = batch.Bounds,
                    matProps = _propertyBlock,
                    shadowCastingMode = _shadowCasting,
                    receiveShadows = _receiveShadows,
                    layer = layer
                };
                Graphics.RenderMeshInstanced(renderParams, batch.Mesh, 0, batch.Matrices, batch.Count);
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (_batches.Length == 0)
            {
                return;
            }
            Gizmos.color = new Color(0.9f, 0.5f, 0.2f, 0.35f);
            for (int i = 0; i < _batches.Length; i++)
            {
                Batch batch = _batches[i];
                if (batch != null && batch.Count > 0)
                {
                    Gizmos.DrawWireCube(batch.Bounds.center, batch.Bounds.size);
                }
            }
        }
    }
}
