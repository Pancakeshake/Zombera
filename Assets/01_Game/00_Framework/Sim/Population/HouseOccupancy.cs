using System;

namespace Zombera.World.Population
{
    /// <summary>How many flats one building holds. <see cref="BedroomSlots" /> is its total bedroom count.</summary>
    public readonly struct ApartmentProfile
    {
        public readonly int Units;
        public readonly int BedroomsPerUnit;

        public ApartmentProfile(int units, int bedroomsPerUnit)
        {
            Units = Math.Max(1, units);
            BedroomsPerUnit = Math.Max(1, bedroomsPerUnit);
        }

        public int BedroomSlots => Units * BedroomsPerUnit;
    }

    /// <summary>
    ///     The user's rule for residential occupancy: one household per bedroom, each bedroom holding one or
    ///     two residents, with the main bedroom twice as likely to hold two as a secondary one. Everything here
    ///     is pure arithmetic on the deterministic RNG, so the same seed always gives the same city.
    /// </summary>
    public static class HouseOccupancy
    {
        /// <summary>An apartment archetype starts with this; no exported archetype does today.</summary>
        public const string ApartmentArchetypePrefix = "Apartment_";

        /// <summary>A main bedroom holds two residents with this chance, otherwise one.</summary>
        public const float MainBedroomTwoResidentChance = 0.60f;

        /// <summary>Every other bedroom holds two residents with this chance, otherwise one.</summary>
        public const float OtherBedroomTwoResidentChance = 0.35f;

        /// <summary>Guard against a malformed plan table; no real residential plan is close to this.</summary>
        public const int MaxBedroomsPerHouse = 64;

        /// <summary>Bedrooms per flat when neither the house record nor the plan says otherwise.</summary>
        public const int DefaultApartmentBedroomsPerUnit = 2;

        /// <summary>Rough floor area of one flat, used only when the house record does not say how many units.</summary>
        public const float ApartmentUnitFloorArea = 60f;

        public const int MaxApartmentUnits = 40;

        /// <summary>1 or 2 residents for one bedroom. Index 0 is the main bedroom.</summary>
        public static int SampleBedroomResidents(DeterministicRng rng, int bedroomIndex)
        {
            var chance = bedroomIndex == 0 ? MainBedroomTwoResidentChance : OtherBedroomTwoResidentChance;
            return rng.Chance(chance) ? 2 : 1;
        }

        /// <summary>
        ///     Units and bedrooms per unit for an apartment house. Explicit fields win; otherwise the floor
        ///     area gives the unit count and the plan gives the bedrooms, defaulting to two.
        /// </summary>
        public static ApartmentProfile ResolveApartment(in HouseRecord house, HouseBedroomTable table)
        {
            var units = house.ApartmentUnits > 0 ? house.ApartmentUnits : DeriveUnits(house.FloorArea);
            var bedrooms = house.ApartmentBedroomsPerUnit;
            if (bedrooms <= 0) bedrooms = PlanBedroomsPerUnit(house.Archetype, table);
            return new ApartmentProfile(units, bedrooms);
        }

        private static int DeriveUnits(float floorArea)
        {
            var units = (int)MathF.Round(Math.Max(1f, floorArea) / ApartmentUnitFloorArea);
            return Math.Clamp(units, 1, MaxApartmentUnits);
        }

        private static int PlanBedroomsPerUnit(string archetype, HouseBedroomTable table)
        {
            return table != null && table.TryGetBedrooms(archetype, out var bedrooms)
                ? Math.Min(bedrooms, MaxBedroomsPerHouse)
                : DefaultApartmentBedroomsPerUnit;
        }
    }
}
