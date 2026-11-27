using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    public sealed class GenerationResult
    {
        public PopulationStore Store;
        public string SettlementId;
        public int Houses;
        public int ResidentialHouses;
        public int WorkplaceHouses;
        public int Households;
        public int Persons;
        public int Residents;
        public int DaytimeOccupants;
        public int BarricadedHouseholds;
        public int BarricadedPersons;
        public int MultiStoreyResidentialHouses;
        public float MeanFamilySize;

        /// <summary>Residential bedrooms counted from the plans (or the fallback rule), across all houses.</summary>
        public int Bedrooms;

        /// <summary>Bedroom count -> houses with that many bedrooms. Residential houses only.</summary>
        public SortedDictionary<int, int> BedroomHistogram = new();

        /// <summary>Houses whose archetype had no plan, so the storeys/footprint rule supplied the bedrooms.</summary>
        public int FallbackBedroomHouses;

        /// <summary>Distinct archetypes that used the fallback, in first-encounter order.</summary>
        public List<string> FallbackBedroomArchetypes = new();

        /// <summary>Apartment houses generated. Zero for every exported archetype today.</summary>
        public int ApartmentHouses;

        public int ApartmentBedroomSlots;

        /// <summary>Residential houses the player or a faction owns; they are counted but never seeded.</summary>
        public int OwnedResidentialHouses;

        /// <summary>Ordinal this city was generated with; packed into every <see cref="PopulationStore.PersonId" />.</summary>
        public int CityOrdinal;

        /// <summary>
        ///     True when the city would exceed the person-id packing (or the ordinal is out of range). The store
        ///     still holds the records generated before the limit, but the host must refuse to bootstrap it.
        /// </summary>
        public bool IdOverflow;

        /// <summary>
        ///     Derived police force of this city: station house indices and officer count. Empty when
        ///     <see cref="PolicePlacementOptions.Enabled" /> is false or the city has no station candidate.
        /// </summary>
        public PoliceCityReport Police;
    }

    /// <summary>
    ///     Deterministic resident generator, following the user's bedroom rule: a residential house holds one
    ///     household per bedroom, each bedroom one or two residents (60% chance of two for the main bedroom,
    ///     35% for the others). Bedrooms come from the interior plan through <see cref="HouseBedroomTable" />;
    ///     an archetype with no plan falls back to the old storeys/footprint count and is counted as fallback.
    ///     An <see cref="HouseKind.Apartment" /> house is units x bedrooms-per-unit bedrooms by the same rule.
    ///     Commercial / industrial / civic / city-core houses are workplaces only: they create no records, and
    ///     a share of the residents is assigned to them as daytime occupants, so the same person is home at
    ///     night and at work by day and is never counted twice. Each household's cell is drawn from the
    ///     density field (PLAN §2), so the record census falls off from the centre instead of mirroring the
    ///     exported house lots.
    /// </summary>
    public sealed class PopulationGenerator
    {
        public const int BodyVariants = 32;

        /// <summary>Share of non-barricaded residents that has a daytime workplace in this city.</summary>
        public const float WorkShare = 0.42f;

        /// <summary>Base chance that a household seals itself, before family size and distance weighting.</summary>
        public const float BarricadeBaseChance = 0.022f;

        /// <summary>Chance the storeys/footprint fallback adds an extra bedroom to a large house.</summary>
        public const float ExtraHouseholdChance = 0.15f;

        public const int MaxHouseholdsPerHouse = 8;
        public const float JobFloorAreaPerSlot = 45f;
        public const int MaxJobSlotsPerHouse = 120;
        public const float CellJitterMeters = 20f;

        public static GenerationResult Generate(int seed, in SettlementRecord settlement,
            IReadOnlyList<HouseRecord> houses, DensityField field, HouseBedroomTable bedrooms = null,
            int cityOrdinal = 0, PolicePlacementOptions policeOptions = null)
        {
            var result = new GenerationResult
            {
                Store = new PopulationStore(),
                SettlementId = settlement.Id,
                Houses = houses.Count,
                CityOrdinal = cityOrdinal
            };
            var store = result.Store;
            store.Field = field;
            store.Houses = houses as IList<HouseRecord>;
            store.CityOrdinal = cityOrdinal;
            if (!PopulationIds.IsCityOrdinal(cityOrdinal))
            {
                result.IdOverflow = true;
                return result;
            }

            var rng = new DeterministicRng(MixSeed(seed, settlement.Id));
            var cdf = new double[field.CellCount];
            var densityTotal = field.BuildCumulative(cdf);
            var slots = new List<int>(256);

            for (var houseIndex = 0; houseIndex < houses.Count; houseIndex++)
            {
                var house = houses[houseIndex];
                if (house.OwnedByPlayer && house.Residential)
                {
                    // An owned house is somebody's home already: no NPC family is seeded into it.
                    result.ResidentialHouses++;
                    if (house.Storeys > 1) result.MultiStoreyResidentialHouses++;
                    result.OwnedResidentialHouses++;
                    continue;
                }

                if (house.Kind == HouseKind.Apartment)
                {
                    AddApartmentHouse(store, rng, house, houseIndex, field, cdf, densityTotal, bedrooms, result);
                    continue;
                }

                if (!house.Residential)
                {
                    AddJobSlots(house, houseIndex, slots);
                    continue;
                }

                result.ResidentialHouses++;
                if (house.Storeys > 1) result.MultiStoreyResidentialHouses++;
                AddResidentialHouse(store, rng, house, houseIndex, field, cdf, densityTotal, bedrooms, result);
            }

            result.Residents = store.CountFlag((int)PersonFlags.Resident);
            result.WorkplaceHouses = CountWorkplaceHouses(houses);
            AssignDaytimeWork(store, rng, slots, result);
            // Seed-time owned houses hold no record at all: a street record whose density cell happened to fall
            // inside one is clamped out before the cell index is built.
            OwnedHouseExclusion.Apply(store, houses as IList<HouseRecord>);
            // Police placement is the last generation step and uses its own RNG stream, so no earlier draw moves.
            result.Police = PolicePlacement.Place(seed, settlement, houses, store, result.Residents, policeOptions,
                new int[store.PersonCount]);
            result.Persons = store.PersonCount;
            result.MeanFamilySize = result.Households == 0 ? 0f : result.Persons / (float)result.Households;
            store.BuildPeopleByCell(field.CellCount);
            return result;
        }

        /// <summary>One residential house: one household per bedroom, bedrooms from the plan or the fallback.</summary>
        private static void AddResidentialHouse(PopulationStore store, DeterministicRng rng, in HouseRecord house,
            int houseIndex, DensityField field, double[] cdf, double densityTotal, HouseBedroomTable table,
            GenerationResult result)
        {
            var bedroomCount = ResolveBedrooms(house, table, rng, out var usedFallback);
            RecordHouseBedrooms(store, houseIndex, bedroomCount);
            if (usedFallback) RecordFallback(result, house.Archetype);
            RecordBedrooms(result, bedroomCount);
            for (var bedroom = 0; bedroom < bedroomCount; bedroom++)
            {
                var members = HouseOccupancy.SampleBedroomResidents(rng, bedroom);
                AddHousehold(store, rng, house, houseIndex, field, cdf, densityTotal, members, result);
            }
        }

        /// <summary>An apartment building: units x bedrooms per unit, each bedroom one or two residents.</summary>
        private static void AddApartmentHouse(PopulationStore store, DeterministicRng rng, in HouseRecord house,
            int houseIndex, DensityField field, double[] cdf, double densityTotal, HouseBedroomTable table,
            GenerationResult result)
        {
            var profile = HouseOccupancy.ResolveApartment(house, table);
            RecordHouseBedrooms(store, houseIndex, profile.BedroomSlots);
            result.ApartmentHouses++;
            result.ResidentialHouses++;
            result.ApartmentBedroomSlots += profile.BedroomSlots;
            for (var unit = 0; unit < profile.Units; unit++)
            {
                for (var bedroom = 0; bedroom < profile.BedroomsPerUnit; bedroom++)
                {
                    var members = HouseOccupancy.SampleBedroomResidents(rng, bedroom);
                    AddHousehold(store, rng, house, houseIndex, field, cdf, densityTotal, members, result);
                }
            }
        }

        /// <summary>One household: contiguous member range, a summary, and a cell from the density field.</summary>
        private static void AddHousehold(PopulationStore store, DeterministicRng rng, in HouseRecord house,
            int houseIndex, DensityField field, double[] cdf, double densityTotal, int members,
            GenerationResult result)
        {
            if (result.IdOverflow) return;
            if (!PopulationIds.CanCompose(store.CityOrdinal, store.PersonCount + members - 1))
            {
                result.IdOverflow = true;
                return;
            }

            var barricaded = ShouldBarricade(rng, house, members, field);
            var cell = DensityField.SampleCell(cdf, densityTotal, rng);
            var centreX = field.CellCenterX(cell);
            var centreZ = field.CellCenterZ(cell);
            var start = store.PersonCount;
            var state = barricaded ? (int)PersonState.Sheltering : (int)PersonState.Alive;
            var flags = (int)PersonFlags.Resident | (barricaded ? (int)PersonFlags.Barricaded : 0);

            for (var m = 0; m < members; m++)
            {
                var x = centreX + rng.Range(-CellJitterMeters, CellJitterMeters);
                var z = centreZ + rng.Range(-CellJitterMeters, CellJitterMeters);
                store.AddPerson(PopulationIds.Compose(store.CityOrdinal, store.PersonCount), store.HouseholdCount,
                    houseIndex, rng.NextInt(BodyVariants) + 1, state, cell, x, z, 0f, flags);
            }

            var summary = barricaded ? (int)HouseholdState.Barricaded : (int)HouseholdState.Safe;
            store.AddHousehold(houseIndex, cell, start, members, barricaded, summary);
            result.Households++;
            if (!barricaded) return;
            result.BarricadedHouseholds++;
            result.BarricadedPersons += members;
        }

        private static void AssignDaytimeWork(PopulationStore store, DeterministicRng rng, List<int> slots,
            GenerationResult result)
        {
            if (slots.Count == 0) return;
            var candidates = new List<int>(result.Residents);
            for (var i = 0; i < store.PersonCount; i++)
                if ((store.Flags[i] & (int)PersonFlags.Barricaded) == 0) candidates.Add(i);

            var workers = (int)MathF.Round(candidates.Count * WorkShare);
            if (workers > slots.Count) workers = slots.Count;
            if (workers > candidates.Count) workers = candidates.Count;
            Shuffle(candidates, rng);
            Shuffle(slots, rng);
            for (var i = 0; i < workers; i++) store.SetWorkHouse(candidates[i], slots[i]);
            result.DaytimeOccupants = workers;
        }

        private static void AddJobSlots(in HouseRecord house, int houseIndex, List<int> slots)
        {
            var count = (int)MathF.Round(house.FloorArea / JobFloorAreaPerSlot);
            if (count < 1) count = 1;
            if (count > MaxJobSlotsPerHouse) count = MaxJobSlotsPerHouse;
            for (var i = 0; i < count; i++) slots.Add(houseIndex);
        }

        private static int CountWorkplaceHouses(IReadOnlyList<HouseRecord> houses)
        {
            var count = 0;
            for (var i = 0; i < houses.Count; i++)
                if (!houses[i].Residential) count++;
            return count;
        }

        /// <summary>Plan bedrooms when the archetype has a plan; otherwise today's storeys/footprint rule.</summary>
        private static int ResolveBedrooms(in HouseRecord house, HouseBedroomTable table, DeterministicRng rng,
            out bool usedFallback)
        {
            if (table != null && table.TryGetBedrooms(house.Archetype, out var planned))
            {
                usedFallback = false;
                return Math.Min(planned, HouseOccupancy.MaxBedroomsPerHouse);
            }

            usedFallback = true;
            return ResolveFallbackBedrooms(house, rng);
        }

        /// <summary>The pre-bedroom rule: one, plus per-storey rooms and a bonus for a large footprint.</summary>
        private static int ResolveFallbackBedrooms(in HouseRecord house, DeterministicRng rng)
        {
            var count = 1;
            if (house.Storeys > 1)
            {
                var perStorey = Math.Clamp((int)MathF.Round(house.Area / 120f), 1, 4);
                count += (house.Storeys - 1) * perStorey;
            }

            if (house.Area >= 150f && rng.Chance(ExtraHouseholdChance)) count++;
            return Math.Min(count, MaxHouseholdsPerHouse);
        }

        /// <summary>
        ///     Caches the resolved bedroom count on the shared house list (never saved; the plan/fallback already
        ///     determines it) so the wealth policy can divide the floor area by resident bedrooms without the
        ///     bedroom table. A read-only list simply keeps its 0 and the policy treats it as one bedroom.
        /// </summary>
        private static void RecordHouseBedrooms(PopulationStore store, int houseIndex, int bedrooms)
        {
            var houses = store.Houses;
            if (houses == null || houseIndex < 0 || houseIndex >= houses.Count) return;
            var house = houses[houseIndex];
            if (house.Bedrooms == bedrooms) return;
            house.Bedrooms = bedrooms;
            houses[houseIndex] = house;
        }

        private static void RecordFallback(GenerationResult result, string archetype)        {
            result.FallbackBedroomHouses++;
            var key = string.IsNullOrEmpty(archetype) ? "(none)" : archetype;
            if (!result.FallbackBedroomArchetypes.Contains(key)) result.FallbackBedroomArchetypes.Add(key);
        }

        private static void RecordBedrooms(GenerationResult result, int bedroomCount)
        {
            result.Bedrooms += bedroomCount;
            result.BedroomHistogram.TryGetValue(bedroomCount, out var houses);
            result.BedroomHistogram[bedroomCount] = houses + 1;
        }

        /// <summary>More likely for larger families and for houses far from the centre, as the brief asks.</summary>
        private static bool ShouldBarricade(DeterministicRng rng, in HouseRecord house, int members,
            DensityField field)
        {
            var dx = house.X - field.CenterX;
            var dz = house.Z - field.CenterZ;
            var ratio = (float)Math.Sqrt(dx * dx + dz * dz) / Math.Max(1f, field.Radius);
            if (ratio > 1.5f) ratio = 1.5f;
            var family = 1f + 0.25f * (members - 1);
            var outward = 0.6f + 0.8f * ratio;
            var chance = BarricadeBaseChance * family * outward;
            if (chance > 0.15f) chance = 0.15f;
            return rng.Chance(chance);
        }

        private static void Shuffle(List<int> values, DeterministicRng rng)
        {
            for (var i = values.Count - 1; i > 0; i--)
            {
                var j = rng.NextInt(i + 1);
                var swap = values[i];
                values[i] = values[j];
                values[j] = swap;
            }
        }

        /// <summary>Shared with <see cref="PolicePlacement" /> so the police stream is a sibling, not a new hash.</summary>
        internal static ulong MixSeed(int seed, string settlementId)
        {
            var value = (ulong)(uint)seed * 0xD6E8FEB86659FD93UL;
            var hash = 1469598103934665603UL;
            for (var i = 0; i < settlementId.Length; i++)
            {
                hash ^= settlementId[i];
                hash *= 1099511628211UL;
            }

            value ^= hash * 0xA24BAED4963EE407UL;
            return value == 0UL ? 1UL : value;
        }
    }
}
