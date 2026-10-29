// PopulationService.Bootstrap.cs
// Scope: building one CityRuntime for Bootstrap. Kept apart from the lifecycle file so the host stays under the
// repo's file-size limit. The city ordinal is supplied by the caller (the ordinal sort of the settlement ids);
// this file only refuses an ordinal or a record count that would overflow the packed global id.

using System.Collections.Generic;

namespace Zombera.World.Population
{
    public sealed partial class PopulationService
    {
        private void AddCityToWorld(SettlementRecord settlement, List<HouseRecord> houses,
            HouseBedroomTable bedrooms, int ordinal)
        {
            if (!PopulationIds.IsCityOrdinal(ordinal))
            {
                LogIdOverflowOnce(settlement.Id, ordinal, 0);
                return;
            }

            var field = DensityField.Build(settlement);
            var generation = PopulationGenerator.Generate(_seed, settlement, houses, field, bedrooms, ordinal);
            if (generation.IdOverflow)
            {
                LogIdOverflowOnce(settlement.Id, ordinal, generation.Store.PersonCount);
                return;
            }

            var baseline = PopulationGenerator.Generate(_seed, settlement, houses, field, bedrooms, ordinal).Store;
            var store = generation.Store;
            var city = new CityRuntime
            {
                Id = settlement.Id,
                Settlement = settlement,
                Field = field,
                Store = store,
                Baseline = baseline,
                Outbreak = new OutbreakStep(store, field, CitySeed(settlement.Id)),
                Zones = new MaterializationZones(store, field),
                Houses = houses,
                GenerationOwned = CaptureOwned(houses),
                Ordinal = ordinal,
                PlannerSeed = _seed + ordinal * 7919,
                Police = generation.Police
            };
            _cities.Add(city);
            _cityByOrdinal[ordinal] = city;
            AddPoliceCity(generation.Police);
            RegisterCityHouses(city);
            RegisterHouseReadIndex(city);
            RegisterOutbreakRegion(city);
        }

        private void ClearCityOrdinals()
        {
            System.Array.Clear(_cityByOrdinal, 0, _cityByOrdinal.Length);
            // The read API's rectangles are cleared with the ordinals they are keyed by, and the cached views
            // are invalidated so a new world never serves the previous world's counts.
            _outbreakRegions.Clear();
            // The stable-key lookup is cleared with the ordinals it was registered alongside.
            ClearHouseReadIndex();
            OnOutbreakCountsChanged();
        }

        /// <summary>
        ///     A city that cannot fit the packed person id is skipped, never given wrapping ids. Logged once per
        ///     bootstrap so a pathological world cannot flood the console.
        /// </summary>
        private void LogIdOverflowOnce(string cityId, int ordinal, int persons)
        {
            if (_loggedIdOverflow) return;
            _loggedIdOverflow = true;
            UnityEngine.Debug.LogError("[Population] refusing to bootstrap city '" + cityId + "' (ordinal " +
                                       ordinal + ", " + persons + " records): the global person id packs at most " +
                                       PopulationIds.CityOrdinalLimit + " cities x " +
                                       PopulationIds.LocalIndexLimit + " records.", this);
        }
    }
}
