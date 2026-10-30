// GateLinkHost.cs
// Scope: gates only (PLAN 5.8). Closed gate = a carving NavMeshObstacle on the frame; open gate = nothing
// for a wide gate, and one NavMesh off-mesh link for a narrow one. A gate NEVER asks for a region rebake:
// a >= 1.8 m opening survives the bake's erosion (0.5 m per side against a 0.35 m agent radius), so the
// only thing that changes with its state is the obstacle and the link.
//
// THE RECIPE IS COPIED, NOT REFERENCED. HouseDoorRuntime builds the link inside World/Interiors and its
// AddLink code is private; PLAN says to copy the recipe. The endpoint/width/area/cost values come from
// HouseDoorLinkRules itself (Core, shared), so the numbers cannot drift - only the ~20 lines that hold the
// NavMeshLinkInstance handle are duplicated here.
//
// Open/closed is authoritative on the GATE (IStructureGateState). Restore goes through SetOpenImmediate,
// the same seam a runtime toggle uses, so a loaded save rebuilds links/carves from state and never from a
// saved engine handle.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Interiors;

namespace Zombera.World.Building.Navigation
{
    [AddComponentMenu("Zombera/World/Building/Gate Link Host")]
    [DisallowMultipleComponent]
    public sealed class GateLinkHost : MonoBehaviour
    {
        private const string CarveObjectName = "GateNavMeshCarve";
        private const int IgnoreRaycastLayer = 2;

        [Header("Rules")]
        [Tooltip("Opening width below which a gate is 'small' and gets an off-mesh link when open (PLAN 5.8).")]
        [SerializeField]
        [Min(0.5f)]
        private float _smallGateMaxWidthMeters = 1.8f;

        [Tooltip("Carve height used when the gate does not report one.")]
        [SerializeField]
        [Min(0.1f)]
        private float _carveHeightMeters = 2.4f;

        [Tooltip("Carve thickness through the opening. A carve only needs to be solid, not accurate.")]
        [SerializeField]
        [Min(0.05f)]
        private float _carveThicknessMeters = 0.4f;

        [Tooltip("Agent type the gate link is built for. 0 is Unity's default humanoid agent type.")]
        [SerializeField]
        private int _agentTypeId;

        [Header("Diagnostics")]
        [SerializeField] private bool _logGateChanges;

        private sealed class GateLease
        {
            public IStructureGateState Gate;
            public bool Open;
            public bool Large;
            public bool LinkApplied;
            public NavMeshLinkInstance Link;
            public GameObject CarveRoot;
            public NavMeshObstacle Carve;
            public bool LinkSkipLogged;
        }

        private readonly Dictionary<IStructureGateState, GateLease> _leases = new();
        private readonly List<GateLease> _releaseBuffer = new(8);
        private int _activeLinks;

        private static GateLinkHost _instance;
        private static bool _searched;

        /// <summary>The scene's gate link owner; null when the scene has none (logged once).</summary>
        public static GateLinkHost Instance
        {
            get
            {
                if (_instance != null) return _instance;
                if (_searched) return null;

                _searched = true;
                _instance = FindFirstObjectByType<GateLinkHost>(FindObjectsInactive.Exclude);
                if (_instance == null)
                    Debug.LogWarning(
                        "[StructureGate] no GateLinkHost in the scene; gate carves/links are not applied to " +
                        "restored or newly placed gates.");
                return _instance;
            }
        }

        /// <summary>Live off-mesh links this host owns (diagnostics).</summary>
        public int ActiveLinkCount => _activeLinks;

        private void OnEnable()
        {
            _instance = this;
            _searched = true;
        }

        private void OnDisable()
        {
            if (_instance == this) _instance = null;
            ReleaseAll();
        }

        /// <summary>
        ///     Restores a gate from its authoritative saved state: applies <paramref name="authoritativeOpen" />
        ///     through <see cref="IStructureGateState.SetOpenImmediate" />, then builds the carve/link from what
        ///     the gate now reports.
        /// </summary>
        public void Track(IStructureGateState gate, bool authoritativeOpen)
        {
            if (gate == null) return;

            var lease = GetOrCreate(gate);
            gate.SetOpenImmediate(authoritativeOpen);
            Apply(lease);
        }

        /// <summary>Runtime open/close (player interaction). Same path as a restore.</summary>
        public void SetOpen(IStructureGateState gate, bool open)
        {
            if (gate == null) return;

            var lease = GetOrCreate(gate);
            gate.SetOpenImmediate(open);
            Apply(lease);
        }

        /// <summary>Re-applies link/carve from the state already on the gate.</summary>
        public void Sync(IStructureGateState gate)
        {
            if (gate == null) return;
            Apply(GetOrCreate(gate));
        }

        /// <summary>
        ///     Gate-side notification that its own open flag changed (an animation finished, a script flipped
        ///     it). Named alias of <see cref="Sync" /> for the B3 gate prefab's call site.
        /// </summary>
        public void NotifyOpenChanged(IStructureGateState gate) => Sync(gate);

        /// <summary>Drops the (soon to be destroyed) gate's link and carve.</summary>
        public void Release(IStructureGateState gate)
        {
            if (gate == null) return;
            if (!_leases.TryGetValue(gate, out var lease)) return;

            RemoveLink(lease);
            DestroyCarve(lease);
            _leases.Remove(gate);
        }

        /// <summary>Releases every tracked gate; used on disable and on a world-session teardown.</summary>
        public void ReleaseAll()
        {
            if (_leases.Count == 0) return;

            _releaseBuffer.Clear();
            foreach (var lease in _leases.Values) _releaseBuffer.Add(lease);
            _leases.Clear();

            for (var i = 0; i < _releaseBuffer.Count; i++)
            {
                RemoveLink(_releaseBuffer[i]);
                DestroyCarve(_releaseBuffer[i]);
            }

            _releaseBuffer.Clear();
        }

        private GateLease GetOrCreate(IStructureGateState gate)
        {
            if (_leases.TryGetValue(gate, out var existing)) return existing;

            var lease = new GateLease { Gate = gate, Open = gate.IsOpen };
            lease.Large = gate.OpeningWidthMeters >= _smallGateMaxWidthMeters;
            _leases.Add(gate, lease);
            return lease;
        }

        private void Apply(GateLease lease)
        {
            lease.Open = lease.Gate.IsOpen;
            lease.Large = lease.Gate.OpeningWidthMeters >= _smallGateMaxWidthMeters;

            if (lease.Large)
            {
                // Wide opening: the bake left it traversable, so closed is a carve and open is nothing at all.
                RemoveLink(lease);
                SetCarveEnabled(lease, !lease.Open);
            }
            else if (lease.Open)
            {
                // Narrow opening: the bake eroded it shut, so an open gate needs the off-mesh link.
                SetCarveEnabled(lease, false);
                TryAddLink(lease);
            }
            else
            {
                RemoveLink(lease);
                SetCarveEnabled(lease, true);
            }

            if (_logGateChanges)
                Debug.Log("[StructureGate] gate open=" + lease.Open + " large=" + lease.Large +
                          " links=" + _activeLinks + " gate=" + Describe(lease.Gate), this);
        }

        private void SetCarveEnabled(GateLease lease, bool enabled)
        {
            if (!enabled && lease.Carve == null) return;

            EnsureCarve(lease);
            if (lease.Carve != null) lease.Carve.enabled = enabled;

            // An open gate keeps the obstacle object (so re-closing is allocation-free) but deactivates it:
            // an inactive object cannot carve, and a disabled NavMeshObstacle on an active object would keep
            // participating in obstacle bookkeeping for no benefit.
            if (!enabled && lease.CarveRoot != null)
            {
                lease.CarveRoot.SetActive(false);
                return;
            }

            if (lease.CarveRoot != null) lease.CarveRoot.SetActive(true);
        }

        private void EnsureCarve(GateLease lease)
        {
            if (lease.Carve != null) return;

            var gate = lease.Gate;
            var outward = new Vector3(gate.DoorwayOutward.x, 0f, gate.DoorwayOutward.z);
            if (outward.sqrMagnitude <= 0.000001f) outward = Vector3.forward;
            outward.Normalize();

            var root = new GameObject(CarveObjectName);
            root.layer = IgnoreRaycastLayer;

            var gateTransform = gate as Component;
            if (gateTransform != null)
                root.transform.SetParent(gateTransform.transform, true);

            root.transform.SetPositionAndRotation(
                gate.DoorwayCenter, Quaternion.LookRotation(outward, Vector3.up));

            var obstacle = root.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = Vector3.zero;
            obstacle.size = new Vector3(
                Mathf.Max(StructureFootprint.MinimumAxisMeters, gate.OpeningWidthMeters),
                Mathf.Max(0.1f, gate.OpeningHeightMeters > 0.01f ? gate.OpeningHeightMeters : _carveHeightMeters),
                Mathf.Max(0.05f, _carveThicknessMeters));
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;
            obstacle.enabled = false;

            lease.CarveRoot = root;
            lease.Carve = obstacle;
        }

        private void DestroyCarve(GateLease lease)
        {
            if (lease.CarveRoot != null) Destroy(lease.CarveRoot);
            lease.CarveRoot = null;
            lease.Carve = null;
        }

        private void TryAddLink(GateLease lease)
        {
            if (lease.LinkApplied) return;
            if (!TryBuildLinkData(lease, out var data)) return;

            var handle = NavMesh.AddLink(data);
            if (!NavMesh.IsLinkValid(handle))
            {
                LogLinkSkipOnce(lease, "AddLink rejected the doorway");
                return;
            }

            lease.Link = handle;
            lease.LinkApplied = true;
            _activeLinks++;
        }

        /// <summary>The HouseDoorRuntime recipe (World/Interiors/HouseDoorRuntime.Links.cs), same values.</summary>
        private bool TryBuildLinkData(GateLease lease, out NavMeshLinkData data)
        {
            data = default;

            var gate = lease.Gate;
            HouseDoorLinkRules.Endpoints(gate.DoorwayCenter, gate.DoorwayOutward, out var start, out var end);

            var filter = new NavMeshQueryFilter
            {
                agentTypeID = _agentTypeId,
                areaMask = NavMesh.AllAreas,
            };

            var startOnNavMesh = NavMesh.SamplePosition(
                start, out var startHit, HouseDoorLinkRules.SnapRadiusMeters, filter);
            var endOnNavMesh = NavMesh.SamplePosition(
                end, out var endHit, HouseDoorLinkRules.SnapRadiusMeters, filter);

            if (!HouseDoorLinkRules.ShouldLink(true, startOnNavMesh, endOnNavMesh))
            {
                LogLinkSkipOnce(
                    lease, startOnNavMesh ? "no NavMesh past the far side" : "no NavMesh on the near side");
                return false;
            }

            data = new NavMeshLinkData
            {
                startPosition = startHit.position,
                endPosition = endHit.position,
                width = HouseDoorLinkRules.WidthMeters,
                costModifier = HouseDoorLinkRules.NeutralCostModifier,
                bidirectional = true,
                area = HouseDoorLinkRules.WalkableAreaIndex,
                agentTypeID = _agentTypeId,
            };
            return true;
        }

        private void RemoveLink(GateLease lease)
        {
            if (!lease.LinkApplied) return;

            NavMesh.RemoveLink(lease.Link);
            lease.Link = default;
            lease.LinkApplied = false;
            _activeLinks = Mathf.Max(0, _activeLinks - 1);
        }

        private void LogLinkSkipOnce(GateLease lease, string reason)
        {
            if (lease.LinkSkipLogged) return;

            lease.LinkSkipLogged = true;
            Debug.LogWarning(
                "[StructureGate] small-gate link skipped (" + reason + ") gate=" + Describe(lease.Gate) +
                "; the gate stays open on its baked opening only.", this);
        }

        private static string Describe(IStructureGateState gate)
        {
            var component = gate as Component;
            return component != null ? component.name : gate.GetType().Name;
        }
    }
}
