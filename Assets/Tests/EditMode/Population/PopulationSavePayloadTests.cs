using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>The save payload carries the seed, the world clock and one delta document per city unchanged.</summary>
    [TestFixture]
    public sealed class PopulationSavePayloadTests
    {
        [Test]
        public void PayloadRoundTripsEveryCityAndTheWorldClock()
        {
            var cities = new List<PopulationCityDelta>
            {
                new() { CityId = "site-0", DeltaJson = "{\"version\":1,\"persons\":[{\"id\":2,\"state\":3}]}" },
                new() { CityId = "spatial-0", DeltaJson = "{\"version\":1,\"households\":[]}" }
            };
            var json = PopulationSavePayload.Save(123456789L, 4321.25f, cities);

            Assert.That(PopulationSavePayload.TryLoad(json, out var loaded), Is.True);
            Assert.That(loaded.Seed, Is.EqualTo(123456789L));
            Assert.That(BitConverter.SingleToInt32Bits(loaded.WorldTime),
                Is.EqualTo(BitConverter.SingleToInt32Bits(4321.25f)));
            Assert.That(loaded.Cities.Count, Is.EqualTo(2));
            for (var i = 0; i < cities.Count; i++)
            {
                Assert.That(loaded.Cities[i].CityId, Is.EqualTo(cities[i].CityId));
                Assert.That(loaded.Cities[i].DeltaJson, Is.EqualTo(cities[i].DeltaJson));
            }
        }

        [Test]
        public void QuotesAndControlCharactersSurviveTheRoundTrip()
        {
            var cities = new List<PopulationCityDelta>
            {
                new() { CityId = "odd\"id\\name", DeltaJson = "{\"note\":\"line\\nbreak\\tand \\\"quote\\\"\"}" }
            };
            var json = PopulationSavePayload.Save(1L, float.NaN, cities);

            Assert.That(PopulationSavePayload.TryLoad(json, out var loaded), Is.True);
            Assert.That(loaded.Cities[0].CityId, Is.EqualTo("odd\"id\\name"));
            Assert.That(loaded.Cities[0].DeltaJson, Is.EqualTo(cities[0].DeltaJson));
            Assert.That(float.IsNaN(loaded.WorldTime), Is.True, "NaN world time must keep its bits");
        }

        [Test]
        public void EmptyOrMalformedPayloadIsRejected()
        {
            Assert.That(PopulationSavePayload.TryLoad(string.Empty, out _), Is.False);
            Assert.That(PopulationSavePayload.TryLoad(null, out _), Is.False);
            Assert.That(PopulationSavePayload.TryLoad("{\"seed\":\"nope\"}", out _), Is.False);
        }

        [Test]
        public void NoCitiesStillRoundTripsTheClock()
        {
            var json = PopulationSavePayload.Save(9L, 10f, new List<PopulationCityDelta>());
            Assert.That(PopulationSavePayload.TryLoad(json, out var loaded), Is.True);
            Assert.That(loaded.Cities.Count, Is.Zero);
            Assert.That(loaded.Seed, Is.EqualTo(9L));
        }
    }
}
