using System.Collections.Generic;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     Small synthetic city shared by the population tests: 64 residential lots and 12 workplaces inside
    ///     a 500 x 500 m settlement, so a few hundred records are enough to exercise every branch. Fast on
    ///     purpose; the offline project links this file together with the model.
    /// </summary>
    internal static class PopulationTestFixture
    {
        public const int Seed = 4242;
        public const string SettlementId = "test-city";
        public const int ResidentialHouseCount = 64;
        public const int WorkplaceHouseCount = 12;

        public static SettlementRecord Settlement()
        {
            return new SettlementRecord
            {
                Id = SettlementId,
                Name = "Test City",
                Named = true,
                RoadKey = 1,
                CenterX = 0f,
                CenterZ = 0f,
                HalfExtentX = 250f,
                HalfExtentZ = 250f
            };
        }

        public static List<HouseRecord> Houses()
        {
            var houses = new List<HouseRecord>(ResidentialHouseCount + WorkplaceHouseCount);
            for (var i = 0; i < ResidentialHouseCount; i++)
            {
                var x = -175f + i % 8 * 50f;
                var z = -175f + i / 8 * 50f;
                houses.Add(new HouseRecord
                {
                    Id = "house-" + i,
                    SettlementId = SettlementId,
                    Archetype = "Residential_House",
                    Kind = HouseKind.Residential,
                    X = x,
                    Z = z,
                    DoorX = x,
                    DoorZ = z + 5f,
                    FootprintX = 12f,
                    FootprintZ = 10f,
                    Storeys = 1 + i % 3,
                    Registered = true
                });
            }

            for (var i = 0; i < WorkplaceHouseCount; i++)
            {
                var x = -125f + i % 4 * 70f;
                var z = -100f + i / 4 * 80f;
                houses.Add(new HouseRecord
                {
                    Id = "work-" + i,
                    SettlementId = SettlementId,
                    Archetype = "Commercial_Shop_6x4",
                    Kind = HouseKind.Commercial,
                    X = x,
                    Z = z,
                    DoorX = x,
                    DoorZ = z + 7f,
                    FootprintX = 18f,
                    FootprintZ = 14f,
                    Storeys = 1,
                    Registered = true
                });
            }

            return houses;
        }

        public static DensityField Field()
        {
            return DensityField.Build(Settlement());
        }

        public static GenerationResult Generate(IReadOnlyList<HouseRecord> houses)
        {
            return Generate(houses, null);
        }

        public static GenerationResult Generate(IReadOnlyList<HouseRecord> houses, HouseBedroomTable bedrooms,
            int cityOrdinal = 0)
        {
            return PopulationGenerator.Generate(Seed, Settlement(), houses, Field(), bedrooms, cityOrdinal);
        }

        /// <summary>Runs outbreak ticks from day 1 at 120 ticks per in-game day and returns the last tick time.</summary>
        public static float RunTicks(OutbreakStep step, int ticks, int ticksPerDay)
        {
            var now = 0f;
            for (var tick = 0; tick < ticks; tick++)
            {
                var day = 1 + tick / ticksPerDay;
                var fraction = tick % ticksPerDay / (float)ticksPerDay;
                now += OutbreakStep.TickSeconds;
                step.Step(day, fraction, now);
            }

            return now;
        }
    }
}
