// StructureGateState.cs
// Scope: the real IStructureGateState B3 adds to the gate_small prefab. It is deliberately dumb: the
// authoritative flag plus the opening geometry. GateLinkHost turns that into a carve or a NavMesh link, so
// restore and runtime toggles take the same path and no engine handle is ever serialized.
using UnityEngine;

namespace Zombera.World.Building.Navigation
{
    [AddComponentMenu("Zombera/World/Building/Structure Gate State")]
    [DisallowMultipleComponent]
    public sealed class StructureGateState : MonoBehaviour, IStructureGateState
    {
        [Header("Opening")]
        [Tooltip("Clear opening width in metres; below 1.8 the gate is a small gate (PLAN 5.8).")]
        [SerializeField]
        [Min(0.1f)]
        private float _openingWidthMeters = 1.6f;

        [Tooltip("Clear opening height in metres.")]
        [SerializeField]
        [Min(0.1f)]
        private float _openingHeightMeters = 2.2f;

        [Tooltip("Doorway centre in this transform's local space, at mid height.")]
        [SerializeField]
        private Vector3 _doorwayCenterLocal = new(0f, 1.1f, 0f);

        [Tooltip("Horizontal direction through the doorway, in this transform's local space.")]
        [SerializeField]
        private Vector3 _doorwayOutwardLocal = Vector3.forward;

        [Header("State")]
        [SerializeField]
        private bool _open;

        public bool IsOpen => _open;

        public float OpeningWidthMeters => _openingWidthMeters;

        public float OpeningHeightMeters => _openingHeightMeters;

        public Vector3 DoorwayCenter => transform.TransformPoint(_doorwayCenterLocal);

        public Vector3 DoorwayOutward
        {
            get
            {
                var outward = transform.TransformDirection(_doorwayOutwardLocal);
                outward.y = 0f;
                return outward;
            }
        }

        public void SetOpenImmediate(bool open) => _open = open;

        /// <summary>B3 slot-builder seam: author the opening geometry on the prefab.</summary>
        public void Configure(float widthMeters, float heightMeters, Vector3 centerLocal, Vector3 outwardLocal)
        {
            _openingWidthMeters = Mathf.Max(0.1f, widthMeters);
            _openingHeightMeters = Mathf.Max(0.1f, heightMeters);
            _doorwayCenterLocal = centerLocal;
            _doorwayOutwardLocal = outwardLocal.sqrMagnitude > 0.0001f ? outwardLocal : Vector3.forward;
        }
    }
}
