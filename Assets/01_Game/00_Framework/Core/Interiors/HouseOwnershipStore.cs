// Pure ownership state for the house registry: one player home at most, any number of faction houses, and a
// stable save key so a streamed-out house keeps its owner when it registers again. No Unity engine calls (Mathf,
// JsonUtility) run here, so the offline host can exercise every rule directly.

using System;
using System.Collections.Generic;

namespace Zombera.Interiors
{
    /// <summary>Owner per house id plus the stable key that survives streaming and save reloads.</summary>
    public sealed class HouseOwnershipStore
    {
        private readonly Dictionary<string, HouseOwner> _ownersByKey = new();
        private readonly Dictionary<int, string> _keysByHouseId = new();
        private int _playerHomeId;
        private string _playerHomeKey = string.Empty;

        /// <summary>Raised for each house whose owner changed, including the previous home when it is cleared.</summary>
        public event Action<int, HouseOwner> OwnerChanged;

        /// <summary>
        /// Stable identity across sessions: world position quantised to 0.1 m plus the plan/archetype key.
        /// House ids are registration-order counters, so they cannot be the save key.
        /// </summary>
        public static string BuildStableKey(HouseInstance house)
        {
            if (house == null) return string.Empty;

            var position = house.Position;
            var archetype = house.ArchetypeKey ?? string.Empty;
            return Quantise(position.x) + ":" + Quantise(position.y) + ":" + Quantise(position.z) + "|" + archetype;
        }

        private static int Quantise(float value) => (int)Math.Round(value * 10.0, MidpointRounding.AwayFromZero);

        /// <summary>Binds a live id to its stable key and applies any owner already stored for that key.</summary>
        public void OnHouseRegistered(int houseId, string key)
        {
            if (houseId == 0 || string.IsNullOrEmpty(key)) return;

            _keysByHouseId[houseId] = key;
            if (!_ownersByKey.TryGetValue(key, out var owner) || owner == HouseOwner.None) return;

            if (owner == HouseOwner.Player) ApplyPlayerHome(houseId, key);
            else OwnerChanged?.Invoke(houseId, owner);
        }

        /// <summary>Drops the live id but keeps the owner by key, so a streamed-out house is restored on return.</summary>
        public void OnHouseUnregistered(int houseId)
        {
            if (!_keysByHouseId.TryGetValue(houseId, out var key)) return;

            _keysByHouseId.Remove(houseId);
            if (_playerHomeId != houseId) return;

            _playerHomeId = 0;
            if (TryFindRegisteredId(key, out var replacement)) _playerHomeId = replacement;
        }

        public HouseOwner GetOwner(int houseId)
        {
            if (houseId == _playerHomeId) return HouseOwner.Player;
            if (!_keysByHouseId.TryGetValue(houseId, out var key)) return HouseOwner.None;
            return _ownersByKey.TryGetValue(key, out var owner) ? owner : HouseOwner.None;
        }

        public bool IsOwned(int houseId) => GetOwner(houseId) != HouseOwner.None;

        public void SetOwner(int houseId, HouseOwner owner)
        {
            if (!_keysByHouseId.TryGetValue(houseId, out var key)) return;

            if (owner == HouseOwner.Player)
            {
                ApplyPlayerHome(houseId, key);
                return;
            }

            SetKeyOwner(houseId, key, owner);
        }

        private void SetKeyOwner(int houseId, string key, HouseOwner owner)
        {
            if (owner != HouseOwner.Player && key == _playerHomeKey) ClearPlayerHome();

            var current = _ownersByKey.TryGetValue(key, out var stored) ? stored : HouseOwner.None;
            if (current == owner) return;

            if (owner == HouseOwner.None) _ownersByKey.Remove(key);
            else _ownersByKey[key] = owner;
            OwnerChanged?.Invoke(houseId, owner);
        }

        public bool TryGetPlayerHome(out int houseId)
        {
            houseId = _playerHomeId;
            return _playerHomeId != 0;
        }

        public string GetHouseSaveKey(int houseId) =>
            _keysByHouseId.TryGetValue(houseId, out var key) ? key : string.Empty;

        public bool TryGetPlayerHomeKey(out string key)
        {
            key = _playerHomeKey;
            return !string.IsNullOrEmpty(key);
        }

        /// <summary>
        /// Restores a saved home before its house has streamed in. The owner is applied as soon as a house with
        /// the same stable key registers; an empty key (an old save) is a no-op.
        /// </summary>
        public void SetPendingPlayerHome(string key)
        {
            if (string.IsNullOrEmpty(key) || key == _playerHomeKey) return;

            ClearPlayerHome();
            _playerHomeKey = key;
            _ownersByKey[key] = HouseOwner.Player;
            if (TryFindRegisteredId(key, out var houseId)) ApplyPlayerHome(houseId, key);
        }

        private void ApplyPlayerHome(int houseId, string key)
        {
            if (houseId == 0 || string.IsNullOrEmpty(key)) return;
            if (_playerHomeId == houseId && _playerHomeKey == key) return;

            ClearPlayerHome();
            _playerHomeKey = key;
            _playerHomeId = houseId;
            _ownersByKey[key] = HouseOwner.Player;
            OwnerChanged?.Invoke(houseId, HouseOwner.Player);
        }

        private void ClearPlayerHome()
        {
            var previousId = _playerHomeId;
            var previousKey = _playerHomeKey;
            _playerHomeId = 0;
            _playerHomeKey = string.Empty;
            if (string.IsNullOrEmpty(previousKey)) return;

            _ownersByKey.Remove(previousKey);
            if (previousId != 0) OwnerChanged?.Invoke(previousId, HouseOwner.None);
        }

        private bool TryFindRegisteredId(string key, out int houseId)
        {
            foreach (var pair in _keysByHouseId)
            {
                if (pair.Value != key) continue;
                houseId = pair.Key;
                return true;
            }

            houseId = 0;
            return false;
        }
    }
}
