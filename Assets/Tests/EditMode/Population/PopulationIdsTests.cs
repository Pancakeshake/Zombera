using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>The packed global id: round-trip, packing limits, stable city ordinals and the per-person seed.</summary>
    [TestFixture]
    public sealed class PopulationIdsTests
    {
        [Test]
        public void ComposePacksCityAndLocalIndexIntoOnePositiveId()
        {
            Assert.That(PopulationIds.Compose(0, 0), Is.EqualTo(0));
            Assert.That(PopulationIds.Compose(0, 5), Is.EqualTo(5));
            Assert.That(PopulationIds.Compose(1, 5), Is.EqualTo(PopulationIds.LocalIndexLimit + 5));
            Assert.That(PopulationIds.Compose(1, 5), Is.Not.EqualTo(PopulationIds.Compose(0, 5)));
            Assert.That(PopulationIds.Compose(PopulationIds.CityOrdinalLimit - 1,
                PopulationIds.LocalIndexLimit - 1), Is.GreaterThan(0));
        }

        [Test]
        public void CityOrdinalAndLocalIndexDecodeTheSameId()
        {
            for (var city = 0; city < PopulationIds.CityOrdinalLimit; city += 97)
            {
                for (var local = 0; local < PopulationIds.LocalIndexLimit; local += 4093)
                {
                    var id = PopulationIds.Compose(city, local);
                    Assert.That(PopulationIds.CityOrdinalOf(id), Is.EqualTo(city));
                    Assert.That(PopulationIds.LocalIndexOf(id), Is.EqualTo(local));
                }
            }

            var last = PopulationIds.Compose(PopulationIds.CityOrdinalLimit - 1,
                PopulationIds.LocalIndexLimit - 1);
            Assert.That(PopulationIds.CityOrdinalOf(last), Is.EqualTo(PopulationIds.CityOrdinalLimit - 1));
            Assert.That(PopulationIds.LocalIndexOf(last), Is.EqualTo(PopulationIds.LocalIndexLimit - 1));
        }

        [Test]
        public void NegativeIdMeansNotFromThePopulationLayer()
        {
            Assert.That(PopulationIds.CityOrdinalOf(PopulationIds.NoPerson), Is.EqualTo(PopulationIds.NoPerson));
            Assert.That(PopulationIds.LocalIndexOf(PopulationIds.NoPerson), Is.EqualTo(PopulationIds.NoPerson));
            Assert.That(PopulationIds.TryCompose(-1, 0, out var id), Is.False);
            Assert.That(id, Is.EqualTo(PopulationIds.NoPerson));
        }

        [Test]
        public void ComposeRefusesACityOrLocalIndexThatWouldWrap()
        {
            Assert.That(PopulationIds.CanCompose(PopulationIds.CityOrdinalLimit, 0), Is.False);
            Assert.That(PopulationIds.CanCompose(0, PopulationIds.LocalIndexLimit), Is.False);
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                PopulationIds.Compose(PopulationIds.CityOrdinalLimit, 0));
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                PopulationIds.Compose(0, PopulationIds.LocalIndexLimit));
        }

        [Test]
        public void CityOrdinalsFollowTheOrdinalSortOfTheIds()
        {
            var ids = new[] { "city-c", "city-a", "city-b" };
            var ordinals = PopulationIds.AssignCityOrdinals(ids);
            Assert.That(ordinals, Is.EqualTo(new[] { 2, 0, 1 }));

            var again = PopulationIds.AssignCityOrdinals(ids);
            Assert.That(again, Is.EqualTo(ordinals), "the ordinal rule must not depend on scan order");
        }

        [Test]
        public void CityOrdinalsAreDistinctEvenForDuplicateIds()
        {
            var ordinals = PopulationIds.AssignCityOrdinals(new[] { "same", "same", "other" });
            Assert.That(ordinals[2], Is.EqualTo(0));
            Assert.That(ordinals[0], Is.Not.EqualTo(ordinals[1]));
        }

        [Test]
        public void PersonSeedIsStableAndPerPerson()
        {
            var first = PopulationIds.PersonSeed(12345, PopulationIds.Compose(3, 17));
            var second = PopulationIds.PersonSeed(12345, PopulationIds.Compose(3, 17));
            Assert.That(first, Is.EqualTo(second));
            Assert.That(PopulationIds.PersonSeed(12345, PopulationIds.Compose(3, 18)), Is.Not.EqualTo(first));
            Assert.That(PopulationIds.PersonSeed(12346, PopulationIds.Compose(3, 17)), Is.Not.EqualTo(first));
            Assert.That(PopulationIds.PersonSeed(12345, PopulationIds.Compose(4, 17)), Is.Not.EqualTo(first));
        }

        [Test]
        public void GeneratedStorePacksItsOwnOrdinalIntoEveryRecord()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses(), null, 7).Store;
            Assert.That(store.CityOrdinal, Is.EqualTo(7));
            for (var person = 0; person < store.PersonCount; person++)
            {
                var id = store.PersonId[person];
                Assert.That(PopulationIds.CityOrdinalOf(id), Is.EqualTo(7), "person " + person);
                Assert.That(PopulationIds.LocalIndexOf(id), Is.EqualTo(person), "person " + person);
            }
        }
    }
}
