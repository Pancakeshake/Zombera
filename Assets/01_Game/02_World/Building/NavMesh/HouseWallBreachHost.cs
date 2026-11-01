// HouseWallBreachHost.cs
// Scope: the one scene owner that turns "a house wall was destroyed" into a walkable NavMesh hole.
//
// WHAT HAPPENS WITHOUT THIS. A ground-storey chunk wall carries a StructureHealth and a HouseWallEdge tag, and
// the tag names the plan edge whose BoxCollider(s) live on the proxy's "PlanEdges" object
// (HouseWallEdgeBlockers). StructureHealth.Die destroys the wall GameObject and raises Destroyed, but nothing
// disables the plan-edge collider and nothing asks the streaming NavMesh to rebake, so the wall is visually
// gone while the NavMesh still blocks the gap. That is the reported bug.
//
// THE TWO HALVES. On destruction the colliders for that edge are DISABLED (never SetActive: the blocker
// registry deliberately ignores activation, while enabled=false is what removes a blocker) and one region
// rebake is requested over their bounds. The breach is also recorded by stable house key; when the house
// streams back in as a proxy the same edges are re-applied there, batched to ONE rebake per tile.
//
// THE WIRING IS HIDDEN ON PURPOSE. HouseInteriorViewService is the only code that instances a baked chunk, so
// it attaches a HouseWallBreachWatcher to each chunk root (idempotent, one log line). The host itself is
// auto-created once when neither a scene instance nor the save provider made one first. No per-frame scan.
//
// WHAT THIS CANNOT COVER (reported, not hidden). Only the baked storey-chunk prefabs carry HouseWallEdge
// (HousePlanBaker.Chunks.TagWallEdges). The source/full-building prefab's own wall pieces carry
// StructureHealth but no tag, so a wall destroyed in a swapped-in full building cannot be mapped to a plan
// edge here; stage-br/report.md records that as the one residual gameplay gap.
//
// The save half lives in HouseWallBreachHost.Save.cs and the tile/rebake half in HouseWallBreachHost.Rebake.cs
// so this file stays inside the repo's 500-line limit.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.World.Building.Navigation
{
    /// <summary>Records house-wall breaches, disables their plan-edge blockers and rebakes the hole.</summary>
    [AddComponentMenu("Zombera/World/Building/House Wall Breach Host")]
    [DisallowMultipleComponent]
    public sealed partial class HouseWallBreachHost : MonoBehaviour
    {
        /// <summary>A house's breaches cannot legitimately touch more tiles than this; the cap is a bug guard.</summary>
        private const int MaxRebakesPerApply = 64;

        /// <summary>Radius searched for a house when the wall's pivot lands just outside its own footprint.</summary>
        private const float HouseSearchRadiusMeters = 4f;

        private const float MinRebakeSizeMeters = 0.05f;

        private static HouseWallBreachHost _instance;
        private static bool _autoCreateLogged;
        private static bool _notFoundLogged;
        private static bool _staleHashLogged;
        private static bool _rebakeCapLogged;
        private static bool _windowEdgeDroppedLogged;

        private readonly Dictionary<string, HouseWallBreachEntry> _breaches = new(64);
        private readonly List<HouseWallBreachEntry> _decodeBuffer = new(16);
        private readonly List<HouseWallBreachEntry> _encodeBuffer = new(16);
        private readonly List<int> _windowEdges = new(4);

        // Reused by the breach path and the re-apply path; none of this runs per frame.
        private readonly List<BoxCollider> _edgeColliders = new(8);
        private readonly List<Collider> _wallColliders = new(8);
        private readonly List<HouseWallBreachBox> _boxes = new(8);
        private readonly List<HouseWallBreachBox> _edgeBoxes = new(8);
        private readonly List<HouseWallBreachTileBatch> _batches = new(8);
        private readonly HouseHandle[] _nearHouses = new HouseHandle[8];

        private StreamingNavMeshTileService _service;

        /// <summary>The live host, or null before one is created.</summary>
        public static HouseWallBreachHost Instance => _instance;

        /// <summary>Houses with at least one recorded breach (diagnostics and the save provider).</summary>
        public int BreachCount => _breaches.Count;

        /// <summary>
        ///     Idempotent one-time auto-add. Play mode and a live world are required (AGENTS.md §3), so a menu
        ///     scene never gets a NavMesh host; the single log line is the hidden-wiring disclosure.
        /// </summary>
        public static HouseWallBreachHost EnsureInstance()
        {
            if (_instance != null) return _instance;
            return BuildingHostState.CreateHost<HouseWallBreachHost>("[HouseWallBreachHost]", ref _autoCreateLogged);
        }

        // ---------------------------------------------------------------- public API

        /// <summary>
        ///     Stable breach key for a live house: "&lt;plan archetype&gt;@&lt;x&gt;,&lt;z&gt;/&lt;yaw&gt;".
        ///     Matches <see cref="HouseWallBreachRules.HouseKeyFor(string, float, float, float)" /> after rounding.
        /// </summary>
        public static string HouseKeyFor(HouseIdentity identity)
        {
            if (identity == null) return string.Empty;

            var plan = identity.Plan;
            var archetype = plan != null && !string.IsNullOrEmpty(plan.ArchetypeKey)
                ? plan.ArchetypeKey
                : identity.gameObject.name;
            var pose = identity.transform;
            return HouseWallBreachRules.HouseKeyFor(archetype, pose.position.x, pose.position.z,
                pose.eulerAngles.y);
        }

        /// <summary>The recorded edges for a house key, ascending; empty when the house has no breach.</summary>
        public int[] GetBreachedEdges(string houseKey)
        {
            if (string.IsNullOrEmpty(houseKey) || !_breaches.TryGetValue(houseKey, out var entry) ||
                entry.Edges.Count == 0)
                return Array.Empty<int>();

            return entry.Edges.ToArray();
        }

        /// <summary>
        ///     Called by <see cref="HouseWallBreachWatcher" /> when the StructureHealth on a tagged wall raises
        ///     Destroyed. The wall GameObject is still alive here, so its colliders still describe the hole.
        /// </summary>
        public void NotifyWallDestroyed(HouseWallEdge wall)
        {
            if (wall == null || wall.EdgeIndex < 0) return;
            EnsureSubscribed();

            var edgeIndex = wall.EdgeIndex;
            if (!TryResolveHouse(wall.transform.position, out var house))
            {
                LogHouseMissingOnce(wall);
                return;
            }

            var identity = TryGetIdentity(house.Id);
            var key = identity != null ? HouseKeyFor(identity) : HouseKeyFor(house.Instance);
            if (string.IsNullOrEmpty(key)) return;

            var sourceHash = identity != null && identity.Plan != null ? identity.Plan.SourceHash : string.Empty;
            var entry = GetOrCreateEntry(key, sourceHash);
            var recorded = HouseWallBreachRules.TryAddEdge(entry.Edges, edgeIndex);

            var hasBounds = TryCollectEdgeBounds(identity, wall, edgeIndex, out var bounds, out var disabled);
            var requestId = hasBounds ? RequestRebake(bounds) : -1;

            Debug.Log("[HouseWallBreach] breach house=" + key + " edge=" + edgeIndex +
                      " recorded=" + (recorded ? "yes" : "duplicate") +
                      " collidersDisabled=" + disabled +
                      " rebake=" + DescribeRequest(requestId), this);
        }

        // ---------------------------------------------------------------- stream-in re-apply

        private void ApplySavedBreaches(int houseId)
        {
            var identity = TryGetIdentity(houseId);
            if (identity == null) return;

            var key = HouseKeyFor(identity);
            if (string.IsNullOrEmpty(key) || !_breaches.TryGetValue(key, out var entry) || entry.Edges.Count == 0)
                return;

            var currentHash = identity.Plan != null ? identity.Plan.SourceHash : string.Empty;
            if (!HouseWallBreachRules.IsSourceHashCurrent(entry.SourceHash, currentHash))
            {
                _breaches.Remove(key);
                LogStaleHashOnce(key, entry.SourceHash, currentHash);
                return;
            }

            // A loaded payload (or an older record) may still name Window edges. A window is never a breach, so
            // drop them before anything is disabled; a Window edge left here would open the glass to pathing.
            var plan = identity.Plan != null ? identity.Plan.Plan : null;
            var dropped = DropWindowEdges(plan, entry);
            if (dropped > 0) LogWindowEdgesDroppedOnce(key, dropped);
            if (entry.Edges.Count == 0)
            {
                _breaches.Remove(key);
                return;
            }

            var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
            if (blockers == null || blockers.Length == 0)
            {
                // The swapped-in full building has real walls, not plan-edge colliders. Its destroyed wall
                // already requested its own rebake; there is nothing on this root to disable.
                return;
            }

            _boxes.Clear();
            var disabled = 0;
            for (var i = 0; i < entry.Edges.Count; i++)
            {
                var consumed = DisablePlanEdgeColliders(blockers, entry.Edges[i], _boxes);
                disabled += consumed;
            }

            if (_boxes.Count == 0) return;

            var requests = RequestRebakesPerTile();
            Debug.Log("[HouseWallBreach] reapplied house=" + key + " edges=" + entry.Edges.Count +
                      " collidersDisabled=" + disabled + " tiles=" + _boxes.Count +
                      " rebakes=" + requests, this);
        }

        // ---------------------------------------------------------------- bounds and blockers

        /// <summary>
        ///     Disables every enabled collider of the edge and reports the union of the plan-edge AND wall
        ///     bounds. Returns how many colliders were switched off by this call.
        /// </summary>
        private bool TryCollectEdgeBounds(
            HouseIdentity identity, HouseWallEdge wall, int edgeIndex, out Bounds bounds, out int disabled)
        {
            bounds = default;
            disabled = 0;
            var hasBounds = false;

            if (identity != null)
            {
                var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
                _edgeBoxes.Clear();
                disabled = DisablePlanEdgeColliders(blockers, edgeIndex, _edgeBoxes);
                for (var i = 0; i < _edgeBoxes.Count; i++) hasBounds |= EncapsulateBox(_edgeBoxes[i], ref bounds);
                _edgeBoxes.Clear();
            }

            hasBounds |= EncapsulateWallColliders(wall, ref bounds);
            return hasBounds;
        }

        /// <summary>
        ///     Drops the entries whose ground-storey edge decodes to a Window on this plan and returns how many.
        ///     A null plan cannot decode anything: the record is left alone rather than guessed at (there are no
        ///     plan blockers to disable for such a house anyway).
        /// </summary>
        private int DropWindowEdges(HousePlanData plan, HouseWallBreachEntry entry)
        {
            if (plan == null || entry == null || entry.Edges.Count == 0) return 0;

            _windowEdges.Clear();
            for (var i = 0; i < entry.Edges.Count; i++)
            {
                var edge = entry.Edges[i];
                if (!HouseWallEdges.TryDecode(plan, edge, out var vertical, out var line, out var span)) continue;

                var kind = vertical ? plan.GetVEdge(0, line, span) : plan.GetHEdge(0, line, span);
                if (kind == HouseEdgeKind.Window) _windowEdges.Add(edge);
            }

            return HouseWallBreachRules.RemoveEdges(entry.Edges, _windowEdges);
        }

        /// <summary>Disables the plan-edge colliders of one edge, appending their boxes. Returns the disabled count.</summary>
        private int DisablePlanEdgeColliders(
            HouseWallEdgeBlockers[] blockers, int edgeIndex, List<HouseWallBreachBox> boxes)
        {
            if (blockers == null || boxes == null) return 0;

            var disabled = 0;
            _edgeColliders.Clear();
            for (var b = 0; b < blockers.Length; b++)
            {
                if (blockers[b] == null) continue;
                blockers[b].GetColliders(edgeIndex, _edgeColliders);
            }

            for (var i = 0; i < _edgeColliders.Count; i++)
            {
                var collider = _edgeColliders[i];
                if (collider == null) continue;

                boxes.Add(ToBox(collider.bounds));
                if (!collider.enabled) continue;

                // The contract: enabled=false is what removes a blocker; SetActive(false) would be ignored by
                // the activation-independent registry and would remove every edge at once.
                collider.enabled = false;
                disabled++;
            }

            return disabled;
        }

        /// <summary>Appends the wall's own live colliders; they describe the hole the destroyed wall leaves.</summary>
        private bool EncapsulateWallColliders(HouseWallEdge wall, ref Bounds bounds)
        {
            if (wall == null) return false;

            _wallColliders.Clear();
            wall.GetComponentsInChildren(false, _wallColliders);

            var hasBounds = false;
            for (var i = 0; i < _wallColliders.Count; i++)
            {
                var collider = _wallColliders[i];
                if (collider == null || !collider.enabled) continue;
                hasBounds |= Encapsulate(collider.bounds, ref bounds);
            }

            return hasBounds;
        }

        private static HouseWallBreachBox ToBox(Bounds bounds)
        {
            return new HouseWallBreachBox
            {
                MinX = bounds.min.x,
                MinY = bounds.min.y,
                MinZ = bounds.min.z,
                MaxX = bounds.max.x,
                MaxY = bounds.max.y,
                MaxZ = bounds.max.z,
            };
        }

        private static bool EncapsulateBox(HouseWallBreachBox box, ref Bounds bounds)
        {
            return Encapsulate(new Bounds(
                new Vector3((box.MinX + box.MaxX) * 0.5f, (box.MinY + box.MaxY) * 0.5f,
                    (box.MinZ + box.MaxZ) * 0.5f),
                new Vector3(box.MaxX - box.MinX, box.MaxY - box.MinY, box.MaxZ - box.MinZ)), ref bounds);
        }

        private static bool Encapsulate(Bounds source, ref Bounds target)
        {
            if (target.size == Vector3.zero)
            {
                target = source;
                return true;
            }

            target.Encapsulate(source);
            return true;
        }

        // ---------------------------------------------------------------- house resolution

        private bool TryResolveHouse(Vector3 point, out HouseHandle house)
        {
            if (HouseRegistry.TryGetHouseAt(point, out house)) return true;

            var count = HouseRegistry.FindHousesNear(point, HouseSearchRadiusMeters, _nearHouses);
            var found = false;
            house = default;
            var best = float.MaxValue;

            for (var i = 0; i < count; i++)
            {
                var candidate = _nearHouses[i];
                if (!candidate.IsValid || candidate.Instance == null) continue;
                if (!candidate.Instance.ContainsWorld(point, 1f, out _)) continue;

                var distance = XzDistanceSqr(candidate.WorldBounds, point);
                if (distance >= best) continue;

                best = distance;
                house = candidate;
                found = true;
            }

            return found;
        }

        private static float XzDistanceSqr(Bounds bounds, Vector3 point)
        {
            var dx = point.x < bounds.min.x ? bounds.min.x - point.x
                : point.x > bounds.max.x ? point.x - bounds.max.x : 0f;
            var dz = point.z < bounds.min.z ? bounds.min.z - point.z
                : point.z > bounds.max.z ? point.z - bounds.max.z : 0f;
            return dx * dx + dz * dz;
        }

        private static HouseIdentity TryGetIdentity(int houseId)
        {
            return houseId != 0 && HouseIdentity.TryGetHouse(houseId, out var identity) ? identity : null;
        }

        private static string HouseKeyFor(HouseInstance instance)
        {
            if (instance == null) return string.Empty;
            return HouseWallBreachRules.HouseKeyFor(instance.ArchetypeKey, instance.Position.x, instance.Position.z,
                instance.Rotation.eulerAngles.y);
        }

        private HouseWallBreachEntry GetOrCreateEntry(string key, string sourceHash)
        {
            if (_breaches.TryGetValue(key, out var entry))
            {
                entry.SourceHash = sourceHash ?? string.Empty;
                return entry;
            }

            entry = new HouseWallBreachEntry
            {
                HouseKey = key,
                SourceHash = sourceHash ?? string.Empty,
            };
            _breaches.Add(key, entry);
            return entry;
        }

        // ---------------------------------------------------------------- lifetime

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning("[HouseWallBreach] duplicate host ignored; one per world is expected.", this);
                enabled = false;
                return;
            }

            _instance = this;
        }

        private void OnEnable()
        {
            if (_instance == null) _instance = this;
            EnsureSubscribed();
        }

        private void OnDisable()
        {
            HouseRegistry.HouseRegistered -= HandleHouseRegistered;
            if (_instance == this) _instance = null;
        }

        /// <summary>
        ///     Remove-then-add so a <c>HouseRegistry.ResetForNewSession</c> (which nulls the static event) cannot
        ///     silently strand a host that survived the reload. Idempotent; no allocation after the first call.
        /// </summary>
        private void EnsureSubscribed()
        {
            HouseRegistry.HouseRegistered -= HandleHouseRegistered;
            HouseRegistry.HouseRegistered += HandleHouseRegistered;
        }

        private void HandleHouseRegistered(int houseId) => ApplySavedBreaches(houseId);

        /// <summary>
        ///     One load-time pass over houses that registered before the save payload arrived (a load from the
        ///     pause menu rather than a fresh boot). Not a tick: this runs once per payload, never per frame.
        /// </summary>
        private void ApplyToRegisteredHouses()
        {
            var houses = FindObjectsByType<HouseIdentity>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < houses.Length; i++)
            {
                var identity = houses[i];
                if (identity != null && identity.HouseId > 0) ApplySavedBreaches(identity.HouseId);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            _instance = null;
            _autoCreateLogged = false;
            _notFoundLogged = false;
            _staleHashLogged = false;
            _rebakeCapLogged = false;
            _windowEdgeDroppedLogged = false;
        }

        // ---------------------------------------------------------------- diagnostics

        private static string DescribeRequest(int requestId) => requestId >= 0 ? "req#" + requestId : "refused";

        private static void LogHouseMissingOnce(HouseWallEdge wall)
        {
            if (_notFoundLogged) return;
            _notFoundLogged = true;
            Debug.LogWarning("[HouseWallBreach] wall edge " + wall.EdgeIndex + " at " + wall.transform.position +
                             " has no registered house; not recorded. A house wall outside the house registry " +
                             "cannot be turned into a breach.", wall);
        }

        private static void LogStaleHashOnce(string key, string savedHash, string currentHash)
        {
            if (_staleHashLogged) return;
            _staleHashLogged = true;
            Debug.LogWarning("[HouseWallBreach] dropping breach for '" + key + "': saved plan hash '" +
                             savedHash + "' no longer matches '" + currentHash + "'.", null);
        }

        private static void LogWindowEdgesDroppedOnce(string key, int count)
        {
            if (_windowEdgeDroppedLogged) return;
            _windowEdgeDroppedLogged = true;
            Debug.LogWarning("[HouseWallBreach] dropping " + count + " window edge(s) from the loaded breach set " +
                             "for '" + key + "'; a window is never a breach.", null);
        }
    }
}
