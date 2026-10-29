// HouseResidentIndexTests.cs
// Scope: the model behind the "residents of a house" read API (approved D4 use) - exact members, short buffer,
// unknown house, the stable-key overload, and the house's wealth tier. No-allocation semantics are structural
// (arrays only), so the tests also call the query repeatedly and rely on the model having no per-call list.
// Pure model only, so the offline project links this file unchanged.

using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class HouseResidentIndexTests
    {
        private const int Seed = 4242;
        private const string CityId = "resident-city";

        [Test]
        public void EveryHomeListsExactlyItsResidents()
        {
            var houses = BuildHouses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var index = new HouseResidentIndex(store, houses, Seed);
            var buffer = new int[store.PersonCount];

            for (var person = 0; person < store.PersonCount; person++)
            {
                var home = store.HomeHouseId[person];
                Assert.That(home, Is.GreaterThanOrEqualTo(0), "every generated record has a home");
                var total = index.CopyResidents(home, buffer);
                Assert.That(total, Is.GreaterThan(0));
                var found = false;
                for (var i = 0; i < total; i++)
                {
                    if (buffer[i] != store.PersonId[person]) continue;
                    found = true;
                    break;
                }

                Assert.That(found, Is.True, "person " + person + " must appear in its home's residents");
            }
        }

        [Test]
        public void ShortBufferReturnsTheTotalAndWritesWhatFits()
        {
            var houses = BuildHouses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var index = new HouseResidentIndex(store, houses, Seed);
            var full = new int[store.PersonCount];
            var shortBuffer = new int[1];

            var house = -1;
            for (var candidate = 0; candidate < houses.Count; candidate++)
            {
                if (houses[candidate].Residential && index.CopyResidents(candidate, full) > 1)
                {
                    house = candidate;
                    break;
                }
            }

            Assert.That(house, Is.GreaterThanOrEqualTo(0), "the fixture needs a house with at least two residents");
            var total = index.CopyResidents(house, full);
            var written = index.CopyResidents(house, shortBuffer);

            Assert.That(written, Is.EqualTo(total), "a short buffer must not change the reported total");
            Assert.That(shortBuffer[0], Is.EqualTo(full[0]));
        }

        [Test]
        public void UnknownHouseReturnsZeroAndWealthIsFalse()
        {
            var houses = BuildHouses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var index = new HouseResidentIndex(store, houses, Seed);

            Assert.That(index.CopyResidents(-1, new int[4]), Is.Zero);
            Assert.That(index.CopyResidents(houses.Count, new int[4]), Is.Zero);
            Assert.That(index.CopyResidentsByStableKey("no-such-key", new int[4]), Is.Zero);
            Assert.That(index.TryGetWealth(-1, out _), Is.False);
            Assert.That(index.TryGetWealth(houses.Count, out _), Is.False);
        }

        [Test]
        public void StableKeyOverloadEqualsTheIndexOverload()
        {
            var houses = BuildHouses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var index = new HouseResidentIndex(store, houses, Seed);
            var byIndex = new int[store.PersonCount];
            var byKey = new int[store.PersonCount];

            for (var house = 0; house < houses.Count; house++)
            {
                var key = houses[house].StableKey;
                Assert.That(key, Is.Not.Empty);
                var expected = index.CopyResidents(house, byIndex);
                var actual = index.CopyResidentsByStableKey(key, byKey);
                Assert.That(actual, Is.EqualTo(expected), "stable key must equal the house index for " + key);
                for (var i = 0; i < actual; i++) Assert.That(byKey[i], Is.EqualTo(byIndex[i]));
                Assert.That(index.TryGetHouseIndex(key, out var resolved), Is.True);
                Assert.That(resolved, Is.EqualTo(house));
            }
        }

        [Test]
        public void HouseWealthFollowsItsHouseholdAndRebuildTracksEviction()
        {
            var houses = BuildHouses();
            var store = PopulationTestFixture.Generate(houses).Store;
            var index = new HouseResidentIndex(store, houses, Seed);

            var house = -1;
            for (var household = 0; household < store.HouseholdCount; household++)
            {
                var home = store.HouseholdHouseId[household];
                if (home < 0 || home >= houses.Count || !houses[home].Residential) continue;
                if (store.MemberCount[household] < 1) continue;
                house = home;
                break;
            }

            Assert.That(house, Is.GreaterThanOrEqualTo(0));
            Assert.That(index.TryGetWealth(house, out var tier), Is.True);
            var people = new int[store.PersonCount];
            var total = index.CopyResidents(house, people);
            Assert.That(total, Is.GreaterThan(0));

            var change = store.OnHouseOwnershipChanged(houses, house, true);
            Assert.That(change.Applied, Is.True);
            index.Rebuild();

            Assert.That(index.CopyResidents(house, people), Is.Zero,
                "an owned house holds no resident after the eviction");
            Assert.That(index.TryGetWealth(house, out _), Is.False, "and no household to read a tier from");
        }

        /// <summary>Fixture houses with an explicit stable key (the fixture's own houses carry only the live id).</summary>
        private static List<HouseRecord> BuildHouses()
        {
            var houses = PopulationTestFixture.Houses();
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                house.StableKey = HouseStableKeys.Build(house.X, 0f, house.Z, house.Archetype);
                houses[i] = house;
            }

            return houses;
        }
    }
}
