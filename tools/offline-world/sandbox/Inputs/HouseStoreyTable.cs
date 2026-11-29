// HouseStoreyTable.cs — archetype -> plan shape, read from the live HousePlanAsset YAML by
// data\Generate-ArchetypeStoreys.ps1 and loaded behind `--storeys data` / `--footprint plan`.
//
// WHY IT IS NOT THE DEFAULT: every residential archetype used by seed 1 has one storey (data file,
// seed1Coverage.residentialStoreys = { "1": 30 }), so feeding this table in cannot change a residential
// household count. The persons gap is the bedroom-table/fallback path, not storeys. The table stays opt-in
// so the seed-1 golden is untouched, and it exists to prove that claim and to keep the live values
// recorded for any future multi-storey archetype.
//
// The footprint is the second thing the same assets carry, and it matters to the fallback rule: live uses
// HouseInstance.WorldBounds.size, which is plan width x cellSize by depth x cellSize, while the recorded
// layout's placedBounds include roof overhangs. For a 4x4 that is 144 m² (live) against ~159 m² (placed),
// i.e. the two sides of the fallback's 150 m² "large lot" test.

using System;
using System.Collections.Generic;

namespace Zombera.Sandbox.Inputs
{
    /// <summary>The plan facts one archetype carries: storey count and the plan-cell footprint in metres.</summary>
    internal readonly struct HousePlanFacts
    {
        public readonly int Storeys;
        public readonly float WidthMeters;
        public readonly float DepthMeters;

        public HousePlanFacts(int storeys, float widthMeters, float depthMeters)
        {
            Storeys = storeys;
            WidthMeters = widthMeters;
            DepthMeters = depthMeters;
        }
    }

    internal sealed class HouseStoreyTable
    {
        private readonly Dictionary<string, HousePlanFacts> _byArchetype = new(StringComparer.Ordinal);

        public int Count => _byArchetype.Count;

        /// <summary>Adds or replaces an entry. A blank archetype or a storey count below 1 is ignored.</summary>
        public void Add(string archetype, int storeys, float widthMeters, float depthMeters)
        {
            if (string.IsNullOrEmpty(archetype) || storeys < 1) return;
            _byArchetype[archetype] = new HousePlanFacts(storeys, widthMeters, depthMeters);
        }

        public bool TryGetStoreys(string archetype, out int storeys)
        {
            if (!string.IsNullOrEmpty(archetype) && _byArchetype.TryGetValue(archetype, out var facts))
            {
                storeys = facts.Storeys;
                return true;
            }

            storeys = 0;
            return false;
        }

        /// <summary>Plan-cell XZ footprint in metres; false when the archetype has no plan or no usable size.</summary>
        public bool TryGetFootprint(string archetype, out float widthMeters, out float depthMeters)
        {
            widthMeters = 0f;
            depthMeters = 0f;
            if (string.IsNullOrEmpty(archetype) || !_byArchetype.TryGetValue(archetype, out var facts)) return false;
            if (facts.WidthMeters < 2f || facts.DepthMeters < 2f) return false;
            widthMeters = facts.WidthMeters;
            depthMeters = facts.DepthMeters;
            return true;
        }
    }
}
