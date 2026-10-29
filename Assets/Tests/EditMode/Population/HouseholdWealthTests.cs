// HouseholdWealthTests.cs
// Scope: the approved D5 wealth tier - deterministic, one tier per household, no-home reads Poor, a bigger home
// never reads poorer for the same seed, and seed 1's realistic size mix lands near the 30/40/22/8 target band.
// Pure model only, so the offline project links this file unchanged.

using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class HouseholdWealthTests
    {
        private const int Seed = 1;
        private const string CityId = "wealth-city";

        [Test]
        public void EveryMemberOfAHouseholdReadsTheSameTier()
        {
            var houses = PopulationTestFixture.Houses();
            MarkStableKeys(houses);
            var store = PopulationTestFixture.Generate(houses).Store;
            var index = new HouseResidentIndex(store, houses, PopulationTestFixture.Seed);

            Assert.That(store.HouseholdCount, Is.GreaterThan(0));
            for (var household = 0; household < store.HouseholdCount; household++)
            {
                var start = store.MemberStart[household];
                var tier = index.WealthOf(start);
                for (var member = 1; member < store.MemberCount[household]; member++)
                    Assert.That(index.WealthOf(start + member), Is.EqualTo(tier),
                        "household " + household + " member " + member + " must read the household's tier");

                var home = store.HouseholdHouseId[household];
                Assert.That(index.TryGetWealth(home, out var houseTier), Is.True);
                if (HouseholdsAt(store, home) == 1)
                    Assert.That(houseTier, Is.EqualTo(tier), "a single-household house must read its own tier");
                else
                    Assert.That(houseTier, Is.EqualTo(ExpectedHouseTier(store, home, index)),
                        "a multi-household house must read its most common tier");
            }
        }

        [Test]
        public void PolicyIsDeterministicForTheSameHomeAndSeed()
        {
            var house = House(0f, 0f, 216f, 2);
            var seed = HouseholdWealthPolicy.HouseholdSeed(Seed, house, 0);
            Assert.That(HouseholdWealthPolicy.Resolve(house, seed), Is.EqualTo(HouseholdWealthPolicy.Resolve(house, seed)));

            var otherSeed = HouseholdWealthPolicy.HouseholdSeed(Seed, house, 1);
            Assert.That(otherSeed, Is.Not.EqualTo(seed), "two households in one home must not share a seed");
        }

        [Test]
        public void ANoHomePersonReadsPoor()
        {
            var house = House(0f, 0f, 324f, 3);
            var houses = new List<HouseRecord> { house };
            var store = new PopulationStore();
            store.AddPerson(1, 0, HouseOwnership.NoHouse, 1, (int)PersonState.Alive, 0, 0f, 0f, 0f, 0);
            var index = new HouseResidentIndex(store, houses, Seed);

            Assert.That(index.WealthOf(0), Is.EqualTo(HouseholdWealth.Poor));
            Assert.That(index.CopyResidents(0, new int[4]), Is.Zero);
            Assert.That(index.TryGetWealth(0, out _), Is.False);
        }

        [Test]
        public void ALargerHomeNeverScoresBelowASmallerOneForTheSameSeed()
        {
            var small = House(0f, 0f, 108f, 1);
            var large = House(100f, 0f, 324f, 1);
            for (var seed = 0; seed < 200; seed++)
            {
                var smallTier = HouseholdWealthPolicy.Resolve(small, seed);
                var largeTier = HouseholdWealthPolicy.Resolve(large, seed);
                Assert.That(largeTier, Is.GreaterThanOrEqualTo(smallTier),
                    "seed " + seed + ": a 324 m2 home must not be poorer than a 108 m2 one");
            }

            Assert.That(HouseholdWealthPolicy.Resolve(small, 0), Is.EqualTo(HouseholdWealth.Poor));
            Assert.That(HouseholdWealthPolicy.Resolve(large, 0), Is.EqualTo(HouseholdWealth.Wealthy));
        }

        [Test]
        public void SeedOneSizeMixLandsNearThirtyFortyTwentyTwoEight()
        {
            var houses = SizeMixCity();
            var settlements = new List<SettlementRecord> { Settlement() };
            PopulationCityAssembler.Assign(settlements, houses);
            var table = new HouseBedroomTable();
            table.Add("Residential_Size", 1, "size_Plan");
            var generation = PopulationGenerator.Generate(Seed, settlements[0], houses, DensityField.Build(settlements[0]),
                table);
            var index = new HouseResidentIndex(generation.Store, houses, Seed);
            var counts = new int[4];
            for (var person = 0; person < generation.Store.PersonCount; person++)
                counts[(int)index.WealthOf(person)]++;

            var total = counts[0] + counts[1] + counts[2] + counts[3];
            Assert.That(total, Is.GreaterThan(500), "the sample must be large enough to read a distribution");
            AssertShare("Poor", counts[0], total, 0.30, 0.10);
            AssertShare("Modest", counts[1], total, 0.40, 0.10);
            AssertShare("Comfortable", counts[2], total, 0.22, 0.09);
            AssertShare("Wealthy", counts[3], total, 0.08, 0.05);
        }

        private static int HouseholdsAt(PopulationStore store, int house)
        {
            var count = 0;
            for (var household = 0; household < store.HouseholdCount; household++)
                if (store.HouseholdHouseId[household] == house) count++;
            return count;
        }

        /// <summary>The documented "most common household tier, lowest tier on a tie" rule, written out here.</summary>
        private static HouseholdWealth ExpectedHouseTier(PopulationStore store, int house, HouseResidentIndex index)
        {
            var counts = new int[4];
            for (var household = 0; household < store.HouseholdCount; household++)
            {
                if (store.HouseholdHouseId[household] != house) continue;
                counts[(int)index.WealthOf(store.MemberStart[household])]++;
            }

            var best = 0;
            for (var tier = 1; tier < counts.Length; tier++)
                if (counts[tier] > counts[best]) best = tier;
            return (HouseholdWealth)best;
        }

        private static void AssertShare(string tier, int count, int total, double target, double tolerance)        {
            var share = count / (double)total;
            Assert.That(share, Is.EqualTo(target).Within(tolerance),
                tier + " share " + share.ToString("0.000") + " outside " + target.ToString("0.00") + " +/- " +
                tolerance.ToString("0.00"));
        }

        /// <summary>
        ///     A residential mix with the export's own area histogram (108:17, 144:24, 162:9, 180:8, 216:14, 225:7,
        ///     270:13, 324:8 percent), one bedroom per house and one storey - the live residential stock exactly.
        /// </summary>
        private static List<HouseRecord> SizeMixCity()
        {
            var areas = new[] { 108f, 144f, 162f, 180f, 216f, 225f, 270f, 324f };
            var weights = new[] { 17, 24, 9, 8, 14, 7, 13, 8 };
            var houses = new List<HouseRecord>();
            for (var bucket = 0; bucket < areas.Length; bucket++)
            {
                for (var copy = 0; copy < weights[bucket] * 10; copy++)
                {
                    var x = -400f + houses.Count % 40 * 20f;
                    var z = -300f + houses.Count / 40 * 20f;
                    houses.Add(House(x, z, areas[bucket], 1));
                }
            }

            return houses;
        }

        private static HouseRecord House(float x, float z, float floorArea, int storeys)
        {
            var side = (float)System.Math.Sqrt(floorArea / storeys);
            var archetype = "Residential_Size";
            return new HouseRecord
            {
                Id = "house-" + x + "-" + z,
                StableKey = HouseStableKeys.Build(x, 0f, z, archetype),
                SettlementId = CityId,
                Archetype = archetype,
                Kind = HouseKind.Residential,
                X = x,
                Z = z,
                DoorX = x,
                DoorZ = z + 3f,
                FootprintX = side,
                FootprintZ = side,
                Storeys = storeys,
                Bedrooms = 1,
                Registered = true
            };
        }

        private static SettlementRecord Settlement()
        {
            return new SettlementRecord
            {
                Id = CityId,
                Name = "Wealth City",
                Named = true,
                RoadKey = 1,
                CenterX = 0f,
                CenterZ = 0f,
                HalfExtentX = 500f,
                HalfExtentZ = 500f
            };
        }

        private static void MarkStableKeys(List<HouseRecord> houses)
        {
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                house.StableKey = HouseStableKeys.Build(house.X, 0f, house.Z, house.Archetype);
                houses[i] = house;
            }
        }
    }
}
