// Tests: clearing a mature plot's order keeps it managed, so it is harvested but never replanted.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmOrderHarvestTests
    {
        [Test]
        public void ClearingAMaturePlotsOrderStillPostsHarvestAndStopsReplanting()
        {
            var errors = new List<string>();
            var catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);

            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var posting = new RecordingFarmPosting();
            var poster = new FarmJobPoster(posting);

            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            orders.MarkManaged(1L);
            field.Plant(1L, FarmJobTestKit.Crop(catalog, "potato"), 0d);
            for (var hour = 1; hour <= 130; hour++)
            {
                field.AdvanceTo(hour, 1f);
            }

            FarmPlotView view;
            Assert.That(field.TryGetPlot(1L, out view), Is.True);
            Assert.That(view.Stage, Is.EqualTo(CropStage.Mature));

            Assert.That(orders.Clear(1L), Is.True);
            Assert.That(orders.TryGet(1L, out _), Is.False);
            Assert.That(orders.PlotIds, Does.Contain(1L));

            // Seeds are available, so a cleared managed plot would replant if the old Clear() dropped it.
            stores.Set("seed_potato", 5);
            poster.Tick(200d, field, orders, stores, catalog);
            poster.Tick(201d, field, orders, stores, catalog);

            Assert.That(posting.CountOf(1L, FarmJobTypes.Harvest), Is.EqualTo(1));
            Assert.That(posting.CountOf(1L, FarmJobTypes.Plant), Is.EqualTo(0));
        }
    }
}
