// C6 trap deployment host: spawns the saved trap field once per world, respawns after load and removes
// consumed traps on the next sync. One host on the persistent CraftingService, world-gated.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Crafting;

namespace Zombera.Inventory.Crafting
{
    /// <summary>Owns every live <see cref="DeployedTrap"/> and mirrors the pure <see cref="TrapField"/>.</summary>
    public sealed class TrapDeploymentHost : MonoBehaviour
    {
        private readonly Dictionary<string, DeployedTrap> _live =
            new Dictionary<string, DeployedTrap>(8);

        private readonly List<DeployedTrapState> _buffer = new List<DeployedTrapState>(8);
        private readonly List<string> _stale = new List<string>(4);
        private readonly HashSet<string> _seen = new HashSet<string>();

        private CraftingWorld _world;

        public int LiveCount
        {
            get { return _live.Count; }
        }

        /// <summary>Called by the service on every board bind; a new world clears the old scene objects.</summary>
        public void OnWorldBound(CraftingWorld world)
        {
            if (!ReferenceEquals(_world, world))
            {
                DespawnAll();
            }

            _world = world;
            Sync(world);
        }

        /// <summary>Reconciles the live objects with the saved field. Idempotent; called on load too.</summary>
        public void Sync(CraftingWorld world)
        {
            if (world == null)
            {
                return;
            }

            _world = world;
            world.Traps.CopyTo(_buffer);
            _seen.Clear();
            for (var i = 0; i < _buffer.Count; i++)
            {
                var state = _buffer[i];
                _seen.Add(state.trapId);
                DeployedTrap existing;
                if (_live.TryGetValue(state.trapId, out existing) && existing != null)
                {
                    continue;
                }

                Spawn(state);
            }

            _stale.Clear();
            foreach (var pair in _live)
            {
                if (!_seen.Contains(pair.Key))
                {
                    _stale.Add(pair.Key);
                }
            }

            for (var i = 0; i < _stale.Count; i++)
            {
                Remove(_stale[i]);
            }
        }

        /// <summary>Deploys one bag item as a world trap and records it in the save field.</summary>
        public bool SpawnNew(string defId, Vector3 position, float yaw)
        {
            if (!WorldSessionGate.IsAllowed || _world == null || !TrapCatalog.IsTrap(defId))
            {
                return false;
            }

            var state = _world.Traps.Add(defId, position.x, position.y, position.z, yaw);
            Spawn(state);
            return true;
        }

        public bool Remove(string trapId)
        {
            DeployedTrap trap;
            if (!_live.TryGetValue(trapId, out trap))
            {
                return false;
            }

            _live.Remove(trapId);
            if (trap != null)
            {
                Destroy(trap.gameObject);
            }

            return true;
        }

        public void DespawnAll()
        {
            foreach (var pair in _live)
            {
                if (pair.Value != null)
                {
                    Destroy(pair.Value.gameObject);
                }
            }

            _live.Clear();
        }

        private void Spawn(DeployedTrapState state)
        {
            var root = new GameObject("Trap_" + state.defId);
            root.transform.SetParent(transform, false);
            var trap = root.AddComponent<DeployedTrap>();
            trap.Initialize(_world, state);
            _live[state.trapId] = trap;
        }

        private void OnDestroy()
        {
            DespawnAll();
        }
    }
}
