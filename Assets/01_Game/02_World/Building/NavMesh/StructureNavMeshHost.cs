// StructureNavMeshHost.cs
// Scope: the one scene-visible owner of a placed piece's NavMesh footprint (PLAN 5.7, coordination.md
// "NavMesh COMMITTED 3fd18ba8e"). It translates a piece's lifecycle into exactly one mechanism:
//
//   Site / Building (under construction) -> carve lease (NavMeshObstacle, carveOnlyStationary), no bake
//   Complete, permanent                  -> collider on layer 7 + RequestRegionRebake; carve removed only
//                                            when RegionRebakeCompleted reports Succeeded for that id
//   Complete, small destructible         -> carve only, never a bake (collider stays off layer 7)
//   Broken / removed                     -> collider disabled BEFORE the request, carve removed, request
//                                            cancelled if it was still pending
//   Gates (gate_*)                       -> GateLinkHost owns the carve/link; this host stays out
//
// WHY THE CARVE STAYS UNTIL THE REBAKE SUCCEEDS. Removing it at request time opens a hole for the whole
// 43-158 ms the async update takes (coordination.md:25) - and forever if the request fails. Keeping it
// means the worst case is a still-blocked piece, which is the safe direction for a base wall.
//
// The service is resolved through StreamingNavMeshTileService.ResolveRuntimeAuthority(): World.unity holds
// two services and a bare FindFirstObjectByType would pick the bake-only one.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Building;
using Zombera.NavMeshRegions;

namespace Zombera.World.Building.Navigation
{
    [AddComponentMenu("Zombera/World/Building/Structure NavMesh Host")]
    [DisallowMultipleComponent]
    public sealed partial class StructureNavMeshHost : MonoBehaviour
    {
        private const string CarveObjectName = "StructureNavMeshCarve";
        private const int IgnoreRaycastLayer = 2;

        [Header("References")]
        [Tooltip("Gate ownership. Resolved from the scene when left empty.")]
        [SerializeField]
        private GateLinkHost _gateLinkHost;

        [Header("Rebake retry")]
        [Tooltip("Seconds between sweeps that re-request a refused or failed region rebake.")]
        [SerializeField]
        [Min(0.25f)]
        private float _rebakeRetrySeconds = 5f;

        [Tooltip("Attempts before a piece stops retrying (0 = keep retrying forever). Each attempt keeps the carve.")]
        [SerializeField]
        [Min(0)]
        private int _maxRebakeAttempts = 8;

        [Header("Blockers")]
        [Tooltip("Add a BoxCollider from the footprint when a completed piece has no solid collider of its own.")]
        [SerializeField]
        private bool _addFallbackBlockerCollider = true;

        [Header("Carve")]
        [Tooltip("Extra size on the carve box, in metres per side.")]
        [SerializeField]
        [Min(0f)]
        private float _carvePaddingMeters = 0.05f;

        [Header("Diagnostics")]
        [SerializeField] private bool _logLifecycle;

        /// <summary>
        ///     Raised after a region rebake finishes Succeeded, with the baked region's centre and XZ radius.
        ///     Raids subscribe to re-issue SetDestination for raiders near a breach; the service has no idea
        ///     who cared, so this is the only notification they get.
        /// </summary>
        public static event Action<Vector3, float> RebakeSucceededNear;

        private sealed class PieceLease
        {
            public long StructureId;
            public GameObject Root;
            public BuildCategory Category;
            public StructureFootprint Footprint;
            public bool Permanent;
            public bool IsGate;
            public bool RebakeSettled;
            public bool RetryWanted;
            public int RetryAttempts;
            public float NextRetryAt;
            public int RegionRequestId = -1;
            public GameObject CarveRoot;
            public NavMeshObstacle Carve;
            public bool OwnsCarveRoot;
            public List<Collider> BlockerColliders;
            public List<IStructureGateState> Gates;
            public bool FailureLogged;
        }

        private readonly Dictionary<long, PieceLease> _leases = new();
        private readonly List<IStructureGateState> _gateBuffer = new(2);
        private StreamingNavMeshTileService _service;
        private bool _hasRetries;
        private float _nextRetrySweep;

        private static StructureNavMeshHost _instance;
        private static bool _searched;

        /// <summary>The scene's structure NavMesh owner; null when the scene has none (logged once).</summary>
        public static StructureNavMeshHost Instance
        {
            get
            {
                if (_instance != null) return _instance;
                if (_searched) return null;

                _searched = true;
                _instance = FindFirstObjectByType<StructureNavMeshHost>(FindObjectsInactive.Exclude);
                if (_instance == null)
                    Debug.LogWarning(
                        "[StructureNavMesh] no StructureNavMeshHost in the scene; placed pieces get no carve " +
                        "and no region rebake.");
                return _instance;
            }
        }

        /// <summary>Live leases (diagnostics).</summary>
        public int LeaseCount => _leases.Count;

        /// <summary>Leases still waiting for a rebake or a retry (diagnostics).</summary>
        public int PendingRebakeCount
        {
            get
            {
                var pending = 0;
                foreach (var lease in _leases.Values)
                {
                    if (lease.RegionRequestId >= 0 || lease.RetryWanted) pending++;
                }

                return pending;
            }
        }

        private void OnEnable()
        {
            _instance = this;
            _searched = true;
            ResolveService();
        }

        private void OnDisable()
        {
            if (_instance == this) _instance = null;

            // Release first: it cancels this host's request ids on the service, which needs the subscription
            // (and the service reference) still intact.
            ReleaseAll();

            if (_service != null) _service.RegionRebakeCompleted -= HandleRegionRebakeCompleted;
            _service = null;
        }

        private void Update()
        {
            if (!_hasRetries) return;

            var now = Time.unscaledTime;
            if (now < _nextRetrySweep) return;

            _nextRetrySweep = now + Mathf.Max(0.25f, _rebakeRetrySeconds);
            RetrySweep(now);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            RebakeSucceededNear = null;
            _instance = null;
            _searched = false;
        }

        // ------------------------------------------------------------------ piece lifecycle

        /// <summary>
        ///     A piece that is placed but not finished (Site / Building). Carve only; no bake, because its
        ///     collider set and pose can still change.
        /// </summary>
        public void TrackSite(long structureId, GameObject root, in StructureFootprint footprint)
        {
            if (root == null || structureId == 0L) return;

            var lease = GetOrCreate(structureId, root, footprint);
            lease.Permanent = false;
            lease.IsGate = false;
            lease.Footprint = footprint;
            CancelPendingRebake(lease);
            lease.RebakeSettled = false;
            // A piece resumed/returned to Site is NOT a bake blocker any more: back to layer 0 + carve.
            ClearBlockerLayer(lease);
            EnableCarve(lease);

            if (_logLifecycle) LogPiece(lease, "site");
        }

        /// <summary>
        ///     A walkable piece (B3 Farm rows): no carve, no bake, no blocker layer. It releases whatever
        ///     mechanism the piece had before, so a row re-categorised to Farm cannot leave a stale carve.
        /// </summary>
        public void TrackPassable(long structureId, GameObject root, in StructureFootprint footprint)
        {
            if (root == null || structureId == 0L) return;

            var lease = GetOrCreate(structureId, root, footprint);
            lease.Permanent = false;
            lease.IsGate = false;
            lease.Category = BuildCategory.Farm;
            lease.Footprint = footprint;
            CancelPendingRebake(lease);
            lease.RebakeSettled = false;
            ClearBlockerLayer(lease);
            DestroyCarve(lease);

            if (_logLifecycle) LogPiece(lease, "passable");
        }

        /// <summary>
        ///     A piece reached Complete. Permanent pieces become blockers on layer 7 and ask for a region
        ///     rebake; the small destructible categories stay carve-only; a gate hands over to GateLinkHost.
        /// </summary>
        public void TrackComplete(
            long structureId,
            GameObject root,
            string defId,
            BuildCategory category,
            in StructureFootprint footprint,
            bool opened)
        {
            if (root == null || structureId == 0L) return;

            var lease = GetOrCreate(structureId, root, footprint);
            lease.Category = category;
            lease.Footprint = footprint;

            if (StructureFootprint.IsPassableDef(defId))
            {
                TrackPassable(structureId, root, footprint);
                return;
            }

            if (StructureFootprint.IsGateDef(defId))
            {
                TrackGate(lease, root, opened);
                return;
            }

            if (StructureFootprint.IsCarveOnlyCategory(category))
            {
                lease.Permanent = false;
                CancelPendingRebake(lease);
                lease.RebakeSettled = false;
                ClearBlockerLayer(lease);
                EnableCarve(lease);
                if (_logLifecycle) LogPiece(lease, "complete (carve only)");
                return;
            }

            lease.Permanent = true;
            ApplyBlockerColliders(lease, true);
            RequestRebake(lease);
            if (_logLifecycle) LogPiece(lease, "complete (permanent)");
        }

        /// <summary>
        ///     Breach / break: the piece stops blocking. The collider is disabled BEFORE the request (PLAN 5.7)
        ///     because the rebake collects enabled colliders; the carve comes off so the opening is usable.
        /// </summary>
        public void TrackBroken(long structureId, GameObject root, in StructureFootprint footprint)
        {
            if (root == null || structureId == 0L) return;

            var lease = GetOrCreate(structureId, root, footprint);
            lease.Permanent = false;
            lease.RebakeSettled = false;

            if (lease.IsGate)
            {
                DetachGates(lease);
                DestroyCarve(lease);
                CancelPendingRebake(lease);
                lease.Footprint = footprint;
                return;
            }

            ApplyBlockerColliders(lease, false);
            DestroyCarve(lease);
            CancelPendingRebake(lease);
            lease.Footprint = footprint;
            RequestRebake(lease);

            if (_logLifecycle) LogPiece(lease, "broken");
        }

        /// <summary>Drops a piece: cancels a rebake that has not landed, removes its carve and gate handles.</summary>
        public void Release(long structureId)
        {
            if (structureId == 0L) return;
            if (!_leases.TryGetValue(structureId, out var lease)) return;

            // A permanent piece that was already part of the bake must be removed from it. Disabling the
            // colliders first and asking for a fresh region is the removal half of the breach rule; a piece
            // whose rebake never landed needs nothing beyond the cancel below.
            var needsOpening = lease.Permanent;

            _leases.Remove(structureId);
            CancelPendingRebake(lease);
            DetachGates(lease);
            DestroyCarve(lease);

            if (needsOpening)
            {
                ApplyBlockerColliders(lease, false);
                var service = ResolveService();
                if (service != null)
                    service.RequestRegionRebake(lease.Footprint.WorldBounds, NavMeshRegionReason.Structure);
            }

            _hasRetries = AnyRetryWanted();

            if (_logLifecycle) LogPiece(lease, "released");
        }

        /// <summary>
        ///     Retries every refused/failed request whose piece overlaps <paramref name="tileRect" />. Called by
        ///     the tile stream host on the next TileAppliedForGameplay, which is the safe point the PLAN names
        ///     for a request that was refused (-1, usually "no tile / wrong state yet").
        /// </summary>
        public void RetryPendingForTile(Rect tileRect)
        {
            if (_leases.Count == 0) return;

            var now = Time.unscaledTime;
            foreach (var lease in _leases.Values)
            {
                if (!lease.RetryWanted || lease.RegionRequestId >= 0) continue;

                var bounds = lease.Footprint.WorldBounds;
                if (!tileRect.Overlaps(new Rect(bounds.min.x, bounds.min.z, bounds.size.x, bounds.size.z)))
                    continue;

                lease.NextRetryAt = now;
                RequestRebake(lease);
            }

            _hasRetries = AnyRetryWanted();
        }

        /// <summary>
        ///     True when the piece still wants a region rebake but has none in flight - the filter
        ///     <c>CopyDirtyRegions</c> uses so a cache reload does not request a region twice.
        /// </summary>
        public bool WantsDirtyRegion(long structureId)
        {
            if (!_leases.TryGetValue(structureId, out var lease)) return false;
            if (lease.IsGate || !lease.Permanent || lease.RebakeSettled) return false;
            return lease.RegionRequestId < 0;
        }

        /// <summary>The piece's explicit world box, for <c>CopyDirtyRegions</c>.</summary>
        public bool TryGetBounds(long structureId, out Bounds bounds)
        {
            if (_leases.TryGetValue(structureId, out var lease))
            {
                bounds = lease.Footprint.WorldBounds;
                return true;
            }

            bounds = default;
            return false;
        }

        // ------------------------------------------------------------------ gates

        private void TrackGate(PieceLease lease, GameObject root, bool opened)
        {
            lease.IsGate = true;
            lease.Permanent = false;
            lease.Category = BuildCategory.Structure;
            CancelPendingRebake(lease);
            lease.RebakeSettled = false;
            DestroyCarve(lease);

            var host = ResolveGateHost();
            if (host == null) return;

            _gateBuffer.Clear();
            root.GetComponentsInChildren(true, _gateBuffer);
            if (_gateBuffer.Count == 0)
            {
                if (!lease.FailureLogged)
                {
                    lease.FailureLogged = true;
                    Debug.LogWarning(
                        "[StructureNavMesh] piece '" + root.name + "' is a gate row but carries no " +
                        "IStructureGateState; its opening is left exactly as baked.", root);
                }

                return;
            }

            lease.Gates ??= new List<IStructureGateState>(2);
            for (var i = 0; i < _gateBuffer.Count; i++)
            {
                var gate = _gateBuffer[i];
                if (gate == null) continue;

                host.Track(gate, opened);
                if (!lease.Gates.Contains(gate)) lease.Gates.Add(gate);
            }

            _gateBuffer.Clear();
            if (_logLifecycle) LogPiece(lease, "complete (gate)");
        }

        private void DetachGates(PieceLease lease)
        {
            if (lease.Gates == null || lease.Gates.Count == 0) return;

            var host = ResolveGateHost();
            if (host != null)
            {
                for (var i = 0; i < lease.Gates.Count; i++)
                {
                    if (lease.Gates[i] != null) host.Release(lease.Gates[i]);
                }
            }

            lease.Gates.Clear();
        }

        private GateLinkHost ResolveGateHost()
        {
            if (_gateLinkHost != null) return _gateLinkHost;

            _gateLinkHost = GateLinkHost.Instance;
            return _gateLinkHost;
        }

        // ------------------------------------------------------------------ helpers

        private PieceLease GetOrCreate(long structureId, GameObject root, in StructureFootprint footprint)
        {
            if (_leases.TryGetValue(structureId, out var lease))
            {
                lease.Root = root;
                return lease;
            }

            lease = new PieceLease
            {
                StructureId = structureId,
                Root = root,
                Footprint = footprint,
            };
            _leases.Add(structureId, lease);
            return lease;
        }

        private void ReleaseAll()
        {
            if (_leases.Count == 0) return;

            var buffer = new List<PieceLease>(_leases.Values);
            _leases.Clear();
            for (var i = 0; i < buffer.Count; i++)
            {
                var lease = buffer[i];
                CancelPendingRebake(lease);
                DetachGates(lease);
                DestroyCarve(lease);
            }

            _hasRetries = false;
        }

        private bool AnyRetryWanted()
        {
            foreach (var lease in _leases.Values)
            {
                if (lease.RetryWanted) return true;
            }

            return false;
        }

        private void LogPiece(PieceLease lease, string phase)
        {
            var bounds = lease.Footprint.WorldBounds;
            Debug.Log("[StructureNavMesh] piece#" + lease.StructureId + " " + phase +
                      " category=" + lease.Category + " bounds=" + bounds.center + " size=" + bounds.size,
                lease.Root);
        }
    }
}
