// Tests: plant/grow/harvest and water jobs on the real JobBoard: first-tick inputs, interrupt, cancel, XP.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmJobHandlerTests
    {
        [Test]
        public void PlantThenGrowThenHarvestOnTheRealBoard()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 1);

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Plant,
                new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now));
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            FarmJobTestKit.GrantColumn(board, worker);
            var roster = FarmJobTestKit.Roster(worker);

            board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.PlantMinutes, roster);

            FarmPlotView planted;
            Assert.That(field.TryGetPlot(1L, out planted), Is.True);
            Assert.That(planted.CropId, Is.EqualTo("potato"));
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0));

            MakeMature(field, 1L, FarmJobTestKit.Crop(catalog, "potato"));

            board.RegisterHandler(
                FarmJobTypes.Harvest,
                new FarmJobHandler(FarmJobTypes.Harvest, field, orders, stores, catalog, null, null, clock.Now));
            board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Harvest, 1L, FarmJobTuning.HarvestMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.HarvestMinutes, roster);

            Assert.That(stores.Count("crop_potato"), Is.EqualTo(8));
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(2));
            FarmPlotView harvested;
            Assert.That(field.TryGetPlot(1L, out harvested), Is.True);
            Assert.That(harvested.IsEmpty, Is.True);
        }

        [Test]
        public void InterruptAndResumeKeepsProgressAndTakesOneSeed()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 1);

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Plant,
                new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now));
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            FarmJobTestKit.GrantColumn(board, worker);
            var roster = FarmJobTestKit.Roster(worker);

            var id = board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(4f, roster);

            Assert.That(ProgressOf(board, id), Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0));
            Assert.That(board.Release(worker.WorkerId, InterruptReason.Ordered), Is.True);

            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(4f, roster);
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0));
            Assert.That(ProgressOf(board, id), Is.EqualTo(0.8f).Within(0.001f));

            board.AdvanceWork(4f, roster);

            Assert.That(ProgressOf(board, id), Is.EqualTo(-1f));
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0));
            FarmPlotView view;
            Assert.That(field.TryGetPlot(1L, out view), Is.True);
            Assert.That(view.CropId, Is.EqualTo("potato"));
        }

        [Test]
        public void CancelBeforeProgressRefundsTheSeed()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 1);

            var board = new JobBoard();
            var handler = new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now);
            board.RegisterHandler(FarmJobTypes.Plant, handler);
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            FarmJobTestKit.GrantColumn(board, worker);

            var id = board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);

            JobView view;
            Assert.That(board.TryGetJob(id, out view), Is.True);
            Assert.That(handler.Tick(worker, in view, 3f), Is.EqualTo(WorkResult.Continue));
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0));

            Assert.That(board.Cancel(id, "test cancel"), Is.True);
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(1));
            FarmPlotView plot;
            Assert.That(field.TryGetPlot(1L, out plot), Is.True);
            Assert.That(plot.IsEmpty, Is.True);
        }

        [Test]
        public void CancelAfterProgressKeepsWhatItTook()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 1);

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Plant,
                new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now));
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            FarmJobTestKit.GrantColumn(board, worker);

            var id = board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(4f, FarmJobTestKit.Roster(worker));
            Assert.That(ProgressOf(board, id), Is.GreaterThan(0f));

            Assert.That(board.Cancel(id, "test cancel"), Is.True);
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0));
        }

        [Test]
        public void HarvestWithFullStoresLeavesThePlotMature()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            MakeMature(field, 1L, FarmJobTestKit.Crop(catalog, "potato"));

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Harvest,
                new FarmJobHandler(FarmJobTypes.Harvest, field, orders, stores, catalog, null, null, clock.Now));
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            FarmJobTestKit.GrantColumn(board, worker);
            var roster = FarmJobTestKit.Roster(worker);

            board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Harvest, 1L, FarmJobTuning.HarvestMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;

            stores.RefuseAdds = true;
            board.AdvanceWork(FarmJobTuning.HarvestMinutes, roster);

            FarmPlotView stillMature;
            Assert.That(field.TryGetPlot(1L, out stillMature), Is.True);
            Assert.That(stillMature.Stage, Is.EqualTo(CropStage.Mature));
            Assert.That(stillMature.CropId, Is.EqualTo("potato"));
            Assert.That(stores.Count("crop_potato"), Is.EqualTo(0));

            stores.RefuseAdds = false;
            board.AdvanceWork(FarmJobTuning.HarvestMinutes, roster);

            FarmPlotView harvested;
            Assert.That(field.TryGetPlot(1L, out harvested), Is.True);
            Assert.That(harvested.IsEmpty, Is.True);
            Assert.That(stores.Count("crop_potato"), Is.EqualTo(8));
        }

        [Test]
        public void FarmingHundredYieldsMoreThanFarmingOne()
        {
            var levelOne = HarvestOnce(1);
            var levelHundred = HarvestOnce(100);

            Assert.That(levelOne, Is.EqualTo(8));
            Assert.That(levelHundred, Is.EqualTo(12));
            Assert.That(levelHundred, Is.GreaterThan(levelOne));
        }

        [Test]
        public void BoardLedgerTotalsOnlyTheLabourXp()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 1);

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Plant,
                new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now));
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            FarmJobTestKit.GrantColumn(board, worker);
            var roster = FarmJobTestKit.Roster(worker);

            board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;

            var awarded = 0f;
            var skills = new List<string>();
            board.XpAwarded += (workerId, skillKey, xp) =>
            {
                awarded += xp;
                skills.Add(skillKey);
            };

            board.AdvanceWork(4f, roster);
            board.AdvanceWork(4f, roster);
            board.AdvanceWork(4f, roster);

            var expected = new XpLedger();
            var ownerKey = OwnerKey.Pack(OwnerKind.Structure, 1L);
            var ledgerTotal = expected.Award(worker.WorkerId, ownerKey, 4f / 60f, 4f);
            ledgerTotal += expected.Award(worker.WorkerId, ownerKey, 4f / 60f, 4f);

            Assert.That(awarded, Is.EqualTo(ledgerTotal).Within(0.0001f));
            Assert.That(skills.Count, Is.EqualTo(2));
            Assert.That(skills[0], Is.EqualTo(FarmJobHandler.FarmingSkillKey));
            Assert.That(skills[1], Is.EqualTo(FarmJobHandler.FarmingSkillKey));
        }

        [Test]
        public void WaterJobTakesDirtyWaterAtFirstWorkAndWetsThePlot()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            field.Plant(1L, FarmJobTestKit.Crop(catalog, "potato"), 0d);
            orders.Set(1L, "potato");
            stores.Set(FarmItems.DirtyWater, 1);

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Water,
                new FarmJobHandler(FarmJobTypes.Water, field, orders, stores, catalog, null, null, clock.Now));
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            FarmJobTestKit.GrantColumn(board, worker);
            var roster = FarmJobTestKit.Roster(worker);

            board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Water, 1L, FarmJobTuning.WaterMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.WaterMinutes, roster);

            Assert.That(stores.Count(FarmItems.DirtyWater), Is.EqualTo(0));
            FarmPlotView view;
            Assert.That(field.TryGetPlot(1L, out view), Is.True);
            Assert.That(view.IsWet(0d), Is.True);
            Assert.That(view.CropId, Is.EqualTo("potato"));
        }

        // S2: a job restored with progress already spent its seed before the save; a new session must not take another.
        [Test]
        public void RestoredMidWorkPlantDoesNotTakeASecondSeed()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 2);
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            var roster = FarmJobTestKit.Roster(worker);
            var board = new JobBoard();
            board.RegisterHandler(FarmJobTypes.Plant,
                new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now));
            FarmJobTestKit.GrantColumn(board, worker);
            board.Post(FarmJobTestKit.PlotJob(FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(1f, roster);
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(1));

            var loaded = new JobBoard();
            loaded.RegisterHandler(FarmJobTypes.Plant,
                new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now));
            loaded.Restore(board.Capture());
            // The poster re-posts its open work after a load, which rebinds the saved job.
            loaded.Post(FarmJobTestKit.PlotJob(FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.GrantColumn(loaded, worker);
            FarmJobTestKit.Claim(loaded, worker);
            loaded.AdvanceWork(FarmJobTuning.PlantMinutes, roster);

            Assert.That(stores.Count("seed_potato"), Is.EqualTo(1), "one plant job spends exactly one seed");
            Assert.That(field.TryGetPlot(1L, out var planted), Is.True);
            Assert.That(planted.CropId, Is.EqualTo("potato"));
        }

        // S2: loading an earlier save in the same session must drop the handler's memory of the seed it took since.
        [Test]
        public void RestoreToAnEarlierSaveForgetsTheSeedTakenSince()
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            field.AddPlot(1L, 0d);
            orders.Set(1L, "potato");
            stores.Set("seed_potato", 1);
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", 1);
            var roster = FarmJobTestKit.Roster(worker);
            var board = new JobBoard();
            board.RegisterHandler(FarmJobTypes.Plant,
                new FarmJobHandler(FarmJobTypes.Plant, field, orders, stores, catalog, null, null, clock.Now));
            FarmJobTestKit.GrantColumn(board, worker);
            board.Post(FarmJobTestKit.PlotJob(FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            var save = board.Capture();
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(1f, roster);
            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0));

            board.Restore(save);
            stores.Set("seed_potato", 1);
            board.Post(FarmJobTestKit.PlotJob(FarmJobTypes.Plant, 1L, FarmJobTuning.PlantMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.GrantColumn(board, worker);
            FarmJobTestKit.Claim(board, worker);
            board.AdvanceWork(FarmJobTuning.PlantMinutes, roster);

            Assert.That(stores.Count("seed_potato"), Is.EqualTo(0), "the restored job takes the saved seed");
            Assert.That(field.TryGetPlot(1L, out var planted), Is.True);
            Assert.That(planted.CropId, Is.EqualTo("potato"));
        }

        private static int HarvestOnce(int farmingLevel)
        {
            var catalog = Catalog();
            var field = new FarmField();
            var orders = new FarmOrders();
            var stores = new MemoryFarmStores();
            var clock = new FarmClock();
            MakeMature(field, 1L, FarmJobTestKit.Crop(catalog, "potato"));

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Harvest,
                new FarmJobHandler(FarmJobTypes.Harvest, field, orders, stores, catalog, null, null, clock.Now));
            var worker = new FarmWorker(1L, "w1").WithLevel("farming", farmingLevel);
            FarmJobTestKit.GrantColumn(board, worker);

            board.Post(FarmJobTestKit.PlotJob(
                FarmJobTypes.Harvest, 1L, FarmJobTuning.HarvestMinutes, FarmJobHandler.FarmingSkillKey));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(60f, FarmJobTestKit.Roster(worker));
            return stores.Count("crop_potato");
        }

        private static void MakeMature(FarmField field, long plotId, CropDef def)
        {
            if (!field.TryGetPlot(plotId, out _))
            {
                field.AddPlot(plotId, 0d);
            }

            field.Plant(plotId, def, 0d);
            field.Water(plotId, 0d);
            for (var hour = 1; hour <= 130; hour++)
            {
                field.AdvanceTo(hour, 1f);
            }

            FarmPlotView view;
            Assert.That(field.TryGetPlot(plotId, out view), Is.True);
            Assert.That(view.Stage, Is.EqualTo(CropStage.Mature));
        }

        private static float ProgressOf(JobBoard board, JobId id)
        {
            JobView view;
            return board.TryGetJob(id, out view) ? view.Progress01 : -1f;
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
