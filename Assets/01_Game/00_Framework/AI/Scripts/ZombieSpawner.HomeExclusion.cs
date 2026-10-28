// ZombieSpawner.HomeExclusion.cs
// F11: the player's home must never receive a spawn. SpawnResolved refuses a point inside an owned house,
// and a late house registration/ownership change clears live zombies that the change caught inside.

#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;

#endregion

namespace Zombera.AI
{
    public sealed partial class ZombieSpawner
    {
        [Tooltip("Spawns inside an owned house grown by this margin are refused; newly owned houses despawn " +
                 "tracked zombies inside the same margin.")]
        [SerializeField] private float _playerHomeExclusionMargin = 3f;

        // Spawners enabled in this session. The registry event is static, so it needs the instances to act on.
        private static readonly List<ZombieSpawner> _registeredSpawners = new(4);

        // Candidates are copied before ReturnToPool, which mutates the tracked-instance map and the pools.
        private readonly List<ZombieController> _homeDespawnBuffer = new(32);

        private static bool _loggedHomeExclusion;

        private void OnEnable()
        {
            if (!_registeredSpawners.Contains(this)) _registeredSpawners.Add(this);

            // Remove-then-add keeps exactly one subscription, and re-arms it after
            // HouseRegistry.ResetForNewSession() clears the event for a new world.
            HouseRegistry.OwnerChanged -= OnHouseOwnerChanged;
            HouseRegistry.OwnerChanged += OnHouseOwnerChanged;
        }

        private void OnDisable() => _registeredSpawners.Remove(this);

        /// <summary>True when the spawn point is inside an owned house; logs the house id once per session.</summary>
        private bool IsOwnedHouseExcluded(Vector3 position)
        {
            if (!HomeSpawnExclusion.TryFindExcludingHouse(position, _playerHomeExclusionMargin, out var houseId))
                return false;

            if (_loggedHomeExclusion) return true;

            _loggedHomeExclusion = true;
            Debug.Log(
                $"[ZombieSpawner] Refused a spawn inside owned house {houseId} at {position} " +
                $"(margin {_playerHomeExclusionMargin:F1} m). Further exclusion logs are suppressed.", this);
            return true;
        }

        private static void OnHouseOwnerChanged(int houseId, HouseOwner owner)
        {
            if (owner != HouseOwner.Player) return;

            for (var i = 0; i < _registeredSpawners.Count; i++)
            {
                var spawner = _registeredSpawners[i];
                if (spawner != null) spawner.DespawnTrackedZombiesInsideOwnedHouses();
            }
        }

        /// <summary>
        ///     Returns every ACTIVE zombie this spawner tracks that is now inside an owned house. Iterating the
        ///     spawner's own instance map is deliberate: no scene scan, and instances it did not create are not
        ///     pooled into the wrong prefab queue.
        /// </summary>
        private void DespawnTrackedZombiesInsideOwnedHouses()
        {
            _homeDespawnBuffer.Clear();

            foreach (var pair in _sourcePrefabByInstance)
            {
                var zombie = pair.Key;
                if (zombie == null || !zombie.gameObject.activeInHierarchy) continue;
                if (!HomeSpawnExclusion.IsExcluded(zombie.transform.position, _playerHomeExclusionMargin))
                    continue;

                _homeDespawnBuffer.Add(zombie);
            }

            for (var i = 0; i < _homeDespawnBuffer.Count; i++) ReturnToPool(_homeDespawnBuffer[i]);

            _homeDespawnBuffer.Clear();
        }
    }
}
