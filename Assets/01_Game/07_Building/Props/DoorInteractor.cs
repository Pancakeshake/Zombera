#region

using System.Collections.Generic;
using UnityEngine;

#endregion

// ReSharper disable Unity.PerformanceCriticalCodeInvocation
// ReSharper disable Unity.PerformanceCriticalCodeNullComparison

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Scans periodically for nearby doors (for interaction prompts) and toggles the nearest one on
    ///     <see cref="Interact" />. Drives <see cref="DoorController" /> — the only door implementation on
    ///     generated buildings. Assign a narrow <see cref="doorLayerMask" /> (e.g. a Doors layer) for best
    ///     performance; with none configured the default admits every layer.
    ///     Attach to the player unit alongside ContainerInteractor.
    /// </summary>
    /// <remarks>
    ///     This class used to resolve TWO door types — the custom <see cref="DoorController" /> and the Free
    ///     Wood Door Pack's <c>DoorScript.Door</c> — and hand the third-party one to
    ///     <c>ThirdPartyDoorBridge</c> so it could set a swing direction by reflecting a private field. The
    ///     generator no longer places a third-party door, so the dual lookup, the bridge, and the adapter
    ///     assembly are all gone. One type, one path.
    /// </remarks>
    public sealed class DoorInteractor : MonoBehaviour
    {
        [SerializeField] [Min(0.1f)] private float interactRadius = 2.5f;

        [Tooltip("Prefer a dedicated Doors layer so overlaps skip unrelated colliders.")]
        [SerializeField]
        private LayerMask doorLayerMask = ~0;

        [Tooltip("Seconds between proximity scans. Interact() always scans immediately.")]
        [SerializeField] [Min(0.02f)]
        private float doorScanIntervalSeconds = 0.12f;

        [Tooltip("When enabled, periodically scans for nearby doors for prompt/UI support.")]
        [SerializeField]
        private bool pollNearbyDoorsForPrompt;

        [Tooltip("If the mask is Everything, auto-narrow to Door/Doors layers when they exist.")]
        [SerializeField]
        private bool autoNarrowDoorLayerMask = true;

        private const int MaxDoorLookupCacheEntries = 512;

        // The anchor is the hinge, so a leaf in reach can have its hinge a door's width beyond the overlap radius.
        private const float DoorLeafReachMarginMeters = 1.5f;

        private readonly Collider[] _overlapBuffer = new Collider[24];
        private readonly Dictionary<int, CachedDoorLookup> _doorLookupCache = new(128);
        private DoorController _nearestDoor;

        private float _nextDoorScanTime;
        private float _nextDoorLookupCacheClearAt;

        private struct CachedDoorLookup
        {
            public DoorController door;
            public bool hasDoor;
        }

        // ReSharper disable once UnusedMember.Global
        public bool HasNearbyDoor => _nearestDoor != null;

        private void Awake()
        {
            if (autoNarrowDoorLayerMask && doorLayerMask == ~0)
                TryAutoNarrowDoorLayerMask();

            _nextDoorLookupCacheClearAt = Time.time + 10f;
        }

        private void Update()
        {
            if (!pollNearbyDoorsForPrompt) return;
            if (Time.time < _nextDoorScanTime) return;

            _nextDoorScanTime = Time.time + Mathf.Max(0.02f, doorScanIntervalSeconds);
            _nearestDoor = null;
            FindNearestDoor();
        }

        /// <summary>Toggles the nearest door. Returns true if a door was found.</summary>
        public bool Interact()
        {
            _nearestDoor = null;
            FindNearestDoor();

            if (_nearestDoor == null) return false;

            _nearestDoor.Toggle();
            return true;
        }

        private void FindNearestDoor()
        {
            MaybeClearDoorLookupCache();

            var hitCount = Physics.OverlapSphereNonAlloc(
                transform.position, interactRadius, _overlapBuffer, doorLayerMask,
                QueryTriggerInteraction.Collide);

            var maxDoorDist = interactRadius + DoorLeafReachMarginMeters;
            var maxDoorSqDist = maxDoorDist * maxDoorDist;
            var nearestSqDist = float.MaxValue;
            var selfPos = transform.position;

            for (var i = 0; i < hitCount; i++)
            {
                var col = _overlapBuffer[i];
                if (col == null) continue;

                var door = ResolveDoor(col.transform);
                // ResolveDoor's root fallback includes inactive children, and a door nobody can see or use must not swallow E.
                if (door == null || !door.isActiveAndEnabled) continue;

                var anchorPos = door.transform.position;
                var dx = anchorPos.x - selfPos.x;
                var dz = anchorPos.z - selfPos.z;
                var sqDist = dx * dx + dz * dz;
                // The root fallback can return any door under the same root, however far away.
                if (sqDist > maxDoorSqDist) continue;
                if (sqDist >= nearestSqDist) continue;

                nearestSqDist = sqDist;
                _nearestDoor = door;
            }
        }

        /// <summary>
        ///     Prefer walking up from the hit collider (cheap). Fallback: search under the root, because the
        ///     door leaf sits four levels below the building root while the player's overlap hits the leaf mesh.
        /// </summary>
        private DoorController ResolveDoor(Transform start)
        {
            if (start == null) return null;

            var cacheKey = start.GetInstanceID();
            if (_doorLookupCache.TryGetValue(cacheKey, out var cached))
            {
                if (!cached.hasDoor) return null;
                if (cached.door != null) return cached.door;

                // The door was destroyed (DoorHealth removes the leaf) - re-resolve.
                _doorLookupCache.Remove(cacheKey);
            }

            var t = start;
            for (var depth = 0; depth < 12 && t != null; depth++)
            {
                if (t.TryGetComponent(out DoorController found))
                {
                    CacheDoorLookup(cacheKey, found);
                    return found;
                }

                t = t.parent;
            }

            var root = start.root;
            var inChildren = root != null ? root.GetComponentInChildren<DoorController>(true) : null;
            CacheDoorLookup(cacheKey, inChildren);
            return inChildren;
        }

        private void CacheDoorLookup(int cacheKey, DoorController door)
        {
            if (_doorLookupCache.Count >= MaxDoorLookupCacheEntries)
                _doorLookupCache.Clear();

            _doorLookupCache[cacheKey] = new CachedDoorLookup
            {
                door = door,
                hasDoor = door != null
            };
        }

        private void MaybeClearDoorLookupCache()
        {
            if (_doorLookupCache.Count == 0) return;
            if (Time.time < _nextDoorLookupCacheClearAt) return;

            _doorLookupCache.Clear();
            _nextDoorLookupCacheClearAt = Time.time + 10f;
        }

        private void TryAutoNarrowDoorLayerMask()
        {
            var mask = 0;

            var doorsLayer = LayerMask.NameToLayer("Doors");
            if (doorsLayer >= 0) mask |= 1 << doorsLayer;

            var doorLayer = LayerMask.NameToLayer("Door");
            if (doorLayer >= 0) mask |= 1 << doorLayer;

            if (mask != 0) doorLayerMask = mask;
        }
    }
}
