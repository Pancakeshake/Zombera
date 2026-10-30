// StructureNavMeshHost.Carve.cs
// Scope: the two physical mechanisms a piece can own - the carve obstacle and the layer-7 blocker
// colliders. Both are engine state that must be created/destroyed idempotently, because a piece can be
// resumed, upgraded, breached and removed in any order while a rebake is in flight.
//
// THE CARVE IS A CHILD, NOT THE PREFAB ROOT. A player piece prefab may already carry its own colliders and
// scripts; parenting a dedicated box keeps the carve's size/pose under this host's control and means
// "remove the carve" can never delete authored prefab geometry. An obstacle found on the ROOT is adopted
// instead of duplicated - that is the case where a prefab author put one there deliberately.
//
// LAYER 7 IS THE BAKE'S MEMBERSHIP (StreamingNavMeshTileService.NavMeshBlockerLayer): only colliders on
// that layer become NotWalkable bake sources, so a permanent piece sets it and a carve-only piece never
// does.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Zombera.World.Building.Navigation
{
    public sealed partial class StructureNavMeshHost
    {
        private void EnableCarve(PieceLease lease)
        {
            if (lease == null || lease.Root == null) return;

            EnsureCarve(lease);
            if (lease.Carve == null) return;

            lease.Carve.enabled = true;
            if (lease.CarveRoot != null) lease.CarveRoot.SetActive(true);
        }

        private void EnsureCarve(PieceLease lease)
        {
            if (lease.Carve != null) return;

            var root = lease.Root;
            if (root == null) return;

            // Adopt a root obstacle rather than stacking a second one (two carves at one pose is harmless
            // but impossible to tear down cleanly).
            var obstacle = root.GetComponent<NavMeshObstacle>();
            var ownsRoot = false;
            if (obstacle == null)
            {
                var carve = new GameObject(CarveObjectName);
                carve.layer = IgnoreRaycastLayer;
                carve.transform.SetParent(root.transform, false);
                obstacle = carve.AddComponent<NavMeshObstacle>();
                lease.CarveRoot = carve;
                ownsRoot = true;
            }

            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;

            var scale = root.transform.lossyScale;
            var padding = Mathf.Max(0f, _carvePaddingMeters) * 2f;
            obstacle.size = new Vector3(
                Mathf.Max(StructureFootprint.MinimumAxisMeters,
                    lease.Footprint.Size.x / Mathf.Max(0.01f, Mathf.Abs(scale.x)) + padding),
                Mathf.Max(StructureFootprint.MinimumAxisMeters,
                    lease.Footprint.Size.y / Mathf.Max(0.01f, Mathf.Abs(scale.y)) + padding),
                Mathf.Max(StructureFootprint.MinimumAxisMeters,
                    lease.Footprint.Size.z / Mathf.Max(0.01f, Mathf.Abs(scale.z)) + padding));
            obstacle.center = root.transform.InverseTransformPoint(lease.Footprint.Center);
            obstacle.enabled = true;

            lease.Carve = obstacle;
            lease.OwnsCarveRoot = ownsRoot;
        }

        private void DestroyCarve(PieceLease lease)
        {
            if (lease == null) return;

            if (lease.OwnsCarveRoot && lease.CarveRoot != null)
            {
                Destroy(lease.CarveRoot);
            }
            else if (lease.Carve != null)
            {
                // An adopted prefab obstacle stays on the object, it just stops carving.
                lease.Carve.enabled = false;
                lease.Carve.carving = false;
            }

            lease.CarveRoot = null;
            lease.Carve = null;
            lease.OwnsCarveRoot = false;
        }

        /// <summary>
        ///     Turns the piece's solid colliders into bake blockers (layer 7) or back off. Disabling must
        ///     happen BEFORE a breach request or the rebake still collects them.
        /// </summary>
        private void ApplyBlockerColliders(PieceLease lease, bool enable)
        {
            if (lease == null || lease.Root == null) return;

            if (lease.BlockerColliders == null) CollectBlockerColliders(lease);
            if (enable && lease.BlockerColliders.Count == 0 && _addFallbackBlockerCollider)
                AddFallbackBlockerCollider(lease);

            for (var i = 0; i < lease.BlockerColliders.Count; i++)
            {
                var collider = lease.BlockerColliders[i];
                if (collider == null) continue;

                collider.enabled = enable;
                if (!enable) continue;

                collider.gameObject.layer = StreamingNavMeshTileService.NavMeshBlockerLayer;
            }
        }

        /// <summary>
        ///     Returns every collected collider to layer 0 and leaves it enabled: the Site / carve-only shape
        ///     of PLAN 5.7 (a carve does the blocking, the collider is just physics). Harmless before any
        ///     collider was collected.
        /// </summary>
        private void ClearBlockerLayer(PieceLease lease)
        {
            if (lease?.BlockerColliders == null) return;

            for (var i = 0; i < lease.BlockerColliders.Count; i++)
            {
                var collider = lease.BlockerColliders[i];
                if (collider == null) continue;

                collider.enabled = true;
                collider.gameObject.layer = 0;
            }
        }

        private void CollectBlockerColliders(PieceLease lease)
        {
            lease.BlockerColliders = new List<Collider>(4);
            if (lease.Root == null) return;

            var colliders = lease.Root.GetComponentsInChildren<Collider>(true);
            for (var i = 0; i < colliders.Length; i++)
            {
                var collider = colliders[i];
                if (collider == null || collider.isTrigger) continue;
                lease.BlockerColliders.Add(collider);
            }
        }

        private void AddFallbackBlockerCollider(PieceLease lease)
        {
            var root = lease.Root;
            if (root == null) return;

            var scale = root.transform.lossyScale;
            var box = root.GetComponent<BoxCollider>();
            if (box == null) box = root.AddComponent<BoxCollider>();

            box.isTrigger = false;
            box.center = root.transform.InverseTransformPoint(lease.Footprint.Center);
            box.size = new Vector3(
                Mathf.Max(StructureFootprint.MinimumAxisMeters,
                    lease.Footprint.Size.x / Mathf.Max(0.01f, Mathf.Abs(scale.x))),
                Mathf.Max(StructureFootprint.MinimumAxisMeters,
                    lease.Footprint.Size.y / Mathf.Max(0.01f, Mathf.Abs(scale.y))),
                Mathf.Max(StructureFootprint.MinimumAxisMeters,
                    lease.Footprint.Size.z / Mathf.Max(0.01f, Mathf.Abs(scale.z))));
            box.enabled = true;
            box.gameObject.layer = StreamingNavMeshTileService.NavMeshBlockerLayer;

            lease.BlockerColliders.Add(box);
        }
    }
}
