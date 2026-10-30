using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    /// <summary>One line of the sandbox's residents-final.ndjson (only the S6 columns).</summary>
    internal sealed class SandboxResidentRow
    {
        public string StableKey { get; set; }
        public int Residents { get; set; }
        public int Living { get; set; }
    }

    internal sealed class SandboxHouse
    {
        public SandboxHouse(string stableKey, int residents, int living, int basePersonId)
        {
            StableKey = stableKey;
            Residents = residents;
            Living = living;
            BasePersonId = basePersonId;
        }

        public string StableKey { get; }
        public int Residents { get; }
        public int Living { get; }
        public int BasePersonId { get; }
    }

    /// <summary>
    /// Real sandbox residency as an <see cref="IHouseResidency"/>: each house gets synthetic person
    /// ids, of which the first <c>living</c> are alive. That lets the existing
    /// AllResidentsDeadOrTurned seam answer D4 from the snapshot's counts without touching Core.
    /// </summary>
    internal sealed class SandboxResidency : IHouseResidency
    {
        private readonly Dictionary<string, SandboxHouse> _byKey =
            new Dictionary<string, SandboxHouse>(StringComparer.Ordinal);
        private readonly List<SandboxHouse> _houses = new List<SandboxHouse>();
        private readonly HashSet<int> _people = new HashSet<int>();
        private readonly HashSet<int> _alive = new HashSet<int>();
        private int _nextPersonId = 1;

        public IReadOnlyList<SandboxHouse> Houses { get { return _houses; } }

        public static SandboxResidency Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("resident snapshot not found", path);
            }

            var residency = new SandboxResidency();
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            foreach (var line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var row = JsonSerializer.Deserialize<SandboxResidentRow>(line, options);
                residency.Add(row);
            }

            return residency;
        }

        public int CopyResidentsByStableKey(string stableKey, int[] buffer)
        {
            if (stableKey == null || !_byKey.TryGetValue(stableKey, out var house))
            {
                return 0;
            }

            if (buffer != null)
            {
                var count = Math.Min(house.Residents, buffer.Length);
                for (var i = 0; i < count; i++)
                {
                    buffer[i] = house.BasePersonId + i;
                }
            }

            return house.Residents;
        }

        public bool TryGetPersonAlive(int personId, out bool aliveHuman)
        {
            aliveHuman = false;
            if (!_people.Contains(personId))
            {
                return false;
            }

            aliveHuman = _alive.Contains(personId);
            return true;
        }

        public bool TryGetHouseWealth(string stableKey, out int tier0to3)
        {
            tier0to3 = 0;
            return false;
        }

        public bool AllResidentsDeadOrTurned(string stableKey)
        {
            if (stableKey == null || !_byKey.TryGetValue(stableKey, out var house))
            {
                return true;
            }

            if (house.Residents == 0)
            {
                return true;
            }

            var buffer = new int[house.Residents];
            var count = CopyResidentsByStableKey(stableKey, buffer);
            for (var i = 0; i < count && i < buffer.Length; i++)
            {
                if (TryGetPersonAlive(buffer[i], out var alive) && alive)
                {
                    return false;
                }
            }

            return true;
        }

        private void Add(SandboxResidentRow row)
        {
            if (row == null || string.IsNullOrEmpty(row.StableKey) ||
                _byKey.ContainsKey(row.StableKey))
            {
                return;
            }

            var house = new SandboxHouse(
                row.StableKey,
                row.Residents,
                row.Living,
                _nextPersonId);
            _nextPersonId += row.Residents;
            _byKey.Add(row.StableKey, house);
            _houses.Add(house);
            for (var i = 0; i < row.Residents; i++)
            {
                var personId = house.BasePersonId + i;
                _people.Add(personId);
                if (i < row.Living)
                {
                    _alive.Add(personId);
                }
            }
        }
    }
}
