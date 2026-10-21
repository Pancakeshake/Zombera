#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Regions;

#endregion

namespace Zombera.World.Simulation
{
    /// <summary>
    ///     Ceiling reconciliation for the abstract horde population.
    /// </summary>
    /// <remarks>
    ///     Split out of HordeManager.cs as a responsibility partial (AGENTS.md section 2) once the ceiling work
    ///     pushed that file over the 500-line limit. It owns exactly one invariant: a region's TOTAL abstract
    ///     population never exceeds <c>maxPopulationPerRegion</c>, which is declared with the other serialized
    ///     fields in the primary file.
    /// </remarks>
    public sealed partial class HordeManager
    {
        private bool _ceilingClampLogged;

        /// <summary>
        ///     Reconciles every region's TOTAL horde population back under <see cref="maxPopulationPerRegion" />.
        /// </summary>
        /// <remarks>
        ///     The damped growth step in the primary file cannot cross the ceiling while a horde stays put, and
        ///     migration now refuses a destination without headroom, so in practice this pass finds nothing to do.
        ///     It stays because those two are arguments and this is a guarantee: it is the one place that can state
        ///     "no region is over the ceiling" without depending on them. Idempotent by construction - a second
        ///     call finds every region at or under the ceiling and touches nothing.
        /// </remarks>
        private void EnforceRegionCeilings(IReadOnlyList<Region> regions)
        {
            var ceiling = Mathf.Max(1, maxPopulationPerRegion);

            for (var i = 0; i < regions.Count; i++)
            {
                var region = regions[i];

                if (region == null) continue;

                var total = CountPopulationInRegion(region.regionId);

                if (total <= ceiling) continue;

                TrimRegionPopulation(region.regionId, total - ceiling);
                LogCeilingClampOnce(region.regionId, total, ceiling);
            }
        }

        /// <summary>Takes <paramref name="excess" /> members out of the region's largest hordes first.</summary>
        private void TrimRegionPopulation(string regionId, int excess)
        {
            while (excess > 0)
            {
                var largest = FindLargestHordeInRegion(regionId);

                if (largest is not { population: > 0 }) return;

                var take = Mathf.Min(excess, largest.population);
                largest.population -= take;
                excess -= take;
            }
        }

        /// <summary>Logs the ceiling binding ONCE per session - not once per region, not once per tick.</summary>
        private void LogCeilingClampOnce(string regionId, int total, int ceiling)
        {
            if (_ceilingClampLogged) return;

            _ceilingClampLogged = true;

            Debug.Log("[HordeManager] Abstract population ceiling engaged: region " + regionId + " held " + total +
                      " zombies and was clamped to " + ceiling + " (maxPopulationPerRegion).", this);
        }
    }
}
