// Tests: butcher jobs (knife, cooking-level yield) and fetch-water jobs through the WaterNetwork seam.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Farming;
using Zombera.Jobs;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmButcherAndWaterJobTests
    {
        private const string DeerCarcass = "carcass_deer";

        [Test]
        public void ButcherYieldChangesWithCookingLevel()
        {
            var levelOne = ButcherOnce(1);
            var levelHundred = ButcherOnce(100);

            Assert.That(levelOne.Meat, Is.EqualTo(12));
            Assert.That(levelOne.Hide, Is.EqualTo(2));
            Assert.That(levelHundred.Meat, Is.EqualTo(20));
            Assert.That(levelHundred.Hide, Is.EqualTo(4));
            Assert.That(levelHundred.Meat, Is.GreaterThan(levelOne.Meat));
        }

        [Test]
        public void ButcherNeedsAKnife()
        {
            var stores = new MemoryFarmStores();
            stores.Set(DeerCarcass, 1);

            var board = Board(out var worker, stores, ButcherTable());
            board.Post(FarmJobTestKit.ItemJob(
                FarmJobTypes.Butcher,
                0L,
                FarmJobTuning.ButcherMinutes,
                FarmJobHandler.CookingSkillKey,
                new[] { DeerCarcass }));

            var context = FarmJobTestKit.Context();
            Assert.That(board.TryClaimNext(worker, in context, out _), Is.False);
        }

        [Test]
        public void ButcherTakesTheCarcassAndLeavesTheKnife()
        {
            var stores = new MemoryFarmStores();
            stores.Set(FarmItems.Knife, 1);
            stores.Set(DeerCarcass, 1);

            var board = Board(out var worker, stores, ButcherTable());
            board.Post(FarmJobTestKit.ItemJob(
                FarmJobTypes.Butcher,
                0L,
                FarmJobTuning.ButcherMinutes,
                FarmJobHandler.CookingSkillKey,
                new[] { DeerCarcass }));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.ButcherMinutes, FarmJobTestKit.Roster(worker));

            Assert.That(stores.Count(DeerCarcass), Is.EqualTo(0));
            Assert.That(stores.Count(FarmItems.Knife), Is.EqualTo(1));
            Assert.That(stores.Count("mat_meat"), Is.EqualTo(12));
            Assert.That(stores.Count("mat_hide"), Is.EqualTo(2));
        }

        [Test]
        public void UnknownButcheryOutputIsSkippedAndKnownOutputsDeposit()
        {
            var stores = new MemoryFarmStores();
            stores.Set(FarmItems.Knife, 1);
            stores.Set(DeerCarcass, 2);
            stores.MarkUnknown("mat_hide");
            var warnings = new List<string>();
            var board = Board(out var worker, stores, ButcherTable(), null, 1, warnings);

            for (var i = 0; i < 2; i++)
            {
                board.Post(FarmJobTestKit.ItemJob(
                    FarmJobTypes.Butcher,
                    0L,
                    FarmJobTuning.ButcherMinutes,
                    FarmJobHandler.CookingSkillKey,
                    new[] { DeerCarcass }));
                FarmJobTestKit.Claim(board, worker);
                worker.IsAtWorkPoint = true;
                board.AdvanceWork(FarmJobTuning.ButcherMinutes, FarmJobTestKit.Roster(worker));
            }

            Assert.That(stores.Count("mat_meat"), Is.EqualTo(24));
            Assert.That(stores.Count("mat_hide"), Is.EqualTo(0));
            Assert.That(warnings.Count, Is.EqualTo(1));
            StringAssert.Contains("mat_hide", warnings[0]);
        }

        [Test]
        public void FetchWaterDrawsDirtyWaterFromABarrel()
        {
            var pump = new GeneratorFuelPump();
            var water = new WaterNetwork(pump);
            water.AddBarrel(7L, 200f);
            water.AdvanceTo(10d, 1f);

            var stores = new MemoryFarmStores();
            var board = Board(out var worker, stores, ButcherTable(), water);
            board.Post(FarmJobTestKit.ItemJob(
                FarmJobTypes.FetchWater,
                0L,
                FarmJobTuning.FetchWaterMinutes,
                FarmJobHandler.FarmingSkillKey,
                new[] { "barrel", "7", "3" }));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.FetchWaterMinutes, FarmJobTestKit.Roster(worker));

            Assert.That(stores.Count(FarmItems.DirtyWater), Is.EqualTo(3));
            Assert.That(stores.Count(FarmItems.CleanWater), Is.EqualTo(0));
            Assert.That(water.WaterOf(7L), Is.EqualTo(37f).Within(0.001f));
        }

        [Test]
        public void FetchWaterDrawsOneLitrePerItemForAFractionalRequest()
        {
            var pump = new GeneratorFuelPump();
            var water = new WaterNetwork(pump);
            water.AddBarrel(7L, 200f);
            water.AdvanceTo(10d, 1f);
            var stores = new MemoryFarmStores();
            var board = Board(out var worker, stores, ButcherTable(), water);
            board.Post(FarmJobTestKit.ItemJob(
                FarmJobTypes.FetchWater, 0L, FarmJobTuning.FetchWaterMinutes,
                FarmJobHandler.FarmingSkillKey, new[] { "barrel", "7", "0.4" }));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.FetchWaterMinutes, FarmJobTestKit.Roster(worker));

            Assert.That(stores.Count(FarmItems.DirtyWater), Is.EqualTo(1));
            Assert.That(water.WaterOf(7L), Is.EqualTo(39f).Within(0.001f), "one item must cost one litre");
        }

        [Test]
        public void FetchWaterDrawsCleanWaterFromATapAfterTheShutoff()
        {
            var pump = new GeneratorFuelPump();
            var water = new WaterNetwork(pump);
            water.AddGenerator(9L, "house_a");
            water.AddTank(5L, "house_a", 100f);
            water.AdvanceTo(5d, 1f);
            pump.AddFuel("house_a", 1);

            var stores = new MemoryFarmStores();
            var board = Board(out var worker, stores, ButcherTable(), water);
            board.Post(FarmJobTestKit.ItemJob(
                FarmJobTypes.FetchWater,
                0L,
                FarmJobTuning.FetchWaterMinutes,
                FarmJobHandler.FarmingSkillKey,
                new[] { "tap", "house_a", "2", "12", "10" }));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.FetchWaterMinutes, FarmJobTestKit.Roster(worker));

            Assert.That(stores.Count(FarmItems.CleanWater), Is.EqualTo(2));
            Assert.That(stores.Count(FarmItems.DirtyWater), Is.EqualTo(0));
            Assert.That(water.WaterOf(5L), Is.EqualTo(98f).Within(0.001f));
            Assert.That(
                pump.FuelOf("house_a"),
                Is.EqualTo(1f - (2f / GeneratorFuelPump.LitresPerFuel)).Within(0.0001f));
        }

        [Test]
        public void FetchWaterFromADryBarrelDoesNotCreateItems()
        {
            var pump = new GeneratorFuelPump();
            var water = new WaterNetwork(pump);
            water.AddBarrel(7L, 200f);

            var stores = new MemoryFarmStores();
            var board = Board(out var worker, stores, ButcherTable(), water);
            board.Post(FarmJobTestKit.ItemJob(
                FarmJobTypes.FetchWater,
                0L,
                FarmJobTuning.FetchWaterMinutes,
                FarmJobHandler.FarmingSkillKey,
                new[] { "barrel", "7", "3" }));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(FarmJobTuning.FetchWaterMinutes, FarmJobTestKit.Roster(worker));

            Assert.That(stores.Count(FarmItems.DirtyWater), Is.EqualTo(0));
            Assert.That(water.WaterOf(7L), Is.EqualTo(0f).Within(0.001f));
        }

        private static ButcherResult ButcherOnce(int cookingLevel)
        {
            var stores = new MemoryFarmStores();
            stores.Set(FarmItems.Knife, 1);
            stores.Set(DeerCarcass, 1);

            var board = Board(out var worker, stores, ButcherTable(), null, cookingLevel);
            board.Post(FarmJobTestKit.ItemJob(
                FarmJobTypes.Butcher,
                0L,
                FarmJobTuning.ButcherMinutes,
                FarmJobHandler.CookingSkillKey,
                new[] { DeerCarcass }));
            FarmJobTestKit.Claim(board, worker);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(60f, FarmJobTestKit.Roster(worker));
            return new ButcherResult(stores.Count("mat_meat"), stores.Count("mat_hide"));
        }

        private static JobBoard Board(
            out FarmWorker worker,
            MemoryFarmStores stores,
            ButcheryTable table,
            WaterNetwork water = null,
            int cookingLevel = 1,
            List<string> warnings = null)
        {
            worker = new FarmWorker(1L, "w1").WithLevel(FarmJobHandler.CookingSkillKey, cookingLevel);
            System.Action<string> logWarning = null;
            if (warnings != null)
            {
                logWarning = warnings.Add;
            }

            var board = new JobBoard();
            board.RegisterHandler(
                FarmJobTypes.Butcher,
                new FarmJobHandler(
                    FarmJobTypes.Butcher,
                    new FarmField(),
                    new FarmOrders(),
                    stores,
                    null,
                    table,
                    water,
                    null,
                    logWarning));
            board.RegisterHandler(
                FarmJobTypes.FetchWater,
                new FarmJobHandler(
                    FarmJobTypes.FetchWater,
                    new FarmField(),
                    new FarmOrders(),
                    stores,
                    null,
                    table,
                    water));
            FarmJobTestKit.GrantColumn(board, worker);
            return board;
        }

        private static ButcheryTable ButcherTable()
        {
            var errors = new List<string>();
            var table = ButcheryTable.Parse(
                "{\"carcasses\":[{\"carcassItemId\":\"carcass_deer\",\"meatItemId\":\"mat_meat\"," +
                "\"meatQty\":20,\"hideItemId\":\"mat_hide\",\"hideQty\":4}]}",
                errors);
            Assert.That(errors, Is.Empty);
            return table;
        }

        private readonly struct ButcherResult
        {
            public ButcherResult(int meat, int hide)
            {
                Meat = meat;
                Hide = hide;
            }

            public int Meat { get; }

            public int Hide { get; }
        }
    }
}
