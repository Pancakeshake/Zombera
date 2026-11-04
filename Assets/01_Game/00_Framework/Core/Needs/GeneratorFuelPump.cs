// Generator fuel book per house: one fuel unit moves 50 litres; a refused pump spends nothing.
using System;
using System.Collections.Generic;

namespace Zombera.Needs
{
    public sealed class GeneratorFuelPump : IWaterPumpPower
    {
        public const float LitresPerFuel = 50f;

        private readonly Dictionary<string, float> _fuelByHouse =
            new Dictionary<string, float>(StringComparer.Ordinal);

        public event Action<string, float> PumpRan;

        public void AddFuel(string houseKey, int units)
        {
            if (string.IsNullOrEmpty(houseKey) || units <= 0)
            {
                return;
            }

            float fuel;
            _fuelByHouse.TryGetValue(houseKey, out fuel);
            _fuelByHouse[houseKey] = fuel + units;
        }

        public float FuelOf(string houseKey)
        {
            if (string.IsNullOrEmpty(houseKey))
            {
                return 0f;
            }

            float fuel;
            return _fuelByHouse.TryGetValue(houseKey, out fuel) ? fuel : 0f;
        }

        public bool TryPump(string houseKey, float litres)
        {
            if (string.IsNullOrEmpty(houseKey) || litres < 0f || float.IsNaN(litres))
            {
                return false;
            }

            if (litres <= 0f)
            {
                return true;
            }

            var needed = litres / LitresPerFuel;
            float fuel;
            if (!_fuelByHouse.TryGetValue(houseKey, out fuel) || fuel < needed)
            {
                return false;
            }

            _fuelByHouse[houseKey] = fuel - needed;
            var handler = PumpRan;
            if (handler != null)
            {
                handler(houseKey, litres);
            }

            return true;
        }

        public WaterFuelSaveData[] ToSave()
        {
            var rows = new WaterFuelSaveData[_fuelByHouse.Count];
            var index = 0;
            foreach (var pair in _fuelByHouse)
            {
                rows[index] = new WaterFuelSaveData { houseKey = pair.Key, units = pair.Value };
                index++;
            }

            return rows;
        }

        public void Restore(WaterFuelSaveData[] rows)
        {
            if (rows == null)
            {
                return;
            }

            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row == null || string.IsNullOrEmpty(row.houseKey))
                {
                    continue;
                }

                _fuelByHouse[row.houseKey] = row.units < 0f ? 0f : row.units;
            }
        }
    }
}
