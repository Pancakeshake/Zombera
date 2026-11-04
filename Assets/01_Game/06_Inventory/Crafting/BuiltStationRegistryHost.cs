// C4 built stations: reconciles Base Building's live PlayerStructure markers into the persistent crafting
// StationRegistry. Base Building exposes no placed/removed event (PlayerStructure only registers itself in a
// static list), so this adapter reads that authoritative list on a throttled tick and subscribes to each
// piece's StructureHealth.Destroyed for the immediate destroy edge. No file under Base Building is edited.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Crafting;
using Zombera.Gameplay;

namespace Zombera.Inventory.Crafting
{
    [DisallowMultipleComponent]
    public sealed class BuiltStationRegistryHost : MonoBehaviour
    {
        /// <summary>Registry reconcile period. A tile stream-out is noticed within this window.</summary>
        public const float ReconcileSeconds = 0.25f;

        private sealed class Tracked
        {
            public StructureHealth Health;
            public Action DestroyedHandler;
        }

        private readonly List<PlayerStructure> _structures = new List<PlayerStructure>(16);
        private readonly Dictionary<string, Tracked> _tracked = new Dictionary<string, Tracked>(StringComparer.Ordinal);
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _destroyed = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _removals = new List<string>(8);

        private CraftingService _service;
        private float _nextReconcile;

        /// <summary>Called once by <see cref="CraftingService"/> after it owns the persistent registry.</summary>
        public void Bind(CraftingService service)
        {
            _service = service;
            _nextReconcile = 0f;
            Reconcile();
        }

        private void OnDisable()
        {
            UnregisterAll();
        }

        private void Update()
        {
            if (_service == null)
            {
                return;
            }

            // MainMenu is not a world, and Base Building's registry is empty outside one: no scan, and drop
            // anything a streamed-out world left behind.
            if (PlayerStructureRegistry.Count == 0)
            {
                if (_tracked.Count > 0)
                {
                    UnregisterAll();
                }

                return;
            }

            if (Time.unscaledTime < _nextReconcile)
            {
                return;
            }

            _nextReconcile = Time.unscaledTime + ReconcileSeconds;
            Reconcile();
        }

        private void Reconcile()
        {
            if (_service == null)
            {
                return;
            }

            _seen.Clear();
            _structures.Clear();
            PlayerStructureRegistry.CopyAll(_structures);
            for (var i = 0; i < _structures.Count; i++)
            {
                Track(_structures[i]);
            }

            _removals.Clear();
            foreach (var pair in _tracked)
            {
                if (!_seen.Contains(pair.Key))
                {
                    _removals.Add(pair.Key);
                }
            }

            for (var i = 0; i < _removals.Count; i++)
            {
                RemoveStation(_removals[i]);
            }

            _removals.Clear();
            if (_destroyed.Count > 0)
            {
                _destroyed.RemoveWhere(id => !_seen.Contains(id));
            }
        }

        private void Track(PlayerStructure marker)
        {
            if (marker == null || marker.StructureId <= 0L)
            {
                return;
            }

            var stationId = StationRegistry.BuiltStationId(marker.StructureId);
            if (!_seen.Add(stationId))
            {
                return;
            }

            if (_destroyed.Contains(stationId))
            {
                return;
            }

            if (!TryStationType(marker.DefId, out var stationTypeId))
            {
                return;
            }

            var maxTier = StationTypes.MaxTier(stationTypeId);
            var tier = Mathf.Clamp(marker.Tier, 1, maxTier > 0 ? maxTier : 1);
            var position = marker.transform.position;
            var corePosition = new System.Numerics.Vector3(position.x, position.y, position.z);
            var ownerBaseId = marker.BaseId > 0L
                ? marker.BaseId.ToString(CultureInfo.InvariantCulture)
                : null;

            Tracked tracked;
            if (!_tracked.TryGetValue(stationId, out tracked))
            {
                Register(stationId, stationTypeId, tier, corePosition, ownerBaseId);
                tracked = new Tracked { Health = marker.Health };
                tracked.DestroyedHandler = () => HandleDestroyed(stationId);
                if (tracked.Health != null)
                {
                    tracked.Health.Destroyed += tracked.DestroyedHandler;
                }

                _tracked[stationId] = tracked;
                StationSites.Set(stationId, marker.gameObject);
                return;
            }

            StationInfo info;
            if (!_service.Stations.TryGet(stationId, out info))
            {
                Register(stationId, stationTypeId, tier, corePosition, ownerBaseId);
                return;
            }

            if (info.Tier != tier)
            {
                _service.Stations.SetTier(stationId, tier);
            }

            if (info.Position != corePosition ||
                !string.Equals(info.OwnerBaseId, ownerBaseId, StringComparison.Ordinal))
            {
                Register(stationId, stationTypeId, tier, corePosition, ownerBaseId);
            }
        }

        private void Register(
            string stationId,
            string stationTypeId,
            int tier,
            System.Numerics.Vector3 position,
            string ownerBaseId)
        {
            _service.Stations.Register(stationId, stationTypeId, tier, position, ownerBaseId);
        }

        private static bool TryStationType(string defId, out string stationTypeId)
        {
            stationTypeId = null;
            if (string.IsNullOrEmpty(defId) || !BuildCatalog.TryGet(defId, out var def) || def == null)
            {
                return false;
            }

            stationTypeId = def.StationTypeId;
            return !string.IsNullOrEmpty(stationTypeId);
        }

        private void HandleDestroyed(string stationId)
        {
            // The marker may still be in the live registry until Destroy lands at end of frame; this set
            // keeps the same frame's reconcile from registering it again.
            _destroyed.Add(stationId);
            RemoveStation(stationId);
        }

        private void RemoveStation(string stationId)
        {
            Tracked tracked;
            if (_tracked.TryGetValue(stationId, out tracked))
            {
                Unsubscribe(tracked);
                _tracked.Remove(stationId);
            }

            _service?.Stations.Unregister(stationId);
            StationSites.Remove(stationId);
        }

        private void UnregisterAll()
        {
            _removals.Clear();
            foreach (var pair in _tracked)
            {
                _removals.Add(pair.Key);
            }

            for (var i = 0; i < _removals.Count; i++)
            {
                RemoveStation(_removals[i]);
            }

            _removals.Clear();
            _tracked.Clear();
            _destroyed.Clear();
        }

        private static void Unsubscribe(Tracked tracked)
        {
            if (tracked != null && tracked.DestroyedHandler != null && !ReferenceEquals(tracked.Health, null))
            {
                tracked.Health.Destroyed -= tracked.DestroyedHandler;
            }
        }
    }
}
