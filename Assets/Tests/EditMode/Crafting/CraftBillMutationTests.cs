using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftBillMutationTests
    {
        private static CraftBill Saved(string id, long owner)
        {
            return new CraftBill
            {
                BillId = id, OwnerId = owner, RecipeId = CraftBoardFixture.PlankRecipe,
                Mode = CraftBillMode.Count, Count = 1
            };
        }

        [Test]
        public void LedgerLoadReplacesOldHoldsAndIgnoresMissingIdsAndBlocks()
        {
            var ledger = new BillLedger();
            ledger.Hold("old", null);
            ledger.LoadState(new[]
            {
                null, new HeldBillState(), new HeldBillState { BillId = "live" },
                new HeldBillState { BillId = "released" }
            });
            ledger.Release("released");
            var saved = ledger.ToState();
            Assert.That(saved.Count, Is.EqualTo(1));
            Assert.That(saved[0].BillId, Is.EqualTo("live"));
            ledger.LoadState(null);
            Assert.That(ledger.ToState(), Is.Empty);
        }

        [Test]
        public void RefundingAnAbsentHoldClearsThePreviousReceipt()
        {
            var receipt = new List<TakenItem> { TakenItem.Create("wood", 4, 2) };
            Assert.That(new BillLedger().TryRefundInto("missing", 0f, new FakeCraftStores(), receipt), Is.True);
            Assert.That(receipt, Is.Empty);
        }

        [Test]
        public void RefusingTheFirstRefundKeepsTheHoldWithoutTakingAnything()
        {
            var ledger = new BillLedger();
            ledger.Hold("a", new[] { TakenItem.Create("wood", 3, 2) });
            var stores = new FakeCraftStores { FailAddDefId = "wood" };
            Assert.That(ledger.TryRefundInto("a", 0f, stores, new List<TakenItem>()), Is.False);
            Assert.That(stores.TakeCalls, Is.Zero);
            Assert.That(ledger.HeldLineCount("a"), Is.EqualTo(1));
        }

        [Test]
        public void LoadingReplacesAllIndexesAndProtectsReservedOwnerZero()
        {
            var book = new CraftBoardFixture().Book;
            var old = book.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            book.LoadState(new CraftBillBookState
            {
                Bills = new List<CraftBill> { null, Saved("", 99), Saved("legacy", 0) }
            });
            Assert.That(book.BillCount, Is.EqualTo(1));
            Assert.That(book.TryGetBill(null, out _), Is.False);
            Assert.That(book.TryGetBillByOwnerId(0, out var reserved), Is.False);
            Assert.That(reserved, Is.Null);
            Assert.That(book.TryGetBillByOwnerId(old.OwnerId, out _), Is.False);
            Assert.That(book.TryGetJobId(old.BillId, out _), Is.False);
            book.LoadState(null);
            Assert.That(book.BillCount, Is.Zero);
        }

        [Test]
        public void OwnerSequenceClampsInvalidSeedAndAdvancesPastConsecutiveSavedOwners()
        {
            var book = new CraftBoardFixture().Book;
            book.NextOwnerId = -3;
            Assert.That(book.NextOwnerId, Is.EqualTo(1L));
            book.NextOwnerId = 12;
            Assert.That(book.NextOwnerId, Is.EqualTo(12L));
            book.LoadState(new CraftBillBookState { Bills = new List<CraftBill> { Saved("a", 1), Saved("b", 2) } });
            Assert.That(book.NextOwnerId, Is.EqualTo(3L));
            Assert.That(book.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1).OwnerId, Is.EqualTo(3L));
        }

        [Test]
        public void JobTypeUsesSavedOverrideAndResolvesMissingValues()
        {
            var book = new CraftBoardFixture().Book;
            var bill = Saved("a", 1);
            Assert.That(book.JobTypeOf(null), Is.Null);
            bill.JobType = "";
            Assert.That(book.JobTypeOf(bill), Is.EqualTo(CraftBillBook.CraftTypeId));
            bill.JobType = null;
            Assert.That(book.JobTypeOf(bill), Is.EqualTo(CraftBillBook.CraftTypeId));
            bill.JobType = CraftBillBook.CookTypeId;
            Assert.That(book.JobTypeOf(bill), Is.EqualTo(CraftBillBook.CookTypeId));
        }

        [Test]
        public void CaptureAndRebindUseAscendingOwnerOrder()
        {
            var book = new CraftBoardFixture().Book;
            book.LoadState(new CraftBillBookState { Bills = new List<CraftBill> { Saved("z", 7), Saved("a", 3) } });
            Assert.That(book.Capture().Bills.ConvertAll(b => b.OwnerId), Is.EqualTo(new long[] { 3, 7 }));
            book.Rebind(new JobBoard());
            Assert.That(book.TryGetJobId("a", out var first), Is.True);
            Assert.That(book.TryGetJobId("z", out var second), Is.True);
            Assert.That(first.Value, Is.LessThan(second.Value));
        }

        [Test]
        public void RebindDropsOldMappingsAndSkipsFinishedAndUnknownRecipes()
        {
            var book = new CraftBoardFixture().Book;
            var complete = book.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            var unknown = book.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 2);
            complete.Done = complete.Count;
            unknown.RecipeId = "removed-recipe";
            Assert.That(() => book.Rebind(null), Throws.TypeOf<ArgumentNullException>());
            book.Rebind(new JobBoard());
            Assert.That(book.TryGetJobId(complete.BillId, out _), Is.False);
            Assert.That(book.TryGetJobId(unknown.BillId, out _), Is.False);
        }

        [Test]
        public void RebindingTheSameBoardDoesNotRecheckOutputDefinitions()
        {
            var fixture = new CraftBoardFixture();
            int checks = 0;
            var book = new CraftBillBook(fixture.Catalog, fixture.Ledger, fixture.Stations, fixture.Board,
                _ => { checks++; return true; });
            book.LoadState(new CraftBillBookState { Bills = new List<CraftBill> { Saved("a", 1) } });
            book.Rebind(fixture.Board);
            Assert.That(checks, Is.EqualTo(1));
            book.Rebind(fixture.Board);
            Assert.That(checks, Is.EqualTo(1));
        }

        [Test]
        public void FailedRebindCanBeCapturedAndRetriedAfterAnOutputLookupFailure()
        {
            var fixture = new CraftBoardFixture();
            bool available = false;
            var book = new CraftBillBook(fixture.Catalog, fixture.Ledger, fixture.Stations, fixture.Board,
                _ => available ? true : throw new InvalidOperationException("Item definitions unavailable"));
            book.LoadState(new CraftBillBookState { Bills = new List<CraftBill> { Saved("a", 1) } });
            Assert.That(() => book.Rebind(fixture.Board), Throws.TypeOf<InvalidOperationException>());
            Assert.That(book.Capture().Bills.Count, Is.EqualTo(1));
            Assert.That(() => book.Rebind(fixture.Board), Throws.TypeOf<InvalidOperationException>());
            Assert.That(book.TryGetBill("a", out var bill), Is.True);
            book.CloseBill(bill);
            available = true;
            book.Rebind(fixture.Board);
            Assert.That(book.TryGetJobId("a", out _), Is.False);
        }

        [Test]
        public void ClosingDropsThePostedJobMapping()
        {
            var fixture = new CraftBoardFixture();
            var bill = fixture.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            fixture.Book.CloseBill(null);
            fixture.Book.CloseBill(bill);
            Assert.That(bill.Closed, Is.True);
            Assert.That(fixture.Book.TryGetJobId(bill.BillId, out _), Is.False);
        }

        [Test]
        public void ReloadedBillResumesHeldWorkAndRefundsAtTenPercent()
        {
            var first = new CraftBoardFixture();
            var bill = first.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            var stores = new FakeCraftStores();
            stores.Seed("wood", 2, 3);
            var handler = new CraftJobHandler(first.Catalog, first.Ledger, new RepeatCraftFalloff());
            var output = new CraftCompletion[1];
            Assert.That(handler.Tick(bill, ref bill.ProgressMinutes, 0.5f, 1f, null, stores, null, output), Is.Zero);

            var loaded = new CraftBoardFixture();
            loaded.Book.LoadState(first.Book.Capture());
            loaded.Book.Rebind(loaded.Board);
            Assert.That(loaded.Book.TryGetBill(bill.BillId, out var resumed), Is.True);
            handler = new CraftJobHandler(loaded.Catalog, loaded.Ledger, new RepeatCraftFalloff());
            Assert.That(handler.Tick(resumed, ref resumed.ProgressMinutes, 0.5f, 1f, null, stores, null, output), Is.Zero);
            Assert.That(resumed.ProgressMinutes, Is.EqualTo(1f));
            Assert.That(stores.TakeCalls, Is.EqualTo(1));
            var refund = handler.Cancel(resumed, resumed.ProgressMinutes / 10f, stores);
            Assert.That(refund.Count, Is.EqualTo(1));
            Assert.That(refund[0].Qty, Is.EqualTo(1));
            Assert.That(refund[0].QualityTier, Is.EqualTo(3));
            Assert.That(stores.Count("wood"), Is.EqualTo(1));
        }

        [Test]
        public void PostedRequirementsEncodeDefinitionIdsAndHandleAMissingInputList()
        {
            var fixture = new CraftBoardFixture();
            var bill = fixture.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            Assert.That(fixture.TryView(bill, out var job), Is.True);
            Assert.That(job.RequiredItems, Is.EqualTo(new[] { "wood:2" }));
            Assert.That(fixture.Catalog.TryGet(bill.RecipeId, out var recipe), Is.True);
            recipe.Inputs = null;
            var empty = fixture.AddBill(bill.RecipeId, "", CraftBillMode.Count, 1);
            Assert.That(fixture.TryView(empty, out job), Is.True);
            Assert.That(job.RequiredItems, Is.Empty);
        }
    }
    [TestFixture]
    public sealed class CraftJobMutationTests
    {
        private RecipeDef _recipe;
        private CraftBill _bill;
        private CraftJobHandler _handler;
        private FakeCraftStores _stores;
        private StationRegistry _stations;
        private CraftCompletion[] _output;

        [SetUp]
        public void SetUp()
        {
            var catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(CatalogTestData.Recipe()), out var errors);
            Assert.That(errors, Is.Empty);
            Assert.That(catalog.TryGet("recipe_bandage", out _recipe), Is.True);
            _bill = new CraftBill { BillId = "order", RecipeId = _recipe.Id };
            _handler = new CraftJobHandler(catalog, new BillLedger(), new RepeatCraftFalloff());
            _stores = new FakeCraftStores();
            _stores.Seed("linen", 4, 1, "cloth");
            _stations = new StationRegistry();
            _output = new CraftCompletion[1];
        }

        private int Complete(IToolProvider tools = null, IItemInstances items = null, float draw = 0.5f)
        {
            return _handler.Tick(_bill, ref _bill.ProgressMinutes, _recipe.EffectiveWorkMinutes, 100f,
                _stations, _stores, tools, new FixedRandomSource(draw), _output, items);
        }

        [Test]
        public void CanStartReportsUnknownRecipeForMissingBillCatalogOrRecipe()
        {
            Assert.That(_handler.CanStart(null, 0, null, _stores, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.UnknownRecipe));
            var missingCatalog = new CraftJobHandler(null, _handler.Ledger, new RepeatCraftFalloff());
            Assert.That(missingCatalog.CanStart(_bill, 0, null, _stores, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.UnknownRecipe));
            _bill.RecipeId = "unknown";
            Assert.That(_handler.CanStart(_bill, 0, null, _stores, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.UnknownRecipe));
        }

        [Test]
        public void UntilStockDistinguishesMissingStoresFromStockExactlyAtTarget()
        {
            _bill.Mode = CraftBillMode.UntilStock;
            Assert.That(_handler.CanStart(_bill, 0, null, null, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.MissingInputs));
            _stores.Seed("med_bandage", _bill.Count, 1);
            Assert.That(_handler.CanStart(_bill, 0, null, _stores, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.BillComplete));
            _recipe.Outputs.Clear();
            Assert.That(_handler.CanStart(_bill, 0, null, _stores, out reason), Is.True);
        }

        [Test]
        public void HandCraftWithRegistryResolvesToHandStation()
        {
            _recipe.Station = new StationReq { TypeId = StationTypes.Workbench, MinTier = 1 };
            Assert.That(_handler.CanStart(_bill, 100, _stations, _stores, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.WrongStation));
        }

        [Test]
        public void CancelSecondCraftReturnsOnlyItsHeldInputs()
        {
            _bill.Count = 2;
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_handler.Tick(_bill, ref _bill.ProgressMinutes, 1f, 100f, _stations, _stores,
                null, _output), Is.Zero);
            var refund = _handler.Cancel(_bill, 0f);
            Assert.That(refund.Count, Is.EqualTo(1));
            Assert.That(refund[0].Qty, Is.EqualTo(2));
            Assert.That(_handler.Ledger.HasHeld(_bill.BillId), Is.False);
        }

        [Test]
        public void CancelWithoutBillOrLedgerReturnsEmptyRefund()
        {
            Assert.That(_handler.Cancel(null, 0f), Is.Empty);
            Assert.That(new CraftJobHandler(null, null, null).Cancel(_bill, 0f), Is.Empty);
        }

        [TestCase(StationTypes.None, 2)]
        [TestCase(StationTypes.Workbench, 3)]
        public void OnlyARealStationContributesItsTier(string type, int quality)
        {
            _stations.Register("station", type, 3, default, "");
            _bill.StationId = "station";
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(quality));
        }

        private sealed class Tools : IToolProvider
        {
            public int Best;
            public int HighestToolTier(string tag) => tag == "needle" ? Best : 0;
        }

        [TestCase(1, 2)]
        [TestCase(3, 3)]
        public void HighestOfTwoToolsDeterminesQuality(int best, int quality)
        {
            _recipe.Tools.Add(new ToolLine { Tag = "needle" });
            _recipe.Tools.Add(new ToolLine { Tag = "shears" });
            Assert.That(Complete(new Tools { Best = best }), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(quality));
        }

        [Test]
        public void AbsentToolProviderGivesNoQualityBonus()
        {
            _recipe.Tools.Add(new ToolLine { Tag = "needle" });
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(2));
        }

        [Test]
        public void MissingToolListGivesNoQualityBonus()
        {
            _recipe.Tools = null;
            Assert.That(Complete(new Tools { Best = 3 }), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(2));
        }

        [TestCase(QualityMode.None, 1)]
        [TestCase(QualityMode.InheritLowest, 1)]
        [TestCase(QualityMode.RollCappedByLowest, 1)]
        [TestCase(QualityMode.Rolled, 3)]
        public void MixedHeldTiersFollowTheRecipeQualityMode(QualityMode mode, int quality)
        {
            _recipe.QualityMode = mode;
            _handler.Ledger.Hold(_bill.BillId, new[] { TakenItem.Create("silk", 3, 4), TakenItem.Create("linen", 1, 1) });
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(quality));
        }

        [Test]
        public void InheritedTierCanBeHigherThanRolledTier()
        {
            _recipe.QualityMode = QualityMode.InheritLowest;
            _stores.Seed("linen", 2, 4, "cloth");
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(4));
        }

        [Test]
        public void EmptyHeldInputsDefaultToCommonQuality()
        {
            _recipe.Inputs.Clear();
            _recipe.QualityMode = QualityMode.InheritLowest;
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(1));
        }

        [Test]
        public void HeldLineWithZeroSavedQuantityGetsCommonInputBonus()
        {
            _handler.Ledger.Hold(_bill.BillId, new[] { TakenItem.Create("silk", 0, 4) });
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_output[0].QualityTier, Is.EqualTo(2));
        }

        [Test]
        public void IncompleteOutputLinesAreSkipped()
        {
            _recipe.Outputs.Add(new OutputLine { DefId = "scrap", Qty = 0 });
            _recipe.Outputs.Add(new OutputLine { DefId = "", Qty = 1 });
            Assert.That(Complete(), Is.EqualTo(1));
            Assert.That(_stores.AddCalls, Is.EqualTo(1));
            Assert.That(_stores.Count("med_bandage"), Is.EqualTo(1));
        }

        private sealed class RepairTarget : IItemInstances
        {
            public int Reads;
            public int AvailableReads = 2;
            public bool AcceptWrite = true;

            public bool TryGetInstance(long id, out ItemInstanceState item)
            {
                item = new ItemInstanceState { InstanceId = id, MaxCondition = 1f, Tags = new[] { "blade" } };
                return ++Reads <= AvailableReads;
            }

            public bool TrySetCondition(long id, float condition, float max) => AcceptWrite;
            public bool TryFindInstance(string id, out ItemInstanceState item) => throw new System.NotSupportedException();
            public bool TryFindInstanceWithTag(string tag, out ItemInstanceState item) => throw new System.NotSupportedException();
            public bool TryTakeInstance(long id, int qty, out ItemInstanceState item) => throw new System.NotSupportedException();
        }

        [Test]
        public void MissingTargetIdSkipsInstanceLookup()
        {
            _recipe.RepairOf.Add("blade");
            var target = new RepairTarget();
            Assert.That(_handler.CanStart(_bill, 100, _stations, _stores, null, out var reason, target), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.TargetMissing));
            Assert.That(target.Reads, Is.Zero);
        }

        [TestCase(1, true, 0)]
        [TestCase(2, false, 0)]
        [TestCase(2, true, 1)]
        public void RepairConsumesHeldMaterialsOnlyAfterConditionWrite(int availableReads, bool acceptWrite, int completed)
        {
            _recipe.RepairOf.Add("blade");
            _bill.TargetInstanceId = 42;
            var target = new RepairTarget { AvailableReads = availableReads, AcceptWrite = acceptWrite };
            Assert.That(Complete(items: target), Is.EqualTo(completed));
            Assert.That(_bill.Done, Is.EqualTo(completed));
            Assert.That(_handler.Ledger.HasHeld(_bill.BillId), Is.EqualTo(completed == 0));
        }
    }
}

