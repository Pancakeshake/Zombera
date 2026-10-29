// HouseKeyDeterminismTests.cs
// Scope: proof that the population layer no longer depends on the house registry's registration order. The same
// world is assembled twice: once in its natural order, once shuffled with every live id renumbered (exactly what
// a different registration order does). Person ids, households, home assignments, police stations/officers and
// the save payload must all be identical. Pure model only, so the offline project links this file unchanged.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class HouseKeyDeterminismTests
    {
        private const int Seed = 777;
        private const string CityId = "key-city";
        private const int Columns = 40;
        private const int Rows = 30;

        [Test]
        public void ShuffledHouseOrderAndLiveIdsProduceIdenticalPopulation()
        {
            var runA = Run(BuildHouses());
            var runB = Run(ShuffleAndRenumber(BuildHouses()));

            Assert.That(runA.Houses.Count, Is.EqualTo(runB.Houses.Count));
            for (var i = 0; i < runA.Houses.Count; i++)
            {
                Assert.That(runB.Houses[i].StableKey, Is.EqualTo(runA.Houses[i].StableKey),
                    "house " + i + " must keep its stable identity");
                Assert.That(runB.Houses[i].X, Is.EqualTo(runA.Houses[i].X));
                Assert.That(runB.Houses[i].Z, Is.EqualTo(runA.Houses[i].Z));
                Assert.That(runB.Houses[i].Bedrooms, Is.EqualTo(runA.Houses[i].Bedrooms),
                    "the resolved bedroom count must not depend on the live id");
            }

            AssertSamePersons(runA.Store, runB.Store);
            AssertSameHouseholds(runA.Store, runB.Store);
            Assert.That(runB.Police.Officers, Is.EqualTo(runA.Police.Officers), "officer count must not move");
            CollectionAssert.AreEqual(runA.Police.StationHouseIndices, runB.Police.StationHouseIndices,
                "station selection must not depend on the live id");
            CollectionAssert.AreEqual(OfficerPersonIds(runA.Store), OfficerPersonIds(runB.Store),
                "officer pick must not depend on the live id");
            Assert.That(runB.Payload, Is.EqualTo(runA.Payload), "the save payload must be byte-identical");

            Assert.That(runA.Store.PersonCount, Is.GreaterThan(1500), "the fixture must field several stations");
            Assert.That(runA.Police.Stations, Is.GreaterThan(1));
        }

        [Test]
        public void StableKeyComparisonIgnoresTheLiveId()
        {
            var a = MakeHouse("house-1", HouseKind.Residential, "Residential_House", 10f, 20f);
            var b = MakeHouse("house-2", HouseKind.Residential, "Residential_House", 10f, 20f);
            var farther = MakeHouse("house-0", HouseKind.Residential, "Residential_House", 30f, 20f);

            Assert.That(HouseStableKeys.Compare(a, b), Is.Zero, "coincident lots tie on the stable identity");
            var renumberedA = a;
            var renumberedB = b;
            renumberedA.Id = "live-9";
            renumberedB.Id = "live-0";
            Assert.That(HouseStableKeys.Compare(renumberedA, renumberedB), Is.Zero,
                "the comparison must not read the live registration id");
            Assert.That(HouseStableKeys.Compare(a, farther), Is.LessThan(0));
            Assert.That(HouseStableKeys.Compare(farther, a), Is.GreaterThan(0));
        }

        private static RunResult Run(List<HouseRecord> houses)
        {
            var settlements = new List<SettlementRecord> { Settlement() };
            PopulationCityAssembler.Assign(settlements, houses);
            var settlement = settlements[0];
            var field = DensityField.Build(settlement);
            var generate = PopulationGenerator.Generate(Seed, settlement, houses, field);
            var store = generate.Store;
            var baseline = PopulationGenerator.Generate(Seed, settlement, houses, field).Store;
            var delta = PopulationDeltaCodec.Save(store, baseline, Seed, settlement.Id);
            var payload = PopulationSavePayload.Save(Seed, 30f,
                new List<PopulationCityDelta> { new() { CityId = settlement.Id, DeltaJson = delta } });
            return new RunResult
            {
                Houses = houses,
                Store = store,
                Police = generate.Police,
                Payload = payload
            };
        }

        private static void AssertSamePersons(PopulationStore a, PopulationStore b)
        {
            Assert.That(b.PersonCount, Is.EqualTo(a.PersonCount));
            for (var person = 0; person < a.PersonCount; person++)
            {
                Assert.That(b.PersonId[person], Is.EqualTo(a.PersonId[person]), "person id at " + person);
                Assert.That(b.HouseholdId[person], Is.EqualTo(a.HouseholdId[person]), "household at " + person);
                Assert.That(b.HomeHouseId[person], Is.EqualTo(a.HomeHouseId[person]), "home at " + person);
                Assert.That(b.BodyId[person], Is.EqualTo(a.BodyId[person]), "body at " + person);
                Assert.That(b.State[person], Is.EqualTo(a.State[person]), "state at " + person);
                Assert.That(b.CellId[person], Is.EqualTo(a.CellId[person]), "cell at " + person);
                Assert.That(BitConverter.SingleToInt32Bits(b.X[person]),
                    Is.EqualTo(BitConverter.SingleToInt32Bits(a.X[person])), "x at " + person);
                Assert.That(BitConverter.SingleToInt32Bits(b.Z[person]),
                    Is.EqualTo(BitConverter.SingleToInt32Bits(a.Z[person])), "z at " + person);
                Assert.That(b.Flags[person], Is.EqualTo(a.Flags[person]), "flags at " + person);
                Assert.That(b.WorkHouse[person], Is.EqualTo(a.WorkHouse[person]), "work at " + person);
                Assert.That(b.Occupation[person], Is.EqualTo(a.Occupation[person]), "occupation at " + person);
            }
        }

        private static void AssertSameHouseholds(PopulationStore a, PopulationStore b)
        {
            Assert.That(b.HouseholdCount, Is.EqualTo(a.HouseholdCount));
            for (var household = 0; household < a.HouseholdCount; household++)
            {
                Assert.That(b.HouseholdHouseId[household], Is.EqualTo(a.HouseholdHouseId[household]),
                    "household home at " + household);
                Assert.That(b.MemberStart[household], Is.EqualTo(a.MemberStart[household]));
                Assert.That(b.MemberCount[household], Is.EqualTo(a.MemberCount[household]));
                Assert.That(b.SummaryState[household], Is.EqualTo(a.SummaryState[household]));
                Assert.That(b.Barricaded[household], Is.EqualTo(a.Barricaded[household]));
            }
        }

        /// <summary>A dense city: an even residential grid plus two equidistant commercial lots for the police tie.</summary>
        private static List<HouseRecord> BuildHouses()
        {
            var houses = new List<HouseRecord>(Columns * Rows + 2);
            for (var row = 0; row < Rows; row++)
            {
                for (var column = 0; column < Columns; column++)
                {
                    var x = -390f + column * 20f;
                    var z = -290f + row * 20f;
                    houses.Add(MakeHouse("house-" + houses.Count, HouseKind.Residential, "Residential_House", x, z));
                }
            }

            houses.Add(MakeHouse("house-shop-west", HouseKind.Commercial, "Commercial_Shop", -100f, 50f));
            houses.Add(MakeHouse("house-shop-east", HouseKind.Commercial, "Commercial_Shop", 100f, 50f));
            return houses;
        }

        private static HouseRecord MakeHouse(string id, HouseKind kind, string archetype, float x, float z)
        {
            return new HouseRecord
            {
                Id = id,
                StableKey = HouseStableKeys.Build(x, 0f, z, archetype),
                SettlementId = CityId,
                Archetype = archetype,
                Kind = kind,
                X = x,
                Z = z,
                DoorX = x,
                DoorZ = z + 5f,
                FootprintX = 12f,
                FootprintZ = 10f,
                Storeys = 1,
                Registered = true
            };
        }

        private static SettlementRecord Settlement()
        {
            return new SettlementRecord
            {
                Id = CityId,
                Name = "Key City",
                Named = true,
                RoadKey = 1,
                CenterX = 0f,
                CenterZ = 0f,
                HalfExtentX = 500f,
                HalfExtentZ = 500f
            };
        }

        /// <summary>Shuffles the input list and renumbers every live id in the new order.</summary>
        private static List<HouseRecord> ShuffleAndRenumber(List<HouseRecord> houses)
        {
            var rng = new DeterministicRng(0xD1CEB00CUL);
            for (var i = houses.Count - 1; i > 0; i--)
            {
                var j = rng.NextInt(i + 1);
                var swap = houses[i];
                houses[i] = houses[j];
                houses[j] = swap;
            }

            Renumber(houses, "live-");
            return houses;
        }

        private static void Renumber(List<HouseRecord> houses, string prefix)
        {
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                house.Id = prefix + i;
                houses[i] = house;
            }
        }

        private static List<int> OfficerPersonIds(PopulationStore store)
        {
            var ids = new List<int>();
            for (var person = 0; person < store.PersonCount; person++)
                if (store.Occupation[person] == (byte)PersonOccupation.Police) ids.Add(store.PersonId[person]);
            return ids;
        }

        private sealed class RunResult
        {
            public List<HouseRecord> Houses;
            public PopulationStore Store;
            public PoliceCityReport Police;
            public string Payload;
        }
    }
}
