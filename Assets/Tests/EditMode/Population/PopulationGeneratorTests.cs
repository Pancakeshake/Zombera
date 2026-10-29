using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>Seeded generation: same seed gives the same city, and every residential lot gets a family.</summary>
    [TestFixture]
    public sealed class PopulationGeneratorTests
    {
        [Test]
        public void SameSeedGeneratesTheSameCity()
        {
            var houses = PopulationTestFixture.Houses();
            var first = PopulationTestFixture.Generate(houses);
            var second = PopulationTestFixture.Generate(houses);

            Assert.That(second.Persons, Is.EqualTo(first.Persons));
            Assert.That(second.Households, Is.EqualTo(first.Households));
            var mismatches = PopulationDeltaCodec.Compare(first.Store, second.Store, out var firstDifference);
            Assert.That(mismatches, Is.Zero, firstDifference);
        }

        [Test]
        public void EveryResidentialHouseGetsAHouseholdAndNoWorkplaceDoes()
        {
            var houses = PopulationTestFixture.Houses();
            var result = PopulationTestFixture.Generate(houses);
            var store = result.Store;

            var withHousehold = new HashSet<int>();
            for (var household = 0; household < store.HouseholdCount; household++)
                withHousehold.Add(store.HouseholdHouseId[household]);

            for (var houseIndex = 0; houseIndex < houses.Count; houseIndex++)
            {
                var hasHousehold = withHousehold.Contains(houseIndex);
                Assert.That(hasHousehold, Is.EqualTo(houses[houseIndex].Residential),
                    "house " + houseIndex + " (" + houses[houseIndex].Kind + ") hasHousehold=" + hasHousehold);
            }

            Assert.That(result.ResidentialHouses, Is.EqualTo(PopulationTestFixture.ResidentialHouseCount));
            Assert.That(result.Persons, Is.GreaterThan(0));
            Assert.That(result.Residents, Is.EqualTo(result.Persons));
        }

        [Test]
        public void FamilyMembersAreContiguousAndWithinTheirHousehold()
        {
            var result = PopulationTestFixture.Generate(PopulationTestFixture.Houses());
            var store = result.Store;

            for (var household = 0; household < store.HouseholdCount; household++)
            {
                var start = store.MemberStart[household];
                var count = store.MemberCount[household];
                Assert.That(count, Is.InRange(1, 6), "household " + household + " family size");
                for (var member = 0; member < count; member++)
                    Assert.That(store.HouseholdId[start + member], Is.EqualTo(household));
            }
        }
    }
}
