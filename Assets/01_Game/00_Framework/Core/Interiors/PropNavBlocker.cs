// Runtime marker for a placed interior prop's NavMesh footprint. A building proxy has every collider stripped
// except the shell/plan blocker, so the proxy baker needs to know which props must leave a bare layer-7 box
// behind. This component carries the prop-local bounds and has no behaviour.

using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>
    ///     Marks a placed interior prop whose ground-storey footprint should also block the NavMesh on the
    ///     building's proxy. The proxy baker reads these from the SOURCE root and emits one bare layer-7
    ///     <see cref="BoxCollider" /> per marker; the marker itself never runs.
    /// </summary>
    public sealed class PropNavBlocker : MonoBehaviour
    {
        [SerializeField] private Vector3 _localCenter;
        [SerializeField] private Vector3 _localSize;

        /// <summary>Renderer-bounds centre in the prop root's local space.</summary>
        public Vector3 LocalCenter => _localCenter;

        /// <summary>Renderer-bounds size in the prop root's local space.</summary>
        public Vector3 LocalSize => _localSize;

#if UNITY_EDITOR
        /// <summary>Editor-only writer for the generator. Runtime treats both values as read-only.</summary>
        public void SetLocalBounds(Vector3 localCenter, Vector3 localSize)
        {
            _localCenter = localCenter;
            _localSize = localSize;
        }
#endif
    }
}
