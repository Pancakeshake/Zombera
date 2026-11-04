// Tests: livestock save round trip, old saves without a herd, backward clock, FarmWorld wiring and allocations.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class LivestockSaveTests
    {
        [Test]
        public void SaveRoundTripKeepsBuffersFractionsAndPenCounts()
        {
            var catalog = LivestockTestSupport.Fixture();
            var herd = BuildTwoChickenHerd(catalog);

            var save = herd.ToSave();
            Assert.That(save.animals.Count, Is.EqualTo(2));
            Assert.That(save.pens.Count, Is.EqualTo(1));

            var restored = new LivestockHerd(catalog);
            var warnings = new List<string>();
            Assert.That(restored.Restore(save, catalog, warnings), Is.EqualTo(2));
            Assert.That(warnings, Is.Empty);

            AssertAnimalEqual(save.animals[0], restored, 1L);
            AssertAnimalEqual(save.animals[1], restored, 2L);
            Assert.That(restored.ProductCountOf(7L, LivestockTestSupport.Egg), Is.EqualTo(2));
            Assert.That(restored.DaysUnfed(1L, 68d), Is.EqualTo(32d / 24d).Within(0.001d));
            Assert.That(restored.DaysUnfed(2L, 68d), Is.EqualTo(0d).Within(0.001d));
        }

        [Test]
        public void OldSaveWithoutLivestockStartsAnEmptyHerd()
        {
            var catalog = LivestockTestSupport.Fixture();
            var world = new FarmWorld(null, 1, catalog);
            Assert.That(world.Livestock.Add(1L, LivestockTestSupport.Chicken, 7L, 0d), Is.True);

            var warnings = new List<string>();
            Assert.That(world.Restore(new FarmWorldSaveData { livestock = null }, warnings), Is.EqualTo(0));
            Assert.That(warnings, Is.Empty);
            Assert.That(world.Livestock.Count, Is.EqualTo(0));
            Assert.That(new FarmWorldSaveData().livestock, Is.Null);
        }

        [Test]
        public void UnknownSpeciesSurvivesRestoreAndTheNextSaveInert()
        {
            var catalog = LivestockTestSupport.Fixture();
            var row = new LivestockAnimalSaveData
            {
                animalId = 5L,
                species = "dragon",
                penId = 7L,
                fedKg = 1.5f,
                waterL = 2.5f,
                productFraction = 0.25d,
                emptySinceHours = 12d,
                lastUpdatedHours = 34d
            };
            var data = new LivestockSaveData { animals = new List<LivestockAnimalSaveData> { row } };
            var herd = new LivestockHerd(catalog);
            var warnings = new List<string>();

            Assert.That(herd.Restore(data, catalog, warnings), Is.EqualTo(1));
            Assert.That(warnings.Count, Is.EqualTo(1));
            StringAssert.Contains("unknown species 'dragon'", warnings[0]);
            Assert.That(herd.Count, Is.EqualTo(1));

            var saved = herd.ToSave();
            Assert.That(saved.animals.Count, Is.EqualTo(1));
            AssertRowEqual(row, saved.animals[0]);

            herd.AdvanceTo(2000d);
            Assert.That(herd.FedKgOf(5L), Is.EqualTo(1.5f).Within(0.0001f));
            Assert.That(herd.WaterLOf(5L), Is.EqualTo(2.5f).Within(0.0001f));
            Assert.That(herd.ProductFractionOf(5L), Is.EqualTo(0.25d).Within(0.0000001d));
            Assert.That(herd.TakeProducts(7L, new List<LivestockProduct>()), Is.EqualTo(0));

            var next = herd.ToSave();
            Assert.That(next.animals.Count, Is.EqualTo(1));
            Assert.That(next.animals[0].species, Is.EqualTo("dragon"));
            Assert.That(next.animals[0].fedKg, Is.EqualTo(1.5f).Within(0.0001f));
            Assert.That(next.animals[0].waterL, Is.EqualTo(2.5f).Within(0.0001f));
            Assert.That(next.animals[0].productFraction, Is.EqualTo(0.25d).Within(0.0000001d));
        }

        [Test]
        public void ShippedWildlifeDataParsesWithExpectedCounts()
        {
            var butcheryErrors = new List<string>();
            var butchery = ButcheryTable.Parse(File.ReadAllText(TestPaths.ButcheryJsonPath), butcheryErrors);
            Assert.That(butcheryErrors, Is.Empty, string.Join("; ", butcheryErrors));
            Assert.That(butchery.Count, Is.EqualTo(13));

            var livestockErrors = new List<string>();
            var livestock = LivestockCatalog.Parse(
                File.ReadAllText(TestPaths.LivestockJsonPath),
                livestockErrors);
            Assert.That(livestockErrors, Is.Empty, string.Join("; ", livestockErrors));
            Assert.That(livestock.Count, Is.EqualTo(5));
            Assert.That(livestock.Feeds.Count, Is.EqualTo(5));
        }

        [Test]
        public void FarmWorldAdvancesAndSavesTheHerd()
        {
            var catalog = LivestockTestSupport.Fixture();
            var world = new FarmWorld(null, 1, catalog);
            world.Livestock.Add(1L, LivestockTestSupport.Chicken, 7L, 0d);
            world.Livestock.Feed(1L, 0.2f, 0d);
            world.Livestock.Water(1L, 0.4f, 0d);
            world.AdvanceTo(48d, 0f);

            var save = world.ToSave();
            Assert.That(save.livestock, Is.Not.Null);
            Assert.That(save.livestock.animals.Count, Is.EqualTo(1));

            var restored = new FarmWorld(null, 1, catalog);
            var warnings = new List<string>();
            Assert.That(restored.Restore(save, warnings), Is.EqualTo(0));
            Assert.That(warnings, Is.Empty);
            Assert.That(restored.Livestock.Count, Is.EqualTo(1));
            Assert.That(restored.Livestock.ProductCountOf(7L, LivestockTestSupport.Egg), Is.EqualTo(1));
        }

        [Test]
        public void BackwardClockChangesNothingButTheRebasedHour()
        {
            var herd = new LivestockHerd(LivestockTestSupport.Fixture());
            herd.Add(1L, LivestockTestSupport.Chicken, 10L, 0d);
            herd.Feed(1L, 0.2f, 0d);
            herd.Water(1L, 1f, 0d);
            herd.AdvanceTo(100d);

            var before = herd.ToSave();
            herd.AdvanceTo(50d);
            var after = herd.ToSave();

            Assert.That(after.animals.Count, Is.EqualTo(1));
            Assert.That(after.animals[0].lastUpdatedHours, Is.EqualTo(50d));
            Assert.That(after.animals[0].fedKg, Is.EqualTo(before.animals[0].fedKg));
            Assert.That(after.animals[0].waterL, Is.EqualTo(before.animals[0].waterL));
            Assert.That(after.animals[0].productFraction, Is.EqualTo(before.animals[0].productFraction));
            Assert.That(after.animals[0].emptySinceHours, Is.EqualTo(before.animals[0].emptySinceHours));
            Assert.That(after.pens.Count, Is.EqualTo(before.pens.Count));
            Assert.That(herd.ProductCountOf(10L, LivestockTestSupport.Egg), Is.EqualTo(1));
        }

        [Test]
        public void AdvanceToOverOneThousandAnimalsAllocatesNothing()
        {
            var catalog = LivestockTestSupport.Fixture();
            var herd = new LivestockHerd(catalog);
            for (var i = 0; i < 1000; i++)
            {
                var animalId = (long)i;
                Assert.That(herd.Add(animalId, LivestockTestSupport.Chicken, i % 10, 0d), Is.True);
                herd.Feed(animalId, 0.2f, 0d);
                herd.Water(animalId, 0.4f, 0d);
            }

            herd.AdvanceTo(1d);

            var before = GC.GetAllocatedBytesForCurrentThread();
            herd.AdvanceTo(2d);
            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.EqualTo(0));
            Assert.That(herd.Count, Is.EqualTo(1000));
        }

        private static LivestockHerd BuildTwoChickenHerd(LivestockCatalog catalog)
        {
            var herd = new LivestockHerd(catalog);
            herd.Add(1L, LivestockTestSupport.Chicken, 7L, 0d);
            herd.Feed(1L, 0.15f, 0d);
            herd.Water(1L, 0.3f, 0d);
            herd.AdvanceTo(20d);

            herd.Add(2L, LivestockTestSupport.Chicken, 7L, 20d);
            herd.Feed(2L, 0.2f, 20d);
            herd.Water(2L, 0.4f, 20d);
            herd.AdvanceTo(68d);
            return herd;
        }

        private static void AssertRowEqual(LivestockAnimalSaveData expected, LivestockAnimalSaveData actual)
        {
            Assert.That(actual.animalId, Is.EqualTo(expected.animalId));
            Assert.That(actual.species, Is.EqualTo(expected.species));
            Assert.That(actual.penId, Is.EqualTo(expected.penId));
            Assert.That(actual.fedKg, Is.EqualTo(expected.fedKg).Within(0.0001f));
            Assert.That(actual.waterL, Is.EqualTo(expected.waterL).Within(0.0001f));
            Assert.That(actual.productFraction, Is.EqualTo(expected.productFraction).Within(0.0000001d));
            Assert.That(actual.emptySinceHours, Is.EqualTo(expected.emptySinceHours).Within(0.0001d));
            Assert.That(actual.lastUpdatedHours, Is.EqualTo(expected.lastUpdatedHours).Within(0.0001d));
        }

        private static void AssertAnimalEqual(
            LivestockAnimalSaveData expected,
            LivestockHerd restored,
            long animalId)
        {
            Assert.That(restored.FedKgOf(animalId), Is.EqualTo(expected.fedKg).Within(0.0001f));
            Assert.That(restored.WaterLOf(animalId), Is.EqualTo(expected.waterL).Within(0.0001f));
            Assert.That(restored.ProductFractionOf(animalId), Is.EqualTo(expected.productFraction).Within(0.0000001d));
        }
    }
}
