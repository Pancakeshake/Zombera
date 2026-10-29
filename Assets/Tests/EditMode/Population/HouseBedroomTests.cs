using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The user's occupancy rule: one household per bedroom, each bedroom one or two residents (main
    ///     bedroom 60% chance of two, other bedrooms 35%). Bedrooms come from the plan table, the storeys /
    ///     footprint rule is the counted fallback, and the apartment hook is the same rule over units.
    /// </summary>
    [TestFixture]
    public sealed class HouseBedroomTests
    {
        private const string PlanArchetype = "Residential_Plan_Three";

        [Test]
        public void APlanSetsOneHouseholdPerBedroomWithOneOrTwoResidentsEach()
        {
            var houses = new List<HouseRecord> { House(PlanArchetype) };
            var table = new HouseBedroomTable();
            table.Add(PlanArchetype, 3, PlanArchetype + "_Plan");

            var result = PopulationTestFixture.Generate(houses, table);

            Assert.That(result.Households, Is.EqualTo(3), "one household per bedroom");
            Assert.That(result.Residents, Is.InRange(3, 6));
            Assert.That(result.FallbackBedroomHouses, Is.Zero);
            Assert.That(result.Bedrooms, Is.EqualTo(3));
            Assert.That(result.BedroomHistogram[3], Is.EqualTo(1));
            AssertEveryHouseholdHasOneOrTwoMembers(result.Store);
        }

        [Test]
        public void AMainBedroomIsMoreOftenDoubleOccupiedThanASecondaryOne()
        {
            var houses = new List<HouseRecord>(160);
            for (var i = 0; i < houses.Capacity; i++) houses.Add(House(PlanArchetype, id: "house-" + i));
            var table = new HouseBedroomTable();
            table.Add(PlanArchetype, 2, PlanArchetype + "_Plan");

            var result = PopulationTestFixture.Generate(houses, table);
            var store = result.Store;
            var mainDoubles = 0;
            var otherDoubles = 0;
            for (var house = 0; house < houses.Count; house++)
            {
                mainDoubles += store.MemberCount[house * 2] == 2 ? 1 : 0;
                otherDoubles += store.MemberCount[house * 2 + 1] == 2 ? 1 : 0;
            }

            Assert.That(mainDoubles, Is.GreaterThan(otherDoubles),
                "main bedrooms should be two-person more often than secondary bedrooms");
            Assert.That(result.Households, Is.EqualTo(houses.Count * 2));
        }

        [Test]
        public void HousesWithoutAPlanUseTheCountedFallbackAndStillGetResidents()
        {
            var houses = PopulationTestFixture.Houses();
            var result = PopulationTestFixture.Generate(houses, HouseBedroomTable.Empty);

            Assert.That(result.FallbackBedroomHouses, Is.EqualTo(PopulationTestFixture.ResidentialHouseCount));
            Assert.That(result.FallbackBedroomArchetypes, Does.Contain("Residential_House"));
            Assert.That(result.BedroomHistogram.Count, Is.GreaterThan(0));
            Assert.That(result.Households, Is.GreaterThanOrEqualTo(PopulationTestFixture.ResidentialHouseCount));
            AssertEveryHouseholdHasOneOrTwoMembers(result.Store);
        }

        [Test]
        public void AnEmptyPlanCountsAsMissingSoTheFallbackKeepsTheHouseOccupied()
        {
            var table = new HouseBedroomTable();
            table.Add("Residential_1_Bedroom_4x4", 0, "Residential_1_Bedroom_4x4_Plan");

            var result = PopulationTestFixture.Generate(
                new List<HouseRecord> { House("Residential_1_Bedroom_4x4") }, table);

            Assert.That(result.Households, Is.GreaterThanOrEqualTo(1));
            Assert.That(result.FallbackBedroomHouses, Is.EqualTo(1));
        }

        [Test]
        public void ApartmentIsItsOwnKindAndNoExportedArchetypeIsOne()
        {
            Assert.That(HouseArchetypes.Classify("Apartment_Tower_8x8"), Is.EqualTo(HouseKind.Apartment));
            Assert.That(HouseArchetypes.IsResidential(HouseKind.Apartment), Is.True);
            Assert.That(HouseArchetypes.KindName(HouseKind.Apartment), Is.EqualTo("apartment"));

            var exported = new[]
            {
                "Residential_1_Bedroom_4x4_5", "Commercial_Shop_6x4", "Industrial_Shed_5x3",
                "CityCore_SkyScraper_6x4", "Hospital_1_Bedroom_27x4"
            };
            for (var i = 0; i < exported.Length; i++)
                Assert.That(HouseArchetypes.Classify(exported[i]), Is.Not.EqualTo(HouseKind.Apartment),
                    exported[i]);
        }

        [Test]
        public void ApartmentResidentsAreUnitsTimesBedroomsTimesOneOrTwo()
        {
            var house = House("Apartment_Tower_8x8", storeys: 4);
            house.Kind = HouseKind.Apartment;
            house.ApartmentUnits = 5;
            house.ApartmentBedroomsPerUnit = 3;

            var result = PopulationTestFixture.Generate(new List<HouseRecord> { house });

            Assert.That(result.ApartmentHouses, Is.EqualTo(1));
            Assert.That(result.ApartmentBedroomSlots, Is.EqualTo(15));
            Assert.That(result.Households, Is.EqualTo(15), "one household per unit-bedroom");
            Assert.That(result.Residents, Is.InRange(15, 30));
            AssertEveryHouseholdHasOneOrTwoMembers(result.Store);
        }

        [Test]
        public void ApartmentUnitsFallBackToFloorAreaWhenTheRecordHasNoCount()
        {
            var house = House("Apartment_Tower_8x8", storeys: 4);
            house.Kind = HouseKind.Apartment;
            house.FootprintX = 8f;
            house.FootprintZ = 8f;
            house.ApartmentUnits = 0;
            house.ApartmentBedroomsPerUnit = 0;

            var profile = HouseOccupancy.ResolveApartment(house, HouseBedroomTable.Empty);

            Assert.That(profile.Units, Is.EqualTo(4), "4 storeys x 8 x 8 m / 60 m2 per unit");
            Assert.That(profile.BedroomsPerUnit, Is.EqualTo(2));
            Assert.That(profile.BedroomSlots, Is.EqualTo(8));
        }

        private static HouseRecord House(string archetype, int storeys = 1, string id = null)
        {
            return new HouseRecord
            {
                Id = id ?? "house-0",
                SettlementId = PopulationTestFixture.SettlementId,
                Archetype = archetype,
                Kind = HouseArchetypes.Classify(archetype),
                X = 10f,
                Z = 10f,
                FootprintX = 12f,
                FootprintZ = 10f,
                Storeys = storeys,
                Registered = true
            };
        }

        private static void AssertEveryHouseholdHasOneOrTwoMembers(PopulationStore store)
        {
            for (var household = 0; household < store.HouseholdCount; household++)
                Assert.That(store.MemberCount[household], Is.InRange(1, 2),
                    "household " + household + " residents");
        }
    }
}
