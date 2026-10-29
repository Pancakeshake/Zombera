// PopulationPersonView.cs
// Scope: the allocation-free read model other systems use to look a person up by global PersonId (the NPC
// dialogue chat keys its profiles on it). It is a copy of the row, not a live handle: the store may change
// underneath it on the next outbreak tick.

using UnityEngine;

namespace Zombera.World.Population
{
    /// <summary>One population record as read by another system. Field order matches the public contract.</summary>
    public readonly struct PopulationPersonView
    {
        public readonly int PersonId;
        public readonly string CityId;
        public readonly string CityName;

        /// <summary>The home house record's id string, or null when the record has no home.</summary>
        public readonly string HouseId;

        public readonly int HouseholdId;

        /// <summary>Body variant id the materialisers resolve for this record, or null when no catalog exists.</summary>
        public readonly string BodyId;

        public readonly PersonState State;
        public readonly bool Barricaded;
        public readonly bool IsDaytimeOccupant;
        public readonly Vector2 PositionXZ;

        /// <summary>Derived occupation; <see cref="PersonOccupation.Police" /> for a police officer.</summary>
        public readonly PersonOccupation Occupation;

        /// <summary>The workplace house id, or null. For an officer this is the station house.</summary>
        public readonly string WorkHouseId;

        /// <summary>
        ///     Derived household wealth tier (approved D5). Read from the home record + the household's stable
        ///     seed; a person with no home is always <see cref="HouseholdWealth.Poor" />.
        /// </summary>
        public readonly HouseholdWealth Wealth;

        public PopulationPersonView(int personId, string cityId, string cityName, string houseId, int householdId,
            string bodyId, PersonState state, bool barricaded, bool isDaytimeOccupant, Vector2 positionXZ,
            PersonOccupation occupation = PersonOccupation.None, string workHouseId = null,
            HouseholdWealth wealth = HouseholdWealth.Poor)
        {
            PersonId = personId;
            CityId = cityId;
            CityName = cityName;
            HouseId = houseId;
            HouseholdId = householdId;
            BodyId = bodyId;
            State = state;
            Barricaded = barricaded;
            IsDaytimeOccupant = isDaytimeOccupant;
            PositionXZ = positionXZ;
            Occupation = occupation;
            WorkHouseId = workHouseId;
            Wealth = wealth;
        }
    }
}
