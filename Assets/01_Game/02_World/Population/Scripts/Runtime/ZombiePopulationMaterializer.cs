// ZombiePopulationMaterializer.cs — STAGED (tools/offline/population-apply/Runtime → A:\Zombera).
// Scope: the ONE population file that names feat/uma-zombies' spawning and turning types. It stays outside the
// worktree's Assets/ because that branch is not merged here; PopulationZombieMaterializerRegistration installs
// it through PopulationZombieMaterializerFactory once the branch is applied.
//
// Contract kept: a null spawn is a REFUSAL (inside the player's home + 3 m, gate closed, no prefab), so the
// planner retries with back-off and never moves the position. The population id is written AFTER the spawn,
// because the pool resets PopulationPersonId.Value to -1.

using System;
using UnityEngine;
using Zombera.AI;
using Zombera.AI.Turning;
using Zombera.Core;

namespace Zombera.World.Population
{
    public sealed class ZombiePopulationMaterializer : IPopulationZombieMaterializer
    {
        private const int EventCapacity = 256;

        private readonly ZombieSpawner _spawner;
        private readonly PopulationZombieEvent[] _events = new PopulationZombieEvent[EventCapacity];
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
            if (!_spawner.TryResolveUmaBodyById(bodyId, out var prefab) || prefab == null) return false;

            var yaw = (personIndex * 73) % 360;
            var zombie = _spawner.SpawnZombieFromPrefab(prefab, null, new Vector3(x, 0f, z), yaw);
            return AssignId(zombie, personIndex);
        }

        public bool TrySpawnDormant(int personIndex, string bodyId, float x, float z, int seed)
        {
            if (!IsAvailable || _view.Store == null || personIndex < 0 || personIndex >= _view.Store.PersonCount)
                return false;
            if (personIndex < _dormantSpawned.Length && _dormantSpawned[personIndex]) return true;
            if (!_spawner.TryResolveUmaBodyById(bodyId, out var prefab) || prefab == null) return false;

            var zombie = _spawner.SpawnDormantBody(prefab, null, new Vector3(x, 0f, z), seed);
            if (!AssignId(zombie, personIndex)) return false;
            if (personIndex < _dormantSpawned.Length) _dormantSpawned[personIndex] = true;
            return true;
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
            var bus = CoreEventBus.Instance;
            if (bus == null) return;
            bus.Unsubscribe<UnitDeathEvent>(OnUnitDeath);
            bus.Unsubscribe<UnitCollapsedEvent>(OnUnitCollapsed);
            bus.Unsubscribe<UnitTurnedEvent>(OnUnitTurned);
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
            return true;
        }

        private void OnUnitDeath(UnitDeathEvent gameEvent)
        {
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
