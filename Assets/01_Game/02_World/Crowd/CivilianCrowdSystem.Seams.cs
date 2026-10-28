using System;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     The population seam of the Unity crowd binding. Every member forwards to the pure
    ///     <see cref="CrowdSimulation" />; <see cref="DesiredCount" /> and <see cref="MaxCivilians" /> are
    ///     remembered before the simulation exists so a service can set them while the graph/catalog are
    ///     still loading.
    /// </summary>
    public sealed partial class CivilianCrowdSystem
    {
        private int? _desiredCount;

        /// <summary>
        ///     Optional exact crowd size, forwarded to <see cref="CrowdSimulation.DesiredCount" />. Null
        ///     keeps the outbreak budget; the value is clamped to <see cref="MaxCivilians" /> by the pure
        ///     simulation. Safe to set before the simulation is created.
        /// </summary>
        public int? DesiredCount
        {
            get => _desiredCount;
            set
            {
                _desiredCount = value;
                if (_simulation != null) _simulation.DesiredCount = value;
            }
        }

        /// <summary>
        ///     Runtime population cap, clamped to [0, 64] and forwarded to
        ///     <see cref="CrowdSimulation.MaxCivilians" />. Defaults to the serialized
        ///     <c>_maxCivilians</c> (24). Safe to set before the simulation is created; the value is used by
        ///     every later target/desired-count clamp.
        /// </summary>
        public int MaxCivilians
        {
            get => Mathf.Clamp(_maxCivilians, 0, CrowdSimulation.MaxCivilianCapacity);
            set
            {
                _maxCivilians = Mathf.Clamp(value, 0, CrowdSimulation.MaxCivilianCapacity);
                if (_simulation != null) _simulation.MaxCivilians = _maxCivilians;
            }
        }

        /// <summary>Spawn requests waiting in the pure simulation's ring; 0 before it is created.</summary>
        public int PendingSpawnCount => _simulation != null ? _simulation.PendingSpawnCount : 0;

        /// <summary>
        ///     Raised forward from <see cref="CrowdSimulation.PersonDespawned" />: exactly once for each
        ///     identified civilian that leaves, with <c>alive = false</c> only for
        ///     <see cref="MarkDead" />. Anonymous civilians never raise it.
        /// </summary>
        public event Action<int, Vector2, bool> PersonDespawned;

        /// <summary>
        ///     Raised forward from <see cref="CrowdSimulation.SpawnRequestCancelled" />: exactly once for each
        ///     accepted identified request that never spawns. Anonymous requests never raise it.
        /// </summary>
        public event Action<int> SpawnRequestCancelled;

        /// <summary>
        ///     Queues an identified civilian on the pure simulation. False while the simulation does not
        ///     exist yet (graph/catalog still loading), when its request ring is full, or when a non-null body
        ///     id cannot be resolved by the catalog.
        /// </summary>
        public bool EnqueueSpawn(int personId, string bodyId, Vector2? positionXZ)
        {
            return _simulation != null && _simulation.EnqueueSpawn(personId, bodyId, positionXZ);
        }

        /// <summary>Cancels a queued request before it spawns. False when nothing is queued for it.</summary>
        public bool CancelSpawn(int personId)
        {
            return _simulation != null && _simulation.CancelSpawn(personId);
        }

        /// <summary>Removes the identified civilian as a death (callback with alive = false).</summary>
        public bool MarkDead(int personId)
        {
            return _simulation != null && _simulation.MarkDead(personId);
        }

        /// <summary>Applies the remembered desired count/cap and wires the two population callbacks.</summary>
        private void AdoptPopulationSeam(CrowdSimulation simulation)
        {
            if (simulation == null) return;

            simulation.DesiredCount = _desiredCount;
            simulation.MaxCivilians = _maxCivilians;
            simulation.PersonDespawned += ForwardPersonDespawned;
            simulation.SpawnRequestCancelled += ForwardSpawnRequestCancelled;
        }

        private void ForwardPersonDespawned(int personId, Vector2 positionXZ, bool alive)
        {
            var handler = PersonDespawned;
            handler?.Invoke(personId, positionXZ, alive);
        }

        private void ForwardSpawnRequestCancelled(int personId)
        {
            var handler = SpawnRequestCancelled;
            handler?.Invoke(personId);
        }
    }
}
