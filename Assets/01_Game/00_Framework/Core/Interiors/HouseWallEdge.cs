// Runtime tag on a ground-storey chunk wall piece: the plan edge whose proxy blocker box can be disabled when
// this piece is destroyed. Baked by HousePlanBaker; the NavMesh host resolves it with HouseWallEdges.TryDecode.

using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>Marks one chunk wall root with its ground-storey <see cref="HouseWallEdges"/> edge index.</summary>
    public sealed class HouseWallEdge : MonoBehaviour
    {
        [SerializeField] private int _edgeIndex = -1;

        /// <summary>The tagged edge, or -1 when no valid edge was baked.</summary>
        public int EdgeIndex => _edgeIndex;

#if UNITY_EDITOR
        /// <summary>Editor-only writer for the plan baker; runtime treats the value as read-only.</summary>
        public void SetEdgeIndex(int edgeIndex) => _edgeIndex = edgeIndex;

        /// <summary>Alias used by retrofit tools that spell their writer with the Editor prefix.</summary>
        public void EditorSetEdgeIndex(int edgeIndex) => _edgeIndex = edgeIndex;
#endif
    }
}
