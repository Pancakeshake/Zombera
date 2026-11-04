// One census resident: the generated profile plus the house facts the runs need (door position, kind).
using System;
using System.Collections.Generic;
using Zombera.Social;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.NpcDialogueLab.Lab.Data
{
    public sealed class CensusPerson
    {
        public int PersonId;
        public NpcProfile Profile;
        public int HouseIndex;
        public double DoorX;
        public double DoorZ;
        public NpcHouseKind Kind;
    }

    public sealed class CensusPopulation
    {
        public const ulong WorldSeed = 1UL;

        public List<CensusPerson> Persons;
        public List<HouseRow> Houses;

        public static CensusPopulation Build(string housesPath)
        {
            List<HouseRow> houses = CityHouses.Load(housesPath);
            var names = new NamePoolSet(CharacterCreatorRandomNamePools.Male, CharacterCreatorRandomNamePools.Female);
            var persons = new List<CensusPerson>(houses.Count * 2);

            for (int i = 0; i < houses.Count; i++)
            {
                HouseRow house = houses[i];
                ulong houseSeed = SocialHash.Seed(WorldSeed, i);
                int residents = 1 + (int)(houseSeed & 1UL);
                for (int r = 0; r < residents; r++)
                {
                    persons.Add(GeneratePerson(house, r, residents, names));
                }
            }

            return new CensusPopulation { Persons = persons, Houses = houses };
        }

        /// <summary>Nearest people by door distance to a fixed point; ties break on person id.</summary>
        public List<CensusPerson> Nearest(double x, double z, int count)
        {
            var ordered = new List<CensusPerson>(Persons);
            ordered.Sort((left, right) =>
            {
                double leftDistance = Squared(left.DoorX - x, left.DoorZ - z);
                double rightDistance = Squared(right.DoorX - x, right.DoorZ - z);
                int byDistance = leftDistance.CompareTo(rightDistance);
                return byDistance != 0 ? byDistance : left.PersonId.CompareTo(right.PersonId);
            });

            if (count < ordered.Count)
            {
                ordered.RemoveRange(count, ordered.Count - count);
            }

            return ordered;
        }

        private static double Squared(double dx, double dz)
        {
            return dx * dx + dz * dz;
        }

        private static CensusPerson GeneratePerson(HouseRow house, int residentIndex, int residentCount, NamePoolSet names)
        {
            ulong seed = SocialHash.Seed(SocialHash.Seed(WorldSeed, house.Index), residentIndex);
            bool female = ((seed >> 1) & 1UL) != 0UL;
            int personId = house.Index * 2 + residentIndex;

            var inputs = new NpcSeedInputs
            {
                Seed = seed,
                BodyId = female ? "HumanFemale_Census" : "HumanMale_Census",
                HouseKind = house.Kind,
                Storeys = house.Storeys,
                WorkKind = ((seed >> 2) % 5UL) == 0UL ? NpcWorkKind.Retiree : NpcWorkKind.Resident,
                HouseholdSize = residentCount,
                HomePlace = string.IsNullOrEmpty(house.SettlementId) ? "Unknown" : house.SettlementId,
                SeedSource = "population",
                PersonId = personId
            };

            NpcProfile profile = NpcProfileGenerator.Generate(inputs, names);
            return new CensusPerson
            {
                PersonId = personId,
                Profile = profile,
                HouseIndex = house.Index,
                DoorX = house.DoorX,
                DoorZ = house.DoorZ,
                Kind = house.Kind
            };
        }
    }
}
