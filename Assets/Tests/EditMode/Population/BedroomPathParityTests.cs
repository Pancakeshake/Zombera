using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The live host used to call <see cref="PopulationGenerator" /> without a bedroom table, so every
    ///     residential lot took the storeys/footprint fallback. These tests feed ONE house list through both
    ///     paths: the offline table (explicit archetype -> bedrooms) and the live rule (count the plan's room
    ///     names containing "Bedroom"), and pin the old no-table path as the counted fallback.
    /// </summary>
    [TestFixture]
    public sealed class BedroomPathParityTests
    {
        private const string BedroomToken = "Bedroom";
        private const string OneBedroomArchetype = "Residential_1_Bedroom_4x4";
        private const string TwoStoreyArchetype = "Residential_1_Bedroom_4x4_2";
        private const int ResidentialHouses = 12;

        [Test]
        public void LivePlanRoomsAndOfflineTableGenerateTheSameCity()
        {
            var houses = Houses();
            var offline = new HouseBedroomTable();
            offline.Add(OneBedroomArchetype, 1, OneBedroomArchetype + "_Plan");
            offline.Add(TwoStoreyArchetype, 1, TwoStoreyArchetype + "_Plan");

            var live = new HouseBedroomTable();
            AddFromRooms(live, OneBedroomArchetype, "Living Room", "Bedroom", "Kitchen");
            AddFromRooms(live, TwoStoreyArchetype, "Bedroom", "Bathroom", "Hall");

            var offlineResult = PopulationTestFixture.Generate(houses, offline);
            var liveResult = PopulationTestFixture.Generate(houses, live);

            Assert.That(offlineResult.FallbackBedroomHouses, Is.Zero);
            Assert.That(liveResult.FallbackBedroomHouses, Is.Zero);
            Assert.That(liveResult.Households, Is.EqualTo(offlineResult.Households));
            Assert.That(liveResult.Bedrooms, Is.EqualTo(offlineResult.Bedrooms));
            Assert.That(liveResult.Residents, Is.EqualTo(offlineResult.Residents));
            Assert.That(liveResult.Persons, Is.EqualTo(offlineResult.Persons));
            Assert.That(PopulationDeltaCodec.Compare(liveResult.Store, offlineResult.Store, out var difference),
                Is.Zero, difference);
        }

        [Test]
        public void WithoutATableTheFallbackAddsHouseholdsThePlanDoesNot()
        {
            var houses = Houses();
            var planned = new HouseBedroomTable();
            planned.Add(OneBedroomArchetype, 1, OneBedroomArchetype + "_Plan");
            planned.Add(TwoStoreyArchetype, 1, TwoStoreyArchetype + "_Plan");

            var plannedResult = PopulationTestFixture.Generate(houses, planned);
            var fallbackResult = PopulationTestFixture.Generate(houses, HouseBedroomTable.Empty);

            Assert.That(fallbackResult.FallbackBedroomHouses, Is.EqualTo(ResidentialHouses));
            Assert.That(fallbackResult.Households, Is.GreaterThan(plannedResult.Households),
                "a two-storey lot must not silently become a second bedroom");
            Assert.That(fallbackResult.Persons, Is.GreaterThan(plannedResult.Persons));
        }

        [Test]
        public void LiveRoomNameRuleIsCaseInsensitiveAndIgnoresOtherRooms()
        {
            var table = new HouseBedroomTable();

            AddFromRooms(table, OneBedroomArchetype, "bedroom", "BEDROOM 2", "Bedrooms");

            Assert.That(table.TryGetBedrooms(OneBedroomArchetype, out var bedrooms), Is.True);
            Assert.That(bedrooms, Is.EqualTo(3));
        }

        /// <summary>The staged source's rule: one bedroom per room name containing the token, any case.</summary>
        private static void AddFromRooms(HouseBedroomTable table, string archetype, params string[] rooms)
        {
            var bedrooms = 0;
            for (var i = 0; i < rooms.Length; i++)
                if (rooms[i].IndexOf(BedroomToken, StringComparison.OrdinalIgnoreCase) >= 0) bedrooms++;
            table.Add(archetype, bedrooms, archetype + "_Plan");
        }

        private static List<HouseRecord> Houses()
        {
            var houses = new List<HouseRecord>(ResidentialHouses + 2);
            for (var i = 0; i < ResidentialHouses; i++)
            {
                var twoStorey = i >= ResidentialHouses / 2;
                var archetype = twoStorey ? TwoStoreyArchetype : OneBedroomArchetype;
                var x = -100f + i * 20f;
                houses.Add(new HouseRecord
                {
                    Id = "house-" + i,
                    SettlementId = PopulationTestFixture.SettlementId,
                    Archetype = archetype,
                    Kind = HouseArchetypes.Classify(archetype),
                    X = x,
                    Z = 0f,
                    FootprintX = twoStorey ? 10f : 20f,
                    FootprintZ = 10f,
                    Storeys = twoStorey ? 2 : 1,
                    Registered = true
                });
            }

            houses.Add(Workplace("Commercial_Shop_6x4", 10f, 40f));
            houses.Add(Workplace("Industrial_Shed_10x8", 30f, 40f));
            return houses;
        }

        private static HouseRecord Workplace(string archetype, float x, float z)
        {
            return new HouseRecord
            {
                Id = archetype,
                SettlementId = PopulationTestFixture.SettlementId,
                Archetype = archetype,
                Kind = HouseArchetypes.Classify(archetype),
                X = x,
                Z = z,
                FootprintX = 18f,
                FootprintZ = 14f,
                Storeys = 1,
                Registered = true
            };
        }
    }
}
