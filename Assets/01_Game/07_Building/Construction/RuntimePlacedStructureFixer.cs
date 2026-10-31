#region

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

#endregion

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Ensures runtime-placed build parts are physically solid, carve NavMesh, and flatten terrain under their footprint.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class RuntimePlacedStructureFixer : MonoBehaviour
    {
        [Header("Collision + NavMesh")]
        [SerializeField]
        private bool ensureSolidColliders = true;

        [SerializeField]
        private bool addBoxColliderWhenMissing = true;

        [SerializeField]
        private bool ensureNavMeshObstacle = true;

        [SerializeField] [Min(0f)]
        private float navMeshObstaclePaddingMeters = 0.05f;

        [Header("Terrain Flattening")]
        [SerializeField]
        private bool flattenTerrainOnPlacement = true;

        [SerializeField] [Min(0f)]
        private float terrainFlattenPaddingMeters = 0.15f;

        [SerializeField] [Min(0f)]
        private float terrainFlattenBlendMeters = 0.8f;

        [SerializeField]
        private float terrainFlattenTargetYOffsetMeters = 0.02f;

        [SerializeField] [Min(1f)]
        private float maxFlattenAreaPerAxisMeters = 80f;

        [SerializeField]
        [Tooltip(
            "When off (recommended for streamed batch spawns), height edits use SetHeightsDelayLOD only. " +
            "SyncHeightmap forces an expensive immediate CPU sync — enable only if same-frame physics must match new heights.")]
        private bool syncHeightmapImmediatelyAfterFlatten;

        [Header("Structure Detection")]
        [SerializeField]
        private bool processOnlyLikelyStructures = true;

        [SerializeField] [Min(0f)]
        private float minimumStructureFootprintMeters = 1.0f;

        [SerializeField]
        private string[] structureNameTokens =
        {
            "wall", "foundation", "floor", "roof", "building", "house", "shelter", "door"
        };

        [Header("Debug")]
        [SerializeField]
        private bool verboseLogs;

        private readonly HashSet<int> _processedRootIds = new();

        public void ProcessPlacedStructure(GameObject placedRoot)
        {
            ProcessPlacedStructure(placedRoot, true);
        }

        /// <summary>
        ///     Re-runs placement fixes (terrain flatten, collider/obstacle checks) for a structure
        ///     instance that was pooled and moved to a new location. Bypasses the processed-root cache.
        /// </summary>
        public void ReprocessPlacedStructure(GameObject placedRoot)
        {
            ProcessPlacedStructure(placedRoot, false);
        }

        private void ProcessPlacedStructure(GameObject placedRoot, bool trackAsProcessed)
        {
            if (placedRoot == null) return;

            var rootId = placedRoot.GetInstanceID();
            if (trackAsProcessed && !_processedRootIds.Add(rootId)) return;

            if (!TryComputeWorldBounds(placedRoot, out var worldBounds))
                worldBounds = new Bounds(placedRoot.transform.position, Vector3.one * Mathf.Max(0.2f, minimumStructureFootprintMeters));

            if (processOnlyLikelyStructures && !IsLikelyStructure(placedRoot, worldBounds)) return;

            if (ensureSolidColliders && EnsureSolidCollider(placedRoot, worldBounds))
                _ = TryComputeWorldBounds(placedRoot, out worldBounds);

            if (ensureNavMeshObstacle)
                EnsureNavMeshBlocking(placedRoot, worldBounds);

            if (flattenTerrainOnPlacement)
                FlattenTerrainUnderStructure(placedRoot, worldBounds);

            if (verboseLogs)
                Debug.Log($"[RuntimePlacedStructureFixer] Processed {placedRoot.name} at {placedRoot.transform.position}.",
                    placedRoot);
        }

        private bool IsLikelyStructure(GameObject root, Bounds worldBounds)
        {
            if (root == null) return false;

            if (root.GetComponentInChildren<BuildPiece>(true) != null) return true;
            if (root.GetComponentInChildren<StructureHealth>(true) != null) return true;

            var footprint = Mathf.Max(worldBounds.size.x, worldBounds.size.z);
            if (footprint >= Mathf.Max(0.1f, minimumStructureFootprintMeters) && worldBounds.size.y >= 0.9f)
                return true;

            var lowerName = root.name.ToLowerInvariant();
            if (structureNameTokens != null)
                for (var i = 0; i < structureNameTokens.Length; i++)
                {
                    var token = structureNameTokens[i];
                    if (string.IsNullOrWhiteSpace(token)) continue;
                    if (lowerName.Contains(token.Trim().ToLowerInvariant())) return true;
                }

            return false;
        }
    }
}
