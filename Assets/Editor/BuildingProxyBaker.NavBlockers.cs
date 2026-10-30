// Static NavMesh furniture blockers for building proxies.
//
// WHY THESE EXIST. Units move by NavMeshAgent, so the walkable area has to exclude furniture. A tile bake
// collects ONLY layer-7 colliders (StreamingNavMeshTileService.NavMeshBlockerLayer) and prefers a MeshFilter
// mesh over the collider. A placed building is a proxy with every collider stripped except the plan shell
// blocker, so without a bare layer-7 box per large ground-storey prop the tile bakes straight through the
// furniture. The rented chunk's own prop colliders stay OFF layer 7 (the c46b pass guarantees that), so this
// is the only static furniture source the bake sees.
//
// DIFF NOTES: THESE COLLIDERS ARE PHYSICAL AND ALWAYS PRESENT.
// They are not a bake-only artefact. Every consumer that raycasts the default/all layers sees them:
//   - Projectile, CombatEncounterManager.CombatMath, TargetingSystem, UnitCombat, SquadAutoEngage;
//   - SelectionManager, DoorInteractor, ContainerInteractor, ItemPickupInteractor;
//   - BuildGhostPreview, EasyBuildCursorPlacementBinder.
// They sit exactly on the real props' bounds. With the interior SHOWN, the prop's own Default-layer box (the
// c46b pass) already blocks the same space, so the proxy box is redundant but harmless. With the interior
// HIDDEN, a shot or a line of sight through a window can stop on a real prop that is no longer drawn. That is
// the accepted trade-off for static furniture exclusion: better an invisible hit than a unit walking through
// a wardrobe.
//
// SCALE LIVES IN THE BOX, NOT THE TRANSFORM. The bake thickens a BoxCollider in collider-LOCAL units before
// applying lossyScale, so the emitted child must stay at localScale 1 and carry the prop's scale in box.size.
// A scaled child would be thickened before that scale and could end up thinner than intended.

#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.Editor
{
    internal static partial class BuildingProxyBaker
    {
        private const string NavBlockersContainerName = "NavBlockers";
        private const string NavBlockerChildPrefix = "NavBlocker_";

        /// <summary>
        ///     Mirrors every <see cref="PropNavBlocker" /> under the source root onto the proxy as one bare
        ///     layer-7 BoxCollider child, in source hierarchy order. Returns how many were emitted.
        /// </summary>
        private static int EmitNavBlockers(Transform sourceRoot, Transform proxyRoot)
        {
            var markers = new List<PropNavBlocker>(8);
            CollectNavBlockers(sourceRoot, markers);

            if (markers.Count > 0)
            {
                var container = new GameObject(NavBlockersContainerName);
                container.transform.SetParent(proxyRoot, false);
                for (var i = 0; i < markers.Count; i++)
                    CreateNavBlocker(container.transform, markers[i], sourceRoot, i);
            }

            Debug.Log("[BuildingProxyBaker] navBlockers=" + markers.Count
                      + " proxy=" + proxyRoot.name);
            return markers.Count;
        }

        /// <summary>Depth-first walk, so NavBlocker_i follows the hierarchy rather than component order.</summary>
        private static void CollectNavBlockers(Transform node, List<PropNavBlocker> markers)
        {
            var marker = node.GetComponent<PropNavBlocker>();
            if (marker != null)
                markers.Add(marker);

            for (var i = 0; i < node.childCount; i++)
                CollectNavBlockers(node.GetChild(i), markers);
        }

        private static void CreateNavBlocker(
            Transform container, PropNavBlocker marker, Transform sourceRoot, int index)
        {
            var boxObject = new GameObject(NavBlockerChildPrefix + index);
            var boxTransform = boxObject.transform;
            boxTransform.SetParent(container, false);

            var source = marker.transform;
            boxTransform.localPosition =
                sourceRoot.InverseTransformPoint(source.TransformPoint(marker.LocalCenter));
            boxTransform.localRotation = Quaternion.Inverse(sourceRoot.rotation) * source.rotation;
            boxTransform.localScale = Vector3.one;

            boxObject.layer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;
            var box = boxObject.AddComponent<BoxCollider>();
            box.isTrigger = false;
            box.center = Vector3.zero;
            box.size = ScaledSize(sourceRoot, source, marker.LocalSize);
        }

        /// <summary>
        ///     The marker's prop-local size with each axis scaled by the prop's axis length in source-root space.
        ///     This is the same measure as MeasureNavFootprint; the box transform itself stays at scale 1.
        /// </summary>
        private static Vector3 ScaledSize(Transform sourceRoot, Transform source, Vector3 localSize)
        {
            var axisX = sourceRoot.InverseTransformVector(source.TransformVector(Vector3.right));
            var axisY = sourceRoot.InverseTransformVector(source.TransformVector(Vector3.up));
            var axisZ = sourceRoot.InverseTransformVector(source.TransformVector(Vector3.forward));
            return new Vector3(
                localSize.x * axisX.magnitude,
                localSize.y * axisY.magnitude,
                localSize.z * axisZ.magnitude);
        }
    }
}
#endif
