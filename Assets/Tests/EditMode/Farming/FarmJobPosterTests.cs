// Tests: the hourly farm poster posts one open job per plot and type, and FarmOrders save/restore/clear.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmJobPosterTests
    {
        [Test]
        public void PosterPostsOneOpenJobPerPlotAndTypeOverManyTicks()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var posting = new RecordingFarmPosting();
            var poster = new FarmJobPoster(posting);

            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 1);
            stores.Set(FarmItems.DirtyWater, 1);

            for (var hour = 0; hour < 50; hour++)
            {
                poster.Tick(hour, field, orders, stores, catalog);
            }

            Assert.That(posting.CountOf(1L, FarmJobTypes.Plant), Is.EqualTo(1));
            Assert.That(posting.CountOf(1L, FarmJobTypes.Water), Is.EqualTo(0));
            Assert.That(posting.CountOf(1L, FarmJobTypes.Harvest), Is.EqualTo(0));
            Assert.That(posting.Posts[0].WorkMinutes, Is.EqualTo(FarmJobTuning.PlantMinutes));

            field.Plant(1L, FarmJobTestKit.Crop(catalog, "potato"), 0d);
            for (var hour = 0; hour < 50; hour++)
            {
                poster.Tick(hour, field, orders, stores, catalog);
            }

            Assert.That(posting.CountOf(1L, FarmJobTypes.Water), Is.EqualTo(1));
            Assert.That(posting.CountOf(1L, FarmJobTypes.Harvest), Is.EqualTo(0));
            Assert.That(posting.Posts[1].WorkMinutes, Is.EqualTo(FarmJobTuning.WaterMinutes));

            for (var hour = 1; hour <= 130; hour++)
            {
                field.AdvanceTo(hour, 1f);
            }

            for (var hour = 130; hour < 200; hour++)
            {
                poster.Tick(hour, field, orders, stores, catalog);
            }

            Assert.That(posting.CountOf(1L, FarmJobTypes.Harvest), Is.EqualTo(1));
            Assert.That(posting.CountOf(1L, FarmJobTypes.Water), Is.EqualTo(1));
            Assert.That(posting.Posts.Count, Is.EqualTo(3));
            Assert.That(posting.Posts[2].WorkMinutes, Is.EqualTo(FarmJobTuning.HarvestMinutes));
        }

        [Test]
        public void PosterSkipsMissingInputsAndMissingOrders()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var posting = new RecordingFarmPosting();
            var poster = new FarmJobPoster(posting);

            field.AddPlot(1L, 0d);
            poster.Tick(0d, field, orders, stores, catalog);
            Assert.That(posting.Posts.Count, Is.EqualTo(0));

            orders.Set(1L, "potato");
            poster.Tick(0d, field, orders, stores, catalog);
            Assert.That(posting.CountOf(1L, FarmJobTypes.Plant), Is.EqualTo(0));

            stores.Set("seed_potato", 1);
            poster.Tick(1d, field, orders, stores, catalog);
            Assert.That(posting.CountOf(1L, FarmJobTypes.Plant), Is.EqualTo(1));

            field.Plant(1L, FarmJobTestKit.Crop(catalog, "potato"), 0d);
            poster.Tick(1d, field, orders, stores, catalog);
            Assert.That(posting.CountOf(1L, FarmJobTypes.Water), Is.EqualTo(0));

            stores.Set(FarmItems.DirtyWater, 1);
            poster.Tick(1d, field, orders, stores, catalog);
            Assert.That(posting.CountOf(1L, FarmJobTypes.Water), Is.EqualTo(1));

            field.Water(1L, 100d);
            poster.Tick(2d, field, orders, stores, catalog);
            Assert.That(posting.CountOf(1L, FarmJobTypes.Water), Is.EqualTo(1));
        }

        [Test]
        public void PosterSkipsPlotsThatAreNotInTheField()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var posting = new RecordingFarmPosting();
            var poster = new FarmJobPoster(posting);

            orders.Set(42L, "potato");
            stores.Set("seed_potato", 5);

            poster.Tick(0d, field, orders, stores, catalog);

            Assert.That(posting.Posts.Count, Is.EqualTo(0));
        }

        [Test]
        public void FarmOrdersSetClearAndRoundTrip()
        {
            var catalog = Catalog();
            var orders = new FarmOrders();
            Assert.That(orders.Set(1L, "potato"), Is.True);
            Assert.That(orders.Set(2L, "corn"), Is.True);
            Assert.That(orders.Count, Is.EqualTo(2));
            Assert.That(orders.PlotIds[0], Is.EqualTo(1L));
            Assert.That(orders.PlotIds[1], Is.EqualTo(2L));

            string crop;
            Assert.That(orders.TryGet(1L, out crop), Is.True);
            Assert.That(crop, Is.EqualTo("potato"));

            var saved = orders.ToSave();
            Assert.That(saved.orders.Count, Is.EqualTo(2));

            var restored = new FarmOrders();
            var warnings = new List<string>();
            Assert.That(restored.Restore(saved, catalog, warnings), Is.EqualTo(2));
            Assert.That(warnings, Is.Empty);
            Assert.That(restored.TryGet(2L, out crop), Is.True);
            Assert.That(crop, Is.EqualTo("corn"));

            Assert.That(restored.Clear(1L), Is.True);
            Assert.That(restored.Count, Is.EqualTo(1));
            Assert.That(restored.PlotIds.Count, Is.EqualTo(1));
            Assert.That(restored.TryGet(1L, out crop), Is.False);
            Assert.That(restored.Clear(1L), Is.False);
        }

        [Test]
        public void FarmOrdersRestoreSkipsUnknownCropsAndDuplicates()
        {
            var catalog = Catalog();
            var saved = new FarmOrdersSaveData();
            saved.orders.Add(new FarmOrderSaveData { plotId = 1L, cropId = "potato" });
            saved.orders.Add(new FarmOrderSaveData { plotId = 1L, cropId = "corn" });
            saved.orders.Add(new FarmOrderSaveData { plotId = 2L, cropId = "unknown_crop" });
            saved.orders.Add(new FarmOrderSaveData { plotId = 3L, cropId = string.Empty });

            var orders = new FarmOrders();
            var warnings = new List<string>();
            Assert.That(orders.Restore(saved, catalog, warnings), Is.EqualTo(1));
            Assert.That(warnings.Count, Is.EqualTo(3));
            Assert.That(orders.Count, Is.EqualTo(1));
        }

        private static CropCatalog Catalog()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);
            return catalog;
        }
    }
}
