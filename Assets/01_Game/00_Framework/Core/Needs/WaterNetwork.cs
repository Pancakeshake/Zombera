// Water network: barrel and tank levels, rain fill, world taps after the shut-off, and buckets.
using System;
using System.Collections.Generic;

namespace Zombera.Needs
{
    public enum TapResult
    {
        Flowed = 0,
        NoMains = 1,
        NoTank = 2,
        TankEmpty = 3,
        NoPower = 4
    }

    public sealed class WaterNetwork
    {
        public const float BarrelCapacityL = 200f;
        public const float TankCapacityL = 1000f;
        public const float BarrelLitresPerHour = 4f;
        public const float TankLitresPerHour = 20f;

        private sealed class Vessel
        {
            public long Id;
            public string HouseKey;
            public float Capacity;
            public float Water;
        }

        private readonly Dictionary<long, Vessel> _barrels = new Dictionary<long, Vessel>();
        private readonly Dictionary<long, Vessel> _tanks = new Dictionary<long, Vessel>();
        private readonly Dictionary<long, string> _generators = new Dictionary<long, string>();
        private readonly IWaterPumpPower _pump;
        private double _lastHours;

        public WaterNetwork(IWaterPumpPower pump)
        {
            _pump = pump;
        }

        public void AddBarrel(long id, float capacity = BarrelCapacityL)
        {
            AddVessel(_barrels, id, string.Empty, capacity, BarrelCapacityL);
        }

        public void AddTank(long id, string houseKey, float capacity = TankCapacityL)
        {
            AddVessel(_tanks, id, houseKey, capacity, TankCapacityL);
        }

        public void AddGenerator(long id, string houseKey)
        {
            if (string.IsNullOrEmpty(houseKey))
            {
                return;
            }

            _generators[id] = houseKey;
        }

        public void Remove(long id)
        {
            _barrels.Remove(id);
            _tanks.Remove(id);
            _generators.Remove(id);
        }

        public float WaterOf(long id)
        {
            Vessel vessel;
            if (_barrels.TryGetValue(id, out vessel) || _tanks.TryGetValue(id, out vessel))
            {
                return vessel.Water;
            }

            return 0f;
        }

        public void AdvanceTo(double nowHours, float rain01)
        {
            if (nowHours < _lastHours)
            {
                _lastHours = nowHours;
                return;
            }

            var hours = nowHours - _lastHours;
            _lastHours = nowHours;
            if (hours <= 0d || rain01 <= 0f)
            {
                return;
            }

            var barrelLitres = (float)(BarrelLitresPerHour * hours * rain01);
            var tankLitres = (float)(TankLitresPerHour * hours * rain01);
            Fill(_barrels, barrelLitres);
            Fill(_tanks, tankLitres);
        }

        public TapResult TryDrawTap(string houseKey, float litres, int day, int shutoffDay)
        {
            if (string.IsNullOrEmpty(houseKey))
            {
                return TapResult.NoMains;
            }

            if (!ShutoffRules.IsOff(day, shutoffDay))
            {
                return TapResult.Flowed;
            }

            if (!HasGenerator(houseKey))
            {
                return TapResult.NoMains;
            }

            Vessel tank = null;
            var hasTank = false;
            foreach (var candidate in _tanks.Values)
            {
                if (!string.Equals(candidate.HouseKey, houseKey, StringComparison.Ordinal))
                {
                    continue;
                }

                hasTank = true;
                if (candidate.Water >= litres)
                {
                    tank = candidate;
                    break;
                }
            }

            if (tank == null)
            {
                return hasTank ? TapResult.TankEmpty : TapResult.NoTank;
            }

            // Check the tank first: a dry tank must never burn generator fuel.
            if (_pump == null || !_pump.TryPump(houseKey, litres))
            {
                return TapResult.NoPower;
            }

            tank.Water -= litres;
            if (tank.Water < 0f)
            {
                tank.Water = 0f;
            }

            return TapResult.Flowed;
        }

        public bool TryDrawBucket(long id, float litres)
        {
            if (litres <= 0f)
            {
                return false;
            }

            Vessel vessel;
            if (_barrels.TryGetValue(id, out vessel) || _tanks.TryGetValue(id, out vessel))
            {
                return Draw(in vessel, litres);
            }

            return false;
        }

        public WaterLevelSaveData[] ToSaveLevels()
        {
            var rows = new WaterLevelSaveData[_barrels.Count + _tanks.Count];
            var index = 0;
            foreach (var pair in _barrels)
            {
                rows[index] = new WaterLevelSaveData
                {
                    id = pair.Key,
                    houseKey = string.Empty,
                    water = pair.Value.Water
                };
                index++;
            }

            foreach (var pair in _tanks)
            {
                rows[index] = new WaterLevelSaveData
                {
                    id = pair.Key,
                    houseKey = pair.Value.HouseKey,
                    water = pair.Value.Water
                };
                index++;
            }

            return rows;
        }

        public void RestoreLevels(WaterLevelSaveData[] levels)
        {
            if (levels == null)
            {
                return;
            }

            for (var i = 0; i < levels.Length; i++)
            {
                var row = levels[i];
                if (row == null)
                {
                    continue;
                }

                Vessel vessel;
                if (!_barrels.TryGetValue(row.id, out vessel) && !_tanks.TryGetValue(row.id, out vessel))
                {
                    continue;
                }

                vessel.Water = Clamp(row.water, vessel.Capacity);
                if (string.IsNullOrEmpty(vessel.HouseKey) && !string.IsNullOrEmpty(row.houseKey))
                {
                    vessel.HouseKey = row.houseKey;
                }
            }
        }

        private static void AddVessel(
            Dictionary<long, Vessel> vessels,
            long id,
            string houseKey,
            float capacity,
            float defaultCapacity)
        {
            if (vessels.ContainsKey(id))
            {
                return;
            }

            vessels.Add(id, new Vessel
            {
                Id = id,
                HouseKey = houseKey ?? string.Empty,
                Capacity = capacity > 0f ? capacity : defaultCapacity
            });
        }

        private bool HasGenerator(string houseKey)
        {
            foreach (var candidate in _generators.Values)
            {
                if (string.Equals(candidate, houseKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void Fill(Dictionary<long, Vessel> vessels, float litres)
        {
            foreach (var vessel in vessels.Values)
            {
                var next = vessel.Water + litres;
                vessel.Water = next > vessel.Capacity ? vessel.Capacity : next;
            }
        }

        private static bool Draw(in Vessel vessel, float litres)
        {
            if (vessel == null || vessel.Water < litres)
            {
                return false;
            }

            vessel.Water -= litres;
            return true;
        }

        private static float Clamp(float value, float capacity)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > capacity ? capacity : value;
        }
    }
}
