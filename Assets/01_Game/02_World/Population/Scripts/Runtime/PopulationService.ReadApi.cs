// PopulationService.ReadApi.cs
// Scope: the read-only lookup other systems use for a global PersonId. It decodes the city ordinal in O(1) and
// copies the row into a struct, so a dialogue/profile caller allocates nothing per call. No event is raised
// here and nothing is mutated; the population layer stays the owner of the record.

using UnityEngine;

namespace Zombera.World.Population
{
    public sealed partial class PopulationService
    {
        /// <summary>
        ///     Looks a person up by its global id. Returns false for <see cref="PopulationIds.NoPerson" />, an
        ///     ordinal no city occupies, or a local index that belongs to another record.
        /// </summary>
        public bool TryGetPerson(int personId, out PopulationPersonView view)
        {
            view = default;
            if (!TryResolvePerson(personId, out var city, out var personIndex)) return false;
            var store = city.Store;
            var homeHouse = store.HomeHouseId[personIndex];
            var houseId = homeHouse >= 0 && homeHouse < city.Houses.Count ? city.Houses[homeHouse].Id : null;
            var workHouse = store.WorkHouse[personIndex];
            var workHouseId = workHouse >= 0 && workHouse < city.Houses.Count ? city.Houses[workHouse].Id : null;
            var flags = store.Flags[personIndex];
            var wealth = city.HouseIndex != null ? city.HouseIndex.WealthOf(personIndex) : HouseholdWealth.Poor;
            view = new PopulationPersonView(personId, city.Id, city.Settlement.Name, houseId,
                store.HouseholdId[personIndex], BodyIdFor(city, store, personIndex),
                (PersonState)store.State[personIndex],
                (flags & (int)PersonFlags.Barricaded) != 0,
                (flags & (int)PersonFlags.DaytimeOccupant) != 0,
                new Vector2(store.X[personIndex], store.Z[personIndex]),
                (PersonOccupation)store.Occupation[personIndex], workHouseId, wealth);
            return true;
        }

        /// <summary>Decodes the ordinal and validates the row; the one path both read APIs share.</summary>
        private bool TryResolvePerson(int personId, out CityRuntime city, out int personIndex)
        {
            city = null;
            personIndex = -1;
            if (personId < 0) return false;
            var ordinal = PopulationIds.CityOrdinalOf(personId);
            if (ordinal < 0 || ordinal >= _cityByOrdinal.Length) return false;
            var candidate = _cityByOrdinal[ordinal];
            if (candidate == null) return false;
            var local = PopulationIds.LocalIndexOf(personId);
            if (local < 0 || local >= candidate.Store.PersonCount) return false;
            if (candidate.Store.PersonId[local] != personId) return false;
            city = candidate;
            personIndex = local;
            return true;
        }

        private string BodyIdFor(CityRuntime city, PopulationStore store, int personIndex)
        {
            if (_bodies == null || _bodies.Count <= 0) return null;
            var variant = personIndex < store.BodyId.Length ? store.BodyId[personIndex] : 0;
            var index = MaterializationPlanner.ResolveBodyIndex(variant, personIndex, _bodies.Count,
                city.PlannerSeed);
            return index >= 0 ? _bodies.BodyIdAt(index) : null;
        }
    }
}
