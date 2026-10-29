// One pooled doorway lease: the persistent carving NavMeshObstacle plus a trigger BoxCollider used only for cursor
// hover. The obstacle root sits on layer 7 (NavMeshBlocker, the carve-source layer); the hover trigger child sits on
// layer 2 (Ignore Raycast) so it can never be a NavMesh bake input or a movement-ground hit.

using UnityEngine;
using UnityEngine.AI;
using Zombera.Interiors;

namespace Zombera.World.Interiors
{
    public sealed class HouseDoorObstacle : MonoBehaviour
    {
        private NavMeshObstacle _obstacle;
        private BoxCollider _hover;
        private HouseDoorHoverTarget _target;

        public HouseDoorHoverTarget Target => _target;

        public void Configure(int houseId, int doorIndex, Vector3 doorwayFloor, Quaternion rotation, Vector3 size,
            bool open)
        {
            EnsureParts();
            transform.SetPositionAndRotation(doorwayFloor + Vector3.up * (size.y * 0.5f), rotation);

            _obstacle.size = size;
            _obstacle.enabled = !open;

            // Cover the whole 1.2 m x 2.1 m opening (wider is harmless): a sight ray through any part of the
            // doorway must hit this trigger, otherwise a closed proxy door leaks sight.
            _hover.size = HouseDoorSightRules.TriggerSize(size);
            _hover.center = new Vector3(0f, HouseDoorSightRules.TriggerCenterOffsetY(size), 0f);
            _hover.enabled = true;
            _target.Set(houseId, doorIndex);
        }

        public void SetOpen(bool open)
        {
            if (_obstacle != null) _obstacle.enabled = !open;
        }

        public void SetLeafRenderer(Renderer leafRenderer)
        {
            EnsureParts();
            _target.LeafRenderer = leafRenderer;
        }

        public void Disable()
        {
            if (_obstacle != null) _obstacle.enabled = false;
            if (_hover != null) _hover.enabled = false;
            if (_target != null) _target.Clear();
            gameObject.SetActive(false);
        }

        private void EnsureParts()
        {
            if (_obstacle != null) return;

            gameObject.layer = ResolveLayer("NavMeshBlocker", 7);
            _obstacle = gameObject.GetComponent<NavMeshObstacle>();
            if (_obstacle == null) _obstacle = gameObject.AddComponent<NavMeshObstacle>();
            _obstacle.shape = NavMeshObstacleShape.Box;
            _obstacle.carving = true;
            _obstacle.carveOnlyStationary = true;

            var hover = new GameObject("DoorHoverTrigger");
            hover.layer = ResolveLayer("Ignore Raycast", 2);
            hover.transform.SetParent(transform, false);

            _hover = hover.AddComponent<BoxCollider>();
            _hover.isTrigger = true;
            _target = hover.AddComponent<HouseDoorHoverTarget>();
        }

        private static int ResolveLayer(string layerName, int fallback)
        {
            var layer = LayerMask.NameToLayer(layerName);
            return layer >= 0 ? layer : fallback;
        }
    }
}
