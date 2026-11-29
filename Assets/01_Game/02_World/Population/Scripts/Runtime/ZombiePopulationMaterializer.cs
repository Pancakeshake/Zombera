// ZombiePopulationMaterializer.cs — STAGED (tools/offline/population-apply/Runtime → A:\Zombera).
// Scope: the ONE population file that names feat/uma-zombies' spawning and turning types. It stays outside the
// worktree's Assets/ because that branch is not merged here; PopulationZombieMaterializerRegistration installs
// it through PopulationZombieMaterializerFactory once the branch is applied.
//
// Contract kept: a null spawn is a REFUSAL (inside the player's home + 3 m, gate closed, no prefab), so the
// planner retries with back-off and never moves the position. The population id is written AFTER the spawn,
// because the pool resets PopulationPersonId.Value to -1.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.World.Population
{
    public sealed class ZombiePopulationMaterializer : IPopulationZombieMaterializer, IPopulationZombieStoreCleanup
    {
        private const int EventCapacity = 256;

        // The near ground probe casts from query.y + 3 m down 123 m, so y = 0 sits UNDER terrain that
        // stands above the origin (the reported world ground is y≈30) and only the long-range fallback
        // answers. Query from the top of that near ray's useful band instead; the long-range physics probe
        // still covers ground above it.
        private const float GroundQueryHeightMeters = 120f;

        // One warning per session, not one per failed spawn: a body id that does not resolve is a data
        // fault, and the planner's back-off would otherwise repeat it every step and bury the message.
        private static bool _bodyIdMismatchLogged;

        // Same rule for a body that lands away from its requested spot.
        private static bool _placementMissLogged;

        private readonly ZombieSpawner _spawner;
        private readonly PopulationZombieEvent[] _events = new PopulationZombieEvent[EventCapacity];

        // Which store each live body came from. A load replaces that store, and the old body must leave with it.
        private readonly Dictionary<ZombieController, PopulationStore> _spawnedByStore = new();

        // Global person id -> the one live body this materialiser knows for it. No allocation on lookup.
        private readonly ZombieMaterializationLedger<ZombieController> _liveByPersonId = new();
        private readonly List<ZombieController> _despawnBuffer = new();
        private PopulationCityView _view;
        private bool[] _dormantSpawned = Array.Empty<bool>();
        private int _eventCount;
        private int _overflow;
        private bool _disposed;

        public ZombiePopulationMaterializer(ZombieSpawner spawner)
        {
            _spawner = spawner;
            var bus = CoreEventBus.Instance;
            if (bus == null) return;
            ZombieSpawner.ZombieReturnedToPool += OnZombieReturnedToPool;
            bus.Subscribe<UnitDeathEvent>(OnUnitDeath);
            bus.Subscribe<UnitCollapsedEvent>(OnUnitCollapsed);
            bus.Subscribe<UnitTurnedEvent>(OnUnitTurned);
        }

        public bool IsAvailable => !_disposed && _spawner != null;
        public int Overflow => _overflow;

        public void BeginStep(double time, in PopulationCityView view)
        {
            _view = view;
            var count = view.Store != null ? view.Store.PersonCount : 0;
            if (_dormantSpawned.Length >= count) return;
            Array.Resize(ref _dormantSpawned, Math.Max(4, count));
        }

        public bool TrySpawnTurned(int personIndex, string bodyId, float x, float z)
        {
            if (!IsAvailable || _view.Store == null || personIndex < 0 || personIndex >= _view.Store.PersonCount)
                return false;
            if (!CanMaterialize(personIndex)) return false;
            if (!TryResolveBody(bodyId, out var prefab)) return false;
            if (!TryResolveSpawnPosition(x, z, out var position)) return false;

            var yaw = (personIndex * 73) % 360;
            var zombie = _spawner.SpawnZombieFromPrefab(prefab, null, position, yaw);
            if (!TryAcceptSpawn(zombie, x, z)) return false;
            if (!AssignId(zombie, personIndex)) return false;
            _spawnedByStore[zombie] = _view.Store;
            return true;
        }

        public bool TrySpawnDormant(int personIndex, string bodyId, float x, float z, int seed)
        {
            if (!IsAvailable || _view.Store == null || personIndex < 0 || personIndex >= _view.Store.PersonCount)
                return false;
            if (personIndex < _dormantSpawned.Length && _dormantSpawned[personIndex]) return true;
            if (!CanMaterialize(personIndex)) return false;
            if (!TryResolveBody(bodyId, out var prefab)) return false;
            if (!TryResolveSpawnPosition(x, z, out var position)) return false;

            var zombie = _spawner.SpawnDormantBody(prefab, null, position, seed);
            if (!TryAcceptSpawn(zombie, x, z)) return false;
            if (!AssignId(zombie, personIndex)) return false;
            if (personIndex < _dormantSpawned.Length) _dormantSpawned[personIndex] = true;
            _spawnedByStore[zombie] = _view.Store;
            return true;
        }

        /// <summary>
        ///     Resolves the requested XZ to a real ground height. A spot with no resolvable ground is
        ///     refused (false) instead of spawning at y = 0, so the planner backs off and retries.
        /// </summary>
        private static bool TryResolveSpawnPosition(float x, float z, out Vector3 position)
        {
            position = default;

            var query = new Vector3(x, GroundQueryHeightMeters, z);
            if (!UnitNavUtils.TryResolveGroundReferenceY(query, out var groundY)) return false;
            if (!float.IsFinite(groundY)) return false;

            position = new Vector3(x, groundY, z);
            return true;
        }

        /// <summary>
        ///     Rejects a body the host left away from its wanted XZ. It goes back to the pool before any
        ///     population id is written, so nothing tracks it; the planner retries later.
        /// </summary>
        private bool TryAcceptSpawn(ZombieController zombie, float wantedX, float wantedZ)
        {
            if (zombie == null) return false;

            var actual = zombie.transform.position;
            if (PopulationSpawnPlacement.IsPlacedAt(wantedX, wantedZ, actual.x, actual.z)) return true;

            _spawner.ReturnToPool(zombie);
            LogPlacementMissOnce(wantedX, wantedZ, actual.x, actual.z);
            return false;
        }

        public bool TryDespawn(int personIndex, out float x, out float z)
        {
            x = 0f;
            z = 0f;
            if (!IsAvailable || _view.Store == null || personIndex < 0 || personIndex >= _view.Store.PersonCount)
                return false;

            var personId = _view.Store.PersonId[personIndex];
            if (personId < 0 || !_liveByPersonId.TryGet(personId, out var zombie)) return false;
            if (zombie == null)
            {
                _liveByPersonId.Release(personId);
                return false;
            }

            var position = zombie.transform.position;
            x = position.x;
            z = position.z;
            _liveByPersonId.Release(personId);
            _spawner.ReturnToPool(zombie);
            return true;
        }

        public void DespawnFor(PopulationStore store)
        {
            if (_spawner == null || store == null) return;

            _despawnBuffer.Clear();
            foreach (var pair in _spawnedByStore)
                if (ReferenceEquals(pair.Value, store)) _despawnBuffer.Add(pair.Key);

            for (var i = 0; i < _despawnBuffer.Count; i++)
            {
                var zombie = _despawnBuffer[i];
                _spawnedByStore.Remove(zombie);
                if (zombie != null) _spawner.ReturnToPool(zombie);
            }

            _despawnBuffer.Clear();
        }

        public int DrainEvents(PopulationZombieEvent[] buffer)
        {
            var count = Math.Min(_eventCount, buffer.Length);
            for (var i = 0; i < count; i++) buffer[i] = _events[i];
            for (var i = count; i < _eventCount; i++) _events[i - count] = _events[i];
            _eventCount -= count;
            return count;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ZombieSpawner.ZombieReturnedToPool -= OnZombieReturnedToPool;
            _spawnedByStore.Clear();
            _liveByPersonId.Clear();
            _despawnBuffer.Clear();
            var bus = CoreEventBus.Instance;
            if (bus == null) return;
            bus.Unsubscribe<UnitDeathEvent>(OnUnitDeath);
            bus.Unsubscribe<UnitCollapsedEvent>(OnUnitCollapsed);
            bus.Unsubscribe<UnitTurnedEvent>(OnUnitTurned);
        }

        /// <summary>
        ///     Resolves the zombie prefab for a crowd catalog id. The crowd id is the civilian prefab name
        ///     ("Civilian_&lt;race&gt;_&lt;seed&gt;"), so it is mapped to the zombie catalog's id first; a
        ///     mapped id that still does not resolve stays a refusal, never a random body.
        /// </summary>
        private bool TryResolveBody(string bodyId, out ZombieController prefab)
        {
            prefab = null;
            if (_spawner == null) return false;

            var zombieBodyId = PopulationBodyIds.ToZombieBodyId(bodyId);
            if (_spawner.TryResolveUmaBodyById(zombieBodyId, out prefab) && prefab != null) return true;

            prefab = null;
            LogBodyIdMismatchOnce(bodyId, zombieBodyId);
            return false;
        }

        private static void LogBodyIdMismatchOnce(string bodyId, string zombieBodyId)
        {
            if (_bodyIdMismatchLogged) return;

            _bodyIdMismatchLogged = true;
            Debug.LogWarning("[ZombiePopulationMaterializer] no UMA zombie body resolves for '" + bodyId +
                             "' (zombie body id '" + zombieBodyId + "'); the spawn stays refused.");
        }

        private static void LogPlacementMissOnce(float wantedX, float wantedZ, float actualX, float actualZ)
        {
            if (_placementMissLogged) return;

            _placementMissLogged = true;
            Debug.LogWarning("[ZombiePopulationMaterializer] spawn landed away from its request: wanted (" +
                             wantedX.ToString("F1") + ", " + wantedZ.ToString("F1") + "), actual (" +
                             actualX.ToString("F1") + ", " + actualZ.ToString("F1") +
                             "); the body was returned to the pool and the spawn stays refused.");
        }

        private bool AssignId(ZombieController zombie, int personIndex)
        {
            if (zombie == null) return false;
            // Store.PersonId carries the GLOBAL id (city ordinal in the high bits), so a later
            // UnitDeathEvent/UnitCollapsedEvent/UnitTurnedEvent routes back to this city, not to whichever city
            // happens to share the local index. Never write personIndex here.
            var personId = _view.Store.PersonId[personIndex];
            if (personId < 0) return false;
            var identity = zombie.GetComponent<PopulationPersonId>();
            if (identity == null) identity = zombie.gameObject.AddComponent<PopulationPersonId>();
            identity.Value = personId;
            return _liveByPersonId.MarkLive(personId, zombie);
        }

        /// <summary>O5: one body per person and none past the 260 cap. A dormant body that rose keeps its id live,
        /// so the planner's later SpawnZombie for that Turned person is refused instead of spawning a second body.</summary>
        private bool CanMaterialize(int personIndex)
        {
            var manager = Zombera.Systems.ZombieManager.Instance;
            var active = manager != null ? manager.ActiveZombieCount : _liveByPersonId.Count;
            return _liveByPersonId.CanMaterialize(_view.Store.PersonId[personIndex], active);
        }

        // A pooled body may be handed out again for something else, so a later store cleanup must not reach it.
        private void OnZombieReturnedToPool(ZombieController zombie)
        {
            if (zombie == null) return;
            var personId = PopulationPersonId.Of(zombie);
            if (personId >= 0 && _liveByPersonId.TryGet(personId, out var live)
                && ReferenceEquals(live, zombie))
                _liveByPersonId.Release(personId);
            _spawnedByStore.Remove(zombie);
        }

        private void OnUnitDeath(UnitDeathEvent gameEvent)
        {
            if (gameEvent.PersonId >= 0) _liveByPersonId.Release(gameEvent.PersonId);
            Buffer(PopulationZombieEventKind.Death, gameEvent.PersonId, gameEvent.Position, null);
        }

        private void OnUnitCollapsed(UnitCollapsedEvent gameEvent)
        {
            Buffer(PopulationZombieEventKind.Collapsed, gameEvent.PersonId, gameEvent.Position, null);
        }

        private void OnUnitTurned(UnitTurnedEvent gameEvent)
        {
            Buffer(PopulationZombieEventKind.Turned, gameEvent.PersonId, gameEvent.Position, gameEvent.BodyId);
        }

        private void Buffer(PopulationZombieEventKind kind, int personId, Vector3 position, string bodyId)
        {
            if (personId < 0 || _disposed) return;
            if (_eventCount >= _events.Length)
            {
                _overflow++;
                return;
            }

            _events[_eventCount++] = new PopulationZombieEvent(kind, personId, position.x, position.z, bodyId);
        }
    }
}
