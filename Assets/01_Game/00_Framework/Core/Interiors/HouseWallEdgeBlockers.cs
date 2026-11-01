// Runtime index for a proxy's single PlanEdges object. The bake stores one BoxCollider per ground-storey wall
// edge on that object and records the edge index / part (' ' whole, 'a'/'b' door sides) of each collider here.
// This replaces the old per-edge PlanEdge_* children, which cost one GameObject per wall while carrying exactly
// one collider each. The arrays are parallel: slot i describes _colliders[i].
//
// A breach disables that edge's collider(s) with collider.enabled = false. Never SetActive the PlanEdges object:
// all edges share it, so deactivating it would remove every blocker in the house.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>Serialized edge index / part lookup for the BoxColliders on one <c>PlanEdges</c> object.</summary>
    [DisallowMultipleComponent]
    public sealed class HouseWallEdgeBlockers : MonoBehaviour
    {
        [SerializeField] private BoxCollider[] _colliders;
        [SerializeField] private int[] _edgeIndices;
        [SerializeField] private byte[] _parts;

        /// <summary>Number of colliders (and parallel entries) stored on this object.</summary>
        public int Count => _colliders?.Length ?? 0;

        /// <summary>The collider stored at <paramref name="colliderIndex" />, or null when out of range.</summary>
        public BoxCollider GetCollider(int colliderIndex) =>
            _colliders != null && colliderIndex >= 0 && colliderIndex < _colliders.Length
                ? _colliders[colliderIndex]
                : null;

        /// <summary>
        ///     Appends every collider for <paramref name="edgeIndex" /> to <paramref name="results" /> in stored
        ///     order and returns how many were appended. A door edge returns both its 'a' and 'b' side colliders.
        ///     Allocates nothing apart from the caller's list.
        /// </summary>
        public int GetColliders(int edgeIndex, List<BoxCollider> results)
        {
            if (results == null || _colliders == null || _edgeIndices == null) return 0;

            var added = 0;
            var count = Mathf.Min(_colliders.Length, _edgeIndices.Length);
            for (var i = 0; i < count; i++)
            {
                if (_edgeIndices[i] != edgeIndex || _colliders[i] == null) continue;
                results.Add(_colliders[i]);
                added++;
            }

            return added;
        }

        /// <summary>Reads the edge index and part stored for one collider slot.</summary>
        public bool TryGetPart(int colliderIndex, out int edgeIndex, out char part) =>
            HouseWallEdgeIndexLookup.TryGetPart(_edgeIndices, _parts, colliderIndex, out edgeIndex, out part);

        /// <summary>
        ///     Finds the slot of <paramref name="candidate" /> on this object and returns its edge index and part.
        ///     The shot gate uses this to ask "is the blocker I hit a Window edge on its own plan?". A linear scan
        ///     over the house's ground-storey edges, run only for a layer-7 blocker hit.
        /// </summary>
        public bool TryGetEdge(Collider candidate, out int edgeIndex, out char part)
        {
            edgeIndex = -1;
            part = HouseWallEdges.WholeEdgePart;
            if (candidate == null || _colliders == null) return false;

            var count = Mathf.Min(_colliders.Length, _edgeIndices != null ? _edgeIndices.Length : 0);
            for (var i = 0; i < count; i++)
            {
                if (_colliders[i] != candidate) continue;
                return TryGetPart(i, out edgeIndex, out part);
            }

            return false;
        }

#if UNITY_EDITOR
        /// <summary>Bake-time writer. The proxy prefab is saved immediately after this is called.</summary>
        public void SetBlockers(BoxCollider[] colliders, int[] edgeIndices, byte[] parts)
        {
            _colliders = colliders;
            _edgeIndices = edgeIndices;
            _parts = parts;
        }
#endif
    }
}
