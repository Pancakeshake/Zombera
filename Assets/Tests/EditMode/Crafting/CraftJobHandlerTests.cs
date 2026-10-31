// PLAN.md §13: gate, atomic first-tick take, multi-completion in one Tick, XP falloff, refunds.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class CraftJobHandlerTests
    {
        private RecipeCatalog _catalog;
        private BillLedger _ledger;
        private RepeatCraftFalloff _falloff;
        private CraftJobHandler _handler;
        private FakeCraftStores _stores;
        private StationRegistry _stations;
        private CraftCompletion[] _completions;

        [SetUp]
        public void SetUp()
        {
            List<string> errors;
            _catalog = RecipeCatalog.Parse(
                CatalogTestData.Catalog(
                    CatalogTestData.Recipe(
                        id: "r1",
                        inputs: "[{\"defId\":\"wood\",\"qty\":2}]",
                        outputs: "[{\"defId\":\"plank\",\"qty\":1}]",
                        workMinutes: "10",
                        qualityMode: "None",
                        extra: ",\"xpBase\":5"),
                    CatalogTestData.Recipe(
                        id: "r2",
                        inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                        outputs: "[{\"defId\":\"stick\",\"qty\":1}]",
                        workMinutes: "5",
                        qualityMode: "None",
                        extra: ",\"xpBase\":5"),
                    CatalogTestData.Recipe(
                        id: "r3",
                        inputs: "[{\"defId\":\"wood\",\"qty\":3}]",
                        outputs: "[{\"defId\":\"beam\",\"qty\":1}]",
                        workMinutes: "5",
                        qualityMode: "None"),
                    CatalogTestData.Recipe(
                        id: "rstation",
                        inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                        outputs: "[{\"defId\":\"gear\",\"qty\":1}]",
                        stationType: "workbench",
                        stationTier: 2,
                        workMinutes: "5",
                        qualityMode: "None"),
                    CatalogTestData.Recipe(
                        id: "rlevel",
                        inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                        outputs: "[{\"defId\":\"relic\",\"qty\":1}]",
                        workMinutes: "5",
                        minLevel: "10",
                        qualityMode: "None"),
                    CatalogTestData.Recipe(
                        id: "rrolled",
                        inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                        outputs: "[{\"defId\":\"fine\",\"qty\":1}]",
                        workMinutes: "5",
                        qualityMode: "Rolled")),
                out errors);

            _ledger = new BillLedger();
            _falloff = new RepeatCraftFalloff();
            _handler = new CraftJobHandler(_catalog, _ledger, _falloff);
            _stores = new FakeCraftStores();
            _stations = new StationRegistry();
            _completions = new CraftCompletion[8];
        }

        private static CraftBill Bill(string recipeId, int count)
        {
            return new CraftBill { BillId = "bill_1", RecipeId = recipeId, Mode = CraftBillMode.Count, Count = count };
        }

        private int Tick(CraftBill bill, ref float progress, float dt, float level, IRandomSource random)
        {
            return _handler.Tick(bill, ref progress, dt, level, _stations, _stores, null, random, _completions);
        }

        private int Tick(CraftBill bill, ref float progress, float dt)
        {
            return Tick(bill, ref progress, dt, 1f, new FixedRandomSource(0.5f));
        }

        [Test]
        public void CanStartWithInputs()
        {
            _stores.Seed("wood", 2, 1);
            CraftBlockReason reason;
            Assert.That(_handler.CanStart(Bill("r1", 1), 1f, _stations, _stores, null, out reason), Is.True);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.None));
        }

        [Test]
        public void CanStartWithoutInputsReportsMissingInputs()
        {
            CraftBlockReason reason;
            Assert.That(_handler.CanStart(Bill("r1", 1), 1f, _stations, _stores, null, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.MissingInputs));
        }

        [Test]
        public void CanStartRejectsLowCraftingLevel()
        {
            _stores.Seed("wood", 1, 1);
            CraftBlockReason reason;
            Assert.That(_handler.CanStart(Bill("rlevel", 1), 9f, _stations, _stores, null, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.LevelTooLow));
        }

        [Test]
        public void CanStartRejectsMissingStation()
        {
            _stores.Seed("wood", 1, 1);
            var bill = Bill("rstation", 1);
            bill.StationId = "bench";
            CraftBlockReason reason;
            Assert.That(_handler.CanStart(bill, 1f, _stations, _stores, null, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.StationRequired));
        }

        [Test]
        public void CanStartRejectsLowStationTier()
        {
            _stores.Seed("wood", 1, 1);
            _stations.Register("bench", StationTypes.Workbench, 1, System.Numerics.Vector3.Zero, "");
            var bill = Bill("rstation", 1);
            bill.StationId = "bench";
            CraftBlockReason reason;
            Assert.That(_handler.CanStart(bill, 1f, _stations, _stores, null, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.StationTierTooLow));
        }

        [Test]
        public void CanStartWithSufficientStation()
        {
            _stores.Seed("wood", 1, 1);
            _stations.Register("bench", StationTypes.Workbench, 2, System.Numerics.Vector3.Zero, "");
            var bill = Bill("rstation", 1);
            bill.StationId = "bench";
            CraftBlockReason reason;
            Assert.That(_handler.CanStart(bill, 1f, _stations, _stores, null, out reason), Is.True);
        }

        [Test]
        public void TickCompletesOnceAfterEnoughWork()
        {
            _stores.Seed("wood", 2, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            var completed = Tick(bill, ref progress, 10f);

            Assert.That(completed, Is.EqualTo(1));
            Assert.That(bill.Done, Is.EqualTo(1));
            Assert.That(progress, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(_stores.Count("plank"), Is.EqualTo(1));
        }

        [Test]
        public void TickPartialWorkKeepsProgressAndHeldInputs()
        {
            _stores.Seed("wood", 4, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            var completed = Tick(bill, ref progress, 4f);

            Assert.That(completed, Is.EqualTo(0));
            Assert.That(progress, Is.EqualTo(4f).Within(1e-5f));
            Assert.That(bill.Done, Is.EqualTo(0));
            Assert.That(_stores.Count("wood"), Is.EqualTo(2));
        }

        [Test]
        public void TickSecondCallCompletesTheHeldCraft()
        {
            _stores.Seed("wood", 4, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 4f);
            var completed = Tick(bill, ref progress, 6f);

            Assert.That(completed, Is.EqualTo(1));
            Assert.That(progress, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(_stores.TakeCalls, Is.EqualTo(1));
        }

        [Test]
        public void TickDoesNotRescaleDtWork()
        {
            _stores.Seed("wood", 2, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 4f, 100f, new FixedRandomSource(0.5f));
            Assert.That(progress, Is.EqualTo(4f).Within(1e-5f));
        }

        [Test]
        public void LargeTickCompletesManyCraftsInOneCall()
        {
            _stores.Seed("wood", 20, 1);
            var bill = Bill("r1", 5);
            var progress = 0f;
            var completed = Tick(bill, ref progress, 1000f);

            Assert.That(completed, Is.EqualTo(5));
            Assert.That(bill.Done, Is.EqualTo(5));
            Assert.That(_stores.Count("plank"), Is.EqualTo(5));
            Assert.That(_completions[0].RecipeId, Is.EqualTo("r1"));
        }

        [Test]
        public void LargeTickStopsAtCountEvenWithInputs()
        {
            _stores.Seed("wood", 100, 1);
            var bill = Bill("r1", 3);
            var progress = 0f;
            Assert.That(Tick(bill, ref progress, 1000f), Is.EqualTo(3));
            Assert.That(bill.Done, Is.EqualTo(3));
            Assert.That(_stores.Count("wood"), Is.EqualTo(94));
        }

        [Test]
        public void LargeTickStopsWhenInputsRunOut()
        {
            _stores.Seed("wood", 3, 1);
            var bill = Bill("r1", 5);
            var progress = 0f;
            var completed = Tick(bill, ref progress, 1000f);

            Assert.That(completed, Is.EqualTo(1));
            Assert.That(bill.Done, Is.EqualTo(1));
            Assert.That(_stores.Count("wood"), Is.EqualTo(1));
        }

        [Test]
        public void CompatibleOneInputRecipeRunsUntilInputsRunOut()
        {
            _stores.Seed("wood", 3, 1);
            var bill = new CraftBill { BillId = "bill_1", RecipeId = "r2", Mode = CraftBillMode.Forever };
            var progress = 0f;
            Assert.That(Tick(bill, ref progress, 1000f), Is.EqualTo(3));
        }

        [Test]
        public void UntilStockStopsWhenOutputStockIsReached()
        {
            _stores.Seed("wood", 20, 1);
            var bill = new CraftBill
            {
                BillId = "bill_1",
                RecipeId = "r1",
                Mode = CraftBillMode.UntilStock,
                Count = 2
            };
            var progress = 0f;
            var completed = Tick(bill, ref progress, 1000f);
            Assert.That(completed, Is.EqualTo(2));
            Assert.That(_stores.Count("plank"), Is.EqualTo(2));
        }

        [Test]
        public void AtomicTakeFailureLeavesStoresUntouched()
        {
            _stores.Seed("wood", 4, 1);
            var before = _stores.Describe();
            _stores.AllowTake = false;
            var bill = Bill("r1", 1);
            var progress = 0f;

            Assert.That(Tick(bill, ref progress, 10f), Is.EqualTo(0));
            Assert.That(_stores.Describe(), Is.EqualTo(before));
            Assert.That(_ledger.HasHeld("bill_1"), Is.False);
        }

        [Test]
        public void FirstTickConsumesInputsExactlyOnce()
        {
            _stores.Seed("wood", 4, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 1f);
            Tick(bill, ref progress, 1f);
            Assert.That(_stores.TakeCalls, Is.EqualTo(1));
        }

        [Test]
        public void HeldInputsRoundtripThroughTheLedger()
        {
            _stores.Seed("wood", 4, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 4f);

            IReadOnlyList<TakenItem> held;
            Assert.That(_ledger.TryGetHeld("bill_1", out held), Is.True);
            Assert.That(held.Count, Is.EqualTo(1));
            Assert.That(held[0].DefId, Is.EqualTo("wood"));
            Assert.That(held[0].Qty, Is.EqualTo(2));
        }

        [Test]
        public void CanStartWhileHeldEvenWhenTheBagIsEmpty()
        {
            _stores.Seed("wood", 2, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 4f);

            CraftBlockReason reason;
            Assert.That(_handler.CanStart(bill, 1f, _stations, _stores, null, out reason), Is.True);
        }

        [Test]
        public void XpUsesRepeatCraftFalloffPerCompletion()
        {
            _stores.Seed("wood", 10, 1);
            var bill = Bill("r1", 2);
            var progress = 0f;
            Tick(bill, ref progress, 1000f);

            Assert.That(_completions[0].XpAwarded, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(_completions[1].XpAwarded, Is.EqualTo(3f).Within(1e-4f));
        }

        [Test]
        public void QualityModeNoneWritesCommon()
        {
            _stores.Seed("wood", 2, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 10f);
            Assert.That(_completions[0].QualityTier, Is.EqualTo(1));
        }

        [Test]
        public void RolledQualityUsesInputTierAverage()
        {
            _stores.Seed("wood", 1, 4);
            var bill = Bill("rrolled", 1);
            var progress = 0f;
            Tick(bill, ref progress, 5f, 1f, new FixedRandomSource(0.5f));
            Assert.That(_completions[0].QualityTier, Is.EqualTo(1));
        }

        [Test]
        public void RolledQualityAtHighLevelAndCommonInput()
        {
            _stores.Seed("wood", 1, 1);
            var bill = Bill("rrolled", 1);
            var progress = 0f;
            Tick(bill, ref progress, 5f, 100f, new FixedRandomSource(0.5f));
            Assert.That(_completions[0].QualityTier, Is.EqualTo(2));
        }

        [Test]
        public void CompletionBufferLimitStopsTheLoop()
        {
            _stores.Seed("wood", 20, 1);
            var bill = Bill("r1", 5);
            var progress = 0f;
            var buffer = new CraftCompletion[2];
            var completed = _handler.Tick(bill, ref progress, 1000f, 1f, _stations, _stores, null,
                new FixedRandomSource(0.5f), buffer);

            Assert.That(completed, Is.EqualTo(2));
            Assert.That(bill.Done, Is.EqualTo(2));
            Assert.That(buffer[0].BillId, Is.EqualTo("bill_1"));
        }

        [Test]
        public void CancelBeforeTenPercentRefundsEverything()
        {
            _stores.Seed("wood", 4, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 1f);
            var refund = _handler.Cancel(bill, 0.05f, _stores);

            Assert.That(refund.Count, Is.EqualTo(1));
            Assert.That(refund[0].Qty, Is.EqualTo(2));
            Assert.That(_stores.Count("wood"), Is.EqualTo(4));
            Assert.That(_ledger.HasHeld("bill_1"), Is.False);
        }

        [Test]
        public void CancelAtTenPercentRefundsHalfFlooredPerLine()
        {
            _stores.Seed("wood", 5, 1);
            var bill = Bill("r3", 1);
            var progress = 0f;
            Tick(bill, ref progress, 1f);
            var refund = _handler.Cancel(bill, 0.10f, _stores);

            Assert.That(refund.Count, Is.EqualTo(1));
            Assert.That(refund[0].Qty, Is.EqualTo(1));
            Assert.That(_stores.Count("wood"), Is.EqualTo(3));
        }

        [Test]
        public void CancelWithoutHeldInputsIsEmpty()
        {
            var bill = Bill("r1", 1);
            Assert.That(_handler.Cancel(bill, 0f, _stores).Count, Is.EqualTo(0));
        }

        [Test]
        public void ZeroDtWorkStillTakesTheFirstHeldInputs()
        {
            _stores.Seed("wood", 2, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 0f);
            Assert.That(_ledger.HasHeld("bill_1"), Is.True);
        }

        [Test]
        public void CompletedBillDoesNotTakeMoreInputs()
        {
            _stores.Seed("wood", 4, 1);
            var bill = Bill("r1", 1);
            var progress = 0f;
            Tick(bill, ref progress, 10f);
            var takeCalls = _stores.TakeCalls;
            Tick(bill, ref progress, 10f);
            Assert.That(_stores.TakeCalls, Is.EqualTo(takeCalls));
        }
    }
}
