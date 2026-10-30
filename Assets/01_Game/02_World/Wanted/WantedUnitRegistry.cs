// Stable-key <-> live Unit lookup for the wanted host. Refreshed from UnitManager once per wanted tick;
// no FindObjectsByType and no per-frame allocation after the dictionaries reach their working size.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    public sealed class WantedUnitRegistry
    {
        private const int InitialCapacity = 512;

        private readonly Dictionary<long, Unit> _byKey = new(InitialCapacity);
        private readonly Dictionary<int, Unit> _byInstanceId = new(InitialCapacity);
        private readonly HashSet<int> _zombieInstanceIds = new(InitialCapacity);
        private readonly List<Unit> _buffer = new(InitialCapacity);

        public int Count => _byKey.Count;

        /// <summary>Rebuilds both indexes from the live unit roster. Cheap: one list fill plus dictionary writes.</summary>
        public void Refresh()
        {
            var manager = UnitManager.Instance;
            if (manager == null) return;

            manager.GetAllActiveUnits(_buffer);
            _byKey.Clear();
            _byInstanceId.Clear();
            _zombieInstanceIds.Clear();

            for (int i = 0; i < _buffer.Count; i++)
            {
                Unit unit = _buffer[i];
                if (unit == null) continue;
                if (unit.Role == UnitRole.Zombie)
                {
                    _zombieInstanceIds.Add(unit.gameObject.GetInstanceID());
                    continue;
                }
                _byInstanceId[unit.gameObject.GetInstanceID()] = unit;
                long key = KeyOf(unit);
                if (key != 0L && !_byKey.ContainsKey(key)) _byKey[key] = unit;
            }
        }

        public void Clear()
        {
            _byKey.Clear();
            _byInstanceId.Clear();
            _zombieInstanceIds.Clear();
        }

        public bool TryGet(long key, out Unit unit)
        {
            return _byKey.TryGetValue(key, out unit) && unit != null;
        }

        public bool TryGetByInstanceId(int instanceId, out Unit unit)
        {
            return _byInstanceId.TryGetValue(instanceId, out unit) && unit != null;
        }

        /// <summary>True while the instance id belongs to a live unit whose role is Zombie.</summary>
        public bool IsZombieInstance(int instanceId)
        {
            return _zombieInstanceIds.Contains(instanceId);
        }

        /// <summary>
        ///     The player is a fixed constant; every other unit hashes its persistent UnitId. The live roster
        ///     does not need to be refreshed for this: UnitId is authoritative even before the next Refresh.
        /// </summary>
        public static long KeyOf(Unit unit)
        {
            if (unit == null) return 0L;
            if (unit.Role == UnitRole.Player) return WantedKeys.PlayerUnit;

            string id = unit.UnitId;
            if (string.IsNullOrEmpty(id)) return WantedKeys.UnitKeyFromInstance(unit.gameObject.GetInstanceID());
            return WantedKeys.UnitKey(id);
        }
    }
}
