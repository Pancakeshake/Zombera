// Tests: shipped livestock data, daily feeding and watering, starvation, idempotent add and pen products.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class LivestockTests
    {
        [Test]
        public void ShippedCatalogHasFiveSpeciesAndFiveFeeds()
        {
            var catalog = LivestockTestSupport.Shipped();

            Assert.That(catalog.Count, Is.EqualTo(5));
            Assert.That(catalog.Feeds.Count, Is.EqualTo(5));

            LivestockSpecies pig;
            Assert.That(catalog.TryGet("iron_age_pig", out pig), Is.True);
            Assert.That(pig.ProductItemId, Is.Empty);
            Assert.That(pig.ProductsPerDay, Is.EqualTo(0f));

            float kg;
            Assert.That(catalog.TryGetFeedKg("mat_animal_feed", out kg), Is.True);
            Assert.That(kg, Is.EqualTo(1.0f).Within(0.0001f));
            Assert.That(catalog.TryGetFeedKg("crop_corn", out kg), Is.True);
            Assert.That(kg, Is.EqualTo(0.25f).Within(0.0001f));
            Assert.That(catalog.TryGetFeedKg("crop_potato", out kg), Is.True);
            Assert.That(kg, Is.EqualTo(0.2f).Within(0.0001f));
            Assert.That(catalog.TryGetFeedKg("crop_carrot", out kg), Is.True);
            Assert.That(kg, Is.EqualTo(0.1f).Within(0.0001f));
            Assert.That(catalog.TryGetFeedKg("feed_hay", out kg), Is.True);
            Assert.That(kg, Is.EqualTo(1.0f).Within(0.0001f));
        }

        [Test]
        public void CatalogReportsBadRowsAndSkipsThem()
        {
            var errors = new List<string>();
            var catalog = LivestockCatalog.Parse(
                "{\"species\":[" +
                "{\"species\":\"chicken\",\"feedKgPerDay\":0.1,\"waterLPerDay\":0.2,\"product\":\"food_egg\",\"perDay\":0.8}," +
                "{\"species\":\"chicken\",\"feedKgPerDay\":0.1,\"waterLPerDay\":0.2,\"product\":\"food_egg\",\"perDay\":0.8}," +
                "{\"feedKgPerDay\":1,\"waterLPerDay\":1,\"perDay\":1}," +
                "{\"species\":\"goat\",\"feedKgPerDay\":-1,\"waterLPerDay\":1,\"perDay\":1}]," +
                "\"feeds\":[{\"itemId\":\"mat_animal_feed\",\"kg\":1.0},{\"itemId\":\"\",\"kg\":1}," +
                "{\"itemId\":\"bad\",\"kg\":0}]}",
                errors);

            Assert.That(errors.Count, Is.EqualTo(5));
            Assert.That(catalog.Count, Is.EqualTo(1));
            Assert.That(catalog.Feeds.Count, Is.EqualTo(1));
            StringAssert.Contains("duplicate species 'chicken'", errors[0]);
            StringAssert.Contains("species is required", errors[1]);
            StringAssert.Contains("feedKgPerDay must be zero or greater", errors[2]);
            StringAssert.Contains("itemId is required", errors[3]);
            StringAssert.Contains("kg must be greater than zero", errors[4]);
        }

        [Test]
        public void FedAndWateredChickenGivesEightEggsOverTenDays()
        {
            var catalog = LivestockTestSupport.Fixture();
            var herd = new LivestockHerd(catalog);
            Assert.That(herd.Add(1L, LivestockTestSupport.Chicken, 10L, 0d), Is.True);

            var now = 0d;
            for (var day = 0; day < 10; day++)
            {
                Assert.That(herd.Feed(1L, 0.1f, now), Is.True);
                Assert.That(herd.Water(1L, 0.2f, now), Is.True);
                now += FarmRules.HoursPerDay;
                herd.AdvanceTo(now);
            }

            var into = new List<LivestockProduct>();
            Assert.That(herd.TakeProducts(10L, into), Is.EqualTo(8));
            Assert.That(into.Count, Is.EqualTo(1));
            Assert.That(into[0].ItemId, Is.EqualTo(LivestockTestSupport.Egg));
            Assert.That(into[0].Qty, Is.EqualTo(8));
            Assert.That(herd.ProductCountOf(10L, LivestockTestSupport.Egg), Is.EqualTo(0));
        }

        [Test]
        public void UnfedChickenStopsAfterItsBufferRunsOut()
        {
            var herd = new LivestockHerd(LivestockTestSupport.Fixture());
            herd.Add(1L, LivestockTestSupport.Chicken, 10L, 0d);
            herd.Feed(1L, 0.2f, 0d);
            herd.Water(1L, 1f, 0d);

            herd.AdvanceTo(240d);
            var first = new List<LivestockProduct>();
            Assert.That(herd.TakeProducts(10L, first), Is.EqualTo(1), "two buffered days give 1.6 eggs");
            Assert.That(herd.FedKgOf(1L), Is.EqualTo(0f).Within(0.0001f));
            Assert.That(herd.DaysUnfed(1L, 240d), Is.EqualTo(8d).Within(0.001d));

            herd.AdvanceTo(480d);
            var second = new List<LivestockProduct>();
            Assert.That(herd.TakeProducts(10L, second), Is.EqualTo(0));
            Assert.That(herd.DaysUnfed(1L, 480d), Is.EqualTo(18d).Within(0.001d));
        }

        [Test]
        public void ReAddingTheSameAnimalKeepsItsBuffers()
        {
            var herd = new LivestockHerd(LivestockTestSupport.Fixture());
            Assert.That(herd.Add(1L, LivestockTestSupport.Chicken, 10L, 0d), Is.True);
            herd.Feed(1L, 0.15f, 0d);
            herd.Water(1L, 0.3f, 0d);

            var fed = herd.FedKgOf(1L);
            var water = herd.WaterLOf(1L);
            Assert.That(herd.Add(1L, LivestockTestSupport.Chicken, 99L, 5d), Is.False);

            Assert.That(herd.Count, Is.EqualTo(1));
            Assert.That(herd.FedKgOf(1L), Is.EqualTo(fed));
            Assert.That(herd.WaterLOf(1L), Is.EqualTo(water));
        }

        [Test]
        public void BuffersAreCappedAtTwoDaysOfNeed()
        {
            var herd = new LivestockHerd(LivestockTestSupport.Fixture());
            herd.Add(1L, LivestockTestSupport.Chicken, 10L, 0d);

            herd.Feed(1L, 99f, 0d);
            herd.Water(1L, 99f, 0d);

            Assert.That(herd.FedKgOf(1L), Is.EqualTo(0.2f).Within(0.0001f));
            Assert.That(herd.WaterLOf(1L), Is.EqualTo(0.4f).Within(0.0001f));
        }

        [Test]
        public void UnknownSpeciesAndMissingAnimalAreRefused()
        {
            var herd = new LivestockHerd(LivestockTestSupport.Fixture());

            Assert.That(herd.Add(1L, "dragon", 10L, 0d), Is.False);
            Assert.That(herd.Add(1L, LivestockTestSupport.Chicken, 10L, 0d), Is.True);
            Assert.That(herd.Feed(2L, 0.1f, 0d), Is.False);
            Assert.That(herd.Water(2L, 0.1f, 0d), Is.False);
            Assert.That(herd.Remove(2L), Is.False);
            Assert.That(herd.Remove(1L), Is.True);
            Assert.That(herd.Count, Is.EqualTo(0));
        }
    }
}
