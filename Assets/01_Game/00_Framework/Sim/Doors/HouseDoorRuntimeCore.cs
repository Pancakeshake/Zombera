// HouseDoorRuntimeCore.cs — Pure Step 8 Door & Barricade runtime core inside Zombera.Sim
// (noEngineReferences: true). Owns lock/barricade HP, traversal rules, and zombie door breaching.

using System;
using System.Collections.Generic;
using Zombera.Interiors;

namespace Zombera.Sim.Doors
{
    public enum DoorBreachState
    {
        Intact = 0,
        Barricaded = 1,
        Damaged = 2,
        Breached = 3
    }

    public sealed class SimDoorRecord
    {
        public int HouseId;
        public int DoorIndex;
        public SimVec3 Position;
        public bool IsOpen;
        public bool IsLocked;
        public float BarricadeHp;
        public float MaxBarricadeHp;
        public DoorBreachState BreachState;
    }

    public sealed class HouseDoorRuntimeCore
    {
        private readonly HouseDoorStateStore _store;
        private readonly Dictionary<long, SimDoorRecord> _doors = new Dictionary<long, SimDoorRecord>(64);
        private readonly List<SimDoorRecord> _doorList = new List<SimDoorRecord>(64);

        public HouseDoorRuntimeCore(HouseDoorStateStore store = null)
        {
            _store = store ?? new HouseDoorStateStore();
        }

        public HouseDoorStateStore StateStore => _store;
        public IReadOnlyList<SimDoorRecord> Doors => _doorList;

        public SimDoorRecord RegisterDoor(int houseId, string stableKey, int doorIndex, SimVec3 pos,
            bool barricaded = false, float barricadeHp = 100f)
        {
            var key = DoorKey(houseId, doorIndex);
            if (_doors.TryGetValue(key, out var existing)) return existing;

            if (!string.IsNullOrEmpty(stableKey)) _store.OnHouseRegistered(houseId, stableKey);
            var open = _store.IsOpen(houseId, doorIndex);
            var rec = new SimDoorRecord
            {
                HouseId = houseId,
                DoorIndex = doorIndex,
                Position = pos,
                IsOpen = open && !barricaded,
                IsLocked = barricaded,
                BarricadeHp = barricaded ? SimMath.Max(1f, barricadeHp) : 0f,
                MaxBarricadeHp = SimMath.Max(1f, barricadeHp),
                BreachState = barricaded ? DoorBreachState.Barricaded : DoorBreachState.Intact
            };
            _doors[key] = rec;
            _doorList.Add(rec);
            return rec;
        }

        public bool CanTraverse(int houseId, int doorIndex, bool isZombie)
        {
            if (!_doors.TryGetValue(DoorKey(houseId, doorIndex), out var d)) return true;
            if (d.BreachState == DoorBreachState.Breached || d.IsOpen) return true;
            if (isZombie) return false;
            return !d.IsLocked && d.BarricadeHp <= 0f;
        }

        public bool SetBarricaded(int houseId, int doorIndex, bool barricaded, float hp, long tick, ISimIntentSink intents)
        {
            if (!_doors.TryGetValue(DoorKey(houseId, doorIndex), out var d)) return false;
            if (barricaded)
            {
                d.IsOpen = false;
                d.IsLocked = true;
                d.BarricadeHp = SimMath.Max(10f, hp);
                d.MaxBarricadeHp = d.BarricadeHp;
                d.BreachState = DoorBreachState.Barricaded;
                _store.SetOpen(houseId, doorIndex, false);
            }
            else
            {
                d.IsLocked = false;
                d.BarricadeHp = 0f;
                d.BreachState = DoorBreachState.Intact;
            }
            intents?.Emit(new SimIntent(tick, SimIntentKind.DoorToggle, SimId.None, new SimId(houseId),
                d.Position, d.BarricadeHp, barricaded ? "door_barricade" : "door_unbarricade"));
            return true;
        }

        /// <summary>Applies zombie melee damage against a closed/barricaded door; returns true on breach.</summary>
        public bool ApplyBreachDamage(int houseId, int doorIndex, float damage, SimId attackerId,
            long tick, ISimIntentSink intents)
        {
            if (!_doors.TryGetValue(DoorKey(houseId, doorIndex), out var d)) return false;
            if (d.BreachState == DoorBreachState.Breached) return true;

            d.BarricadeHp = SimMath.Max(0f, d.BarricadeHp - SimMath.Max(0f, damage));
            if (d.BarricadeHp <= 0f)
            {
                d.IsOpen = true;
                d.IsLocked = false;
                d.BreachState = DoorBreachState.Breached;
                _store.SetOpen(houseId, doorIndex, true);
                intents?.Emit(new SimIntent(tick, SimIntentKind.DoorBreach, attackerId, new SimId(houseId),
                    d.Position, 0f, "door_breached"));
                return true;
            }

            d.BreachState = DoorBreachState.Damaged;
            intents?.Emit(new SimIntent(tick, SimIntentKind.DoorBreach, attackerId, new SimId(houseId),
                d.Position, d.BarricadeHp, "door_damaged"));
            return false;
        }

        public SimDoorRecord FindNearestBarricaded(SimVec3 pos, float maxRadius)
        {
            var bestD2 = maxRadius * maxRadius;
            SimDoorRecord best = null;
            for (var i = 0; i < _doorList.Count; i++)
            {
                var d = _doorList[i];
                if (d.BreachState == DoorBreachState.Breached || d.IsOpen) continue;
                var d2 = SimVec3.SqrDistanceXZ(pos, d.Position);
                if (d2 <= bestD2)
                {
                    bestD2 = d2;
                    best = d;
                }
            }
            return best;
        }

        public static long DoorKey(int houseId, int doorIndex) => ((long)houseId << 16) | (uint)(doorIndex & 0xFFFF);
    }
}
