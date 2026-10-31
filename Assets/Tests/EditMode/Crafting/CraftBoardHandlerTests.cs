// C2d: CraftBoardHandler over a real JobBoard, real ItemStoreSet (ItemContainers) and StationRegistry.
// Pins the XP seam: HandlerAwardsXp=true means the board books no labour XP, and each completion
// reports the crafting-formula amount exactly once through JobBoard.ReportXp.
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class CraftBoardHandlerTests
    {
        private CraftBoardFixture _fx;

        [SetUp]
        public void SetUp()
        {
            _fx = new CraftBoardFixture();
        }

        private static CraftBill CountBill(CraftBoardFixture fx, string recipe, int count, string stationId = "")
        {
            return fx.AddBill(recipe, stationId, CraftBillMode.Count, count);
        }

        [Test]
        public void CountThreeBill_ProducesThreeBandagesAndConsumesInputs()
        {
            _fx.Seed("cloth", 6);
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 3);
            var jobId = _fx.IdOf(bill);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 24f);

            Assert.That(_fx.Count("med_bandage"), Is.EqualTo(3));
            Assert.That(_fx.Count("cloth"), Is.EqualTo(0));
            Assert.That(bill.Done, Is.EqualTo(3));
            Assert.That(bill.Closed, Is.True);
            Assert.That(_fx.Board.TryGetJob(jobId, out _), Is.False, "job completes and leaves the board");
        }

        [Test]
        public void CountThreeBill_ReportsOneAwardPerCraftWithFalloffOneSixThreeTenths()
        {
            _fx.Seed("cloth", 6);
            var awarded = _fx.Awards();
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 3);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 24f);

            Assert.That(awarded.Count, Is.EqualTo(3));
            RecipeDef recipe;
            Assert.That(_fx.Catalog.TryGet(CraftBoardFixture.BandageRecipe, out recipe), Is.True);
            var baseXp = CraftRules.XpBaseFor(recipe);
            for (var i = 0; i < 3; i++)
            {
                var expected = baseXp * RepeatCraftFalloff.MultiplierForRepeat(i + 1);
                Assert.That(awarded[i].SkillKey, Is.EqualTo(CraftBoardHandler.CraftingSkillKey));
                Assert.That(awarded[i].Xp, Is.EqualTo(expected).Within(1e-4f), "award " + i);
            }

            Assert.That(awarded[0].Xp, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(awarded[1].Xp, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(awarded[2].Xp, Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(_fx.Craft.XpReportCount, Is.EqualTo(3));
            Assert.That(bill.Done, Is.EqualTo(3));
        }

        [Test]
        public void OneCraftAcrossTicks_ReportsOneCraftingAwardAndZeroBoardLabourXp()
        {
            _fx.Seed("cloth", 2);
            var awarded = _fx.Awards();
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 1);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 4f);
            _fx.Advance(worker, 4f);

            RecipeDef recipe;
            _fx.Catalog.TryGet(CraftBoardFixture.BandageRecipe, out recipe);
            Assert.That(awarded.Count, Is.EqualTo(1), "no labour XP on the Continue tick");
            Assert.That(awarded[0].WorkerId, Is.EqualTo(1L));
            Assert.That(awarded[0].SkillKey, Is.EqualTo(CraftBoardHandler.CraftingSkillKey));
            Assert.That(awarded[0].Xp, Is.EqualTo(CraftRules.XpForCraft(recipe, 1f, 1f)).Within(1e-4f));
            Assert.That(_fx.Craft.XpReportCount, Is.EqualTo(1));
            Assert.That(_fx.Craft.LastReportedXp, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(bill.Done, Is.EqualTo(1));
        }

        [Test]
        public void TrivialRecipeAtHighLevel_AppliesThePointOneFloor()
        {
            _fx.Seed("cloth", 2);
            var awarded = _fx.Awards();
            CountBill(_fx, CraftBoardFixture.BandageRecipe, 1);
            var worker = _fx.NewWorker(1L, "mara", 60);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 8f);

            RecipeDef recipe;
            _fx.Catalog.TryGet(CraftBoardFixture.BandageRecipe, out recipe);
            Assert.That(CraftRules.TrivialFalloff(60f, recipe.MinLevel), Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(awarded.Count, Is.EqualTo(1));
            Assert.That(
                awarded[0].Xp,
                Is.EqualTo(CraftRules.XpBaseFor(recipe) * 0.1f).Within(1e-4f));
        }

        [Test]
        public void NoiseFor_BandsTheRecipeRadiusAtTheAuthoredBoundaries()
        {
            Assert.That(CraftBillBook.NoiseFor(0f), Is.EqualTo(NoiseClass.Silent));
            Assert.That(CraftBillBook.NoiseFor(7.99f), Is.EqualTo(NoiseClass.Quiet));
            Assert.That(CraftBillBook.NoiseFor(8f), Is.EqualTo(NoiseClass.Normal));
            Assert.That(CraftBillBook.NoiseFor(17.99f), Is.EqualTo(NoiseClass.Normal));
            Assert.That(CraftBillBook.NoiseFor(18f), Is.EqualTo(NoiseClass.Loud));
        }

        [Test]
        public void HandlerAwardsXpSurvivesSaveRestoreAndRebind()
        {
            _fx.Seed("cloth", 2);
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 1);
            var jobId = _fx.IdOf(bill);
            var boardState = _fx.Board.Capture();
            var bookState = _fx.Book.Capture();
            Assert.That(_fx.SaveEntryFor(boardState, jobId).handlerAwardsXp, Is.True);

            var board2 = new JobBoard();
            var book2 = new CraftBillBook(_fx.Catalog, new BillLedger(), _fx.Stations, board2);
            var craft2 = new CraftBoardHandler(
                CraftBillBook.CraftTypeId, book2, _fx.Stores, null, new FixedRandomSource(0.5f));
            board2.RegisterHandler(CraftBillBook.CraftTypeId, craft2);
            board2.Restore(boardState);
            Assert.That(_fx.SaveEntryFor(board2.Capture(), jobId).handlerAwardsXp, Is.True, "save round-trip");

            book2.LoadState(bookState);
            book2.Rebind(board2);
            Assert.That(_fx.SaveEntryFor(board2.Capture(), jobId).handlerAwardsXp, Is.True, "rebind repost");

            var worker = _fx.NewWorker(board2, 2L, "mara", 1);
            var awarded = new List<float>();
            board2.XpAwarded += (workerId, skillKey, xp) => awarded.Add(xp);
            Assert.That(_fx.Claim(board2, worker), Is.True);
            _fx.Advance(board2, worker, 4f);
            _fx.Advance(board2, worker, 4f);
            Assert.That(awarded.Count, Is.EqualTo(1), "still no labour XP after rebind");
            Assert.That(awarded[0], Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void CookRecipe_RoutesToTheCookJobTypeAndHandler()
        {
            _fx.Stations.Register("fire", StationTypes.Campfire, 1, Vector3.Zero, "");
            _fx.Seed("meat", 1);
            var bill = CountBill(_fx, CraftBoardFixture.StewRecipe, 1, "fire");
            Assert.That(_fx.Book.JobTypeOf(bill), Is.EqualTo(CraftBillBook.CookTypeId));

            var worker = _fx.NewWorker(1L, "cook", 1);
            Assert.That(_fx.Claim(worker), Is.True);
            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);
            Assert.That(view.TypeId, Is.EqualTo(CraftBillBook.CookTypeId));

            _fx.Advance(worker, 6f);

            Assert.That(_fx.Count("food_stew"), Is.EqualTo(1));
            Assert.That(_fx.Count("meat"), Is.EqualTo(0));
            Assert.That(_fx.Cook.CompletedJobCount, Is.EqualTo(1));
            Assert.That(_fx.Craft.CompletedJobCount, Is.EqualTo(0));
        }

        [Test]
        public void CanStartIsFalse_WhenStationIsMissing()
        {
            _fx.Seed("wood", 1);
            var bill = CountBill(_fx, CraftBoardFixture.GearRecipe, 1, "bench");
            var worker = _fx.NewWorker(1L, "mara", 1);
            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);

            Assert.That(_fx.Craft.CanStart(worker, view), Is.False);
            Assert.That(_fx.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.StationRequired));
        }

        [Test]
        public void CanStartIsFalse_WhenStationTierIsTooLow()
        {
            _fx.Stations.Register("bench", StationTypes.Workbench, 1, Vector3.Zero, "");
            _fx.Seed("wood", 1);
            var bill = CountBill(_fx, CraftBoardFixture.GearRecipe, 1, "bench");
            var worker = _fx.NewWorker(1L, "mara", 1);
            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);

            Assert.That(_fx.Craft.CanStart(worker, view), Is.False);
            Assert.That(_fx.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.StationTierTooLow));
        }

        [Test]
        public void CanStartIsFalse_WhenCraftingLevelIsTooLow()
        {
            _fx.Seed("wood", 1);
            var bill = CountBill(_fx, CraftBoardFixture.RelicRecipe, 1);
            var worker = _fx.NewWorker(1L, "mara", 5);
            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);

            Assert.That(_fx.Craft.CanStart(worker, view), Is.False);
            Assert.That(_fx.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.LevelTooLow));
        }

        [Test]
        public void CanStartIsFalse_WhenInputsAreMissing()
        {
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 1);
            var worker = _fx.NewWorker(1L, "mara", 1);
            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);

            Assert.That(_fx.Craft.CanStart(worker, view), Is.False);
            Assert.That(_fx.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.MissingInputs));
        }

        [Test]
        public void CanStartStaysTrue_WithHeldInputsAndEmptyBag()
        {
            _fx.Seed("cloth", 2);
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 1);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);
            _fx.Advance(worker, 4f);
            Assert.That(_fx.Count("cloth"), Is.EqualTo(0));
            Assert.That(_fx.Ledger.HasHeld(bill.BillId), Is.True);

            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);
            Assert.That(_fx.Craft.CanStart(worker, view), Is.True);
        }

        [Test]
        public void InterruptMidCraft_KeepsProgressAndHeldInputs_ThenResumes()
        {
            _fx.Seed("cloth", 2);
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 1);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);
            _fx.Advance(worker, 4f);
            Assert.That(bill.ProgressMinutes, Is.EqualTo(4f).Within(1e-4f));

            Assert.That(_fx.Board.Release(worker.WorkerId, InterruptReason.Ordered), Is.True);
            worker.IsAtWorkPoint = false;

            Assert.That(bill.ProgressMinutes, Is.EqualTo(4f).Within(1e-4f));
            Assert.That(_fx.Ledger.HasHeld(bill.BillId), Is.True);
            Assert.That(_fx.Count("cloth"), Is.EqualTo(0));
            Assert.That(_fx.Craft.InterruptCount, Is.EqualTo(1));

            Assert.That(_fx.Claim(worker), Is.True);
            _fx.Advance(worker, 4f);

            Assert.That(_fx.Count("med_bandage"), Is.EqualTo(1));
            Assert.That(bill.Done, Is.EqualTo(1));
        }

        [Test]
        public void CancelAtFivePercent_RefundsEverything()
        {
            _fx.Seed("wood", 5);
            var bill = CountBill(_fx, CraftBoardFixture.BeamRecipe, 1);
            var jobId = _fx.IdOf(bill);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);
            _fx.Advance(worker, 0.4f);
            Assert.That(_fx.Book.Progress01(bill), Is.EqualTo(0.05f).Within(1e-4f));

            List<TakenItem> refund;
            Assert.That(_fx.Book.CancelBill(bill.BillId, "test", _fx.Stores, out refund), Is.True);

            Assert.That(refund.Count, Is.EqualTo(1));
            Assert.That(refund[0].Qty, Is.EqualTo(5));
            Assert.That(_fx.Count("wood"), Is.EqualTo(5));
            Assert.That(_fx.Ledger.HasHeld(bill.BillId), Is.False);
            Assert.That(bill.Closed, Is.True);
            Assert.That(_fx.Board.TryGetJob(jobId, out _), Is.False);
            Assert.That(_fx.Craft.InterruptCount, Is.EqualTo(1));
        }

        [Test]
        public void CancelAtFiftyPercent_RefundsHalfFlooredPerLine()
        {
            _fx.Seed("wood", 5);
            var bill = CountBill(_fx, CraftBoardFixture.BeamRecipe, 1);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);
            _fx.Advance(worker, 4f);
            Assert.That(_fx.Book.Progress01(bill), Is.EqualTo(0.5f).Within(1e-4f));

            List<TakenItem> refund;
            Assert.That(_fx.Book.CancelBill(bill.BillId, "test", _fx.Stores, out refund), Is.True);

            Assert.That(refund.Count, Is.EqualTo(1));
            Assert.That(refund[0].Qty, Is.EqualTo(2), "floor(5 * 0.5)");
            Assert.That(_fx.Count("wood"), Is.EqualTo(2));
            Assert.That(_fx.Ledger.HasHeld(bill.BillId), Is.False);
        }

        [Test]
        public void LargeDtWork_CompletesSeveralCraftsInOneTick()
        {
            _fx.Seed("cloth", 10);
            var awarded = _fx.Awards();
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 5);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 40f);

            Assert.That(_fx.Count("med_bandage"), Is.EqualTo(5));
            Assert.That(bill.Done, Is.EqualTo(5));
            Assert.That(awarded.Count, Is.EqualTo(5));
            Assert.That(_fx.Craft.XpReportCount, Is.EqualTo(5));
        }

        [Test]
        public void SaveRestore_RebindKeepsJobIdAndResolvesBillsByOwnerId()
        {
            _fx.Seed("wood", 2);
            var bill = _fx.Book.AddBill(
                CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1, new Vector3(7f, 0f, 9f));
            Assert.That(bill, Is.Not.Null);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);
            _fx.Advance(worker, 4f);
            var originalJobId = _fx.IdOf(bill);

            var boardState = _fx.Board.Capture();
            var bookState = _fx.Book.Capture();

            var board2 = new JobBoard();
            var ledger2 = new BillLedger();
            var book2 = new CraftBillBook(_fx.Catalog, ledger2, _fx.Stations, board2);
            var craft2 = new CraftBoardHandler(
                CraftBillBook.CraftTypeId, book2, _fx.Stores, null, new FixedRandomSource(0.5f));
            board2.RegisterHandler(CraftBillBook.CraftTypeId, craft2);
            board2.Restore(boardState);
            book2.LoadState(bookState);
            book2.Rebind(board2);

            JobId rebound;
            Assert.That(book2.TryGetJobId(bill.BillId, out rebound), Is.True);
            Assert.That(rebound, Is.EqualTo(originalJobId), "owner rebind returns the saved JobId");
            CraftBill restoredBill;
            Assert.That(book2.TryGetBill(bill.BillId, out restoredBill), Is.True);
            Assert.That(restoredBill.ProgressMinutes, Is.EqualTo(4f).Within(1e-4f));
            JobView reboundView;
            Assert.That(board2.TryGetJob(rebound, out reboundView), Is.True);
            Assert.That(reboundView.OwnerKind, Is.EqualTo(OwnerKind.Bill));
            Assert.That(reboundView.OwnerId, Is.EqualTo(restoredBill.OwnerId));
            CraftBill byOwner;
            Assert.That(book2.TryGetBillByOwnerId(reboundView.OwnerId, out byOwner), Is.True);
            Assert.That(byOwner, Is.SameAs(restoredBill), "the handler resolves the bill from the view owner");

            var worker2 = _fx.NewWorker(board2, 2L, "mara", 1);
            JobClaim restoredClaim;
            Assert.That(board2.TryClaimNext(worker2, CraftBoardFixture.Context, out restoredClaim), Is.True);
            worker2.IsAtWorkPoint = true;
            Assert.That(restoredClaim.WorkPoint.X, Is.EqualTo(7f), "hand-craft position survives Rebind");
            Assert.That(restoredClaim.WorkPoint.Z, Is.EqualTo(9f));
            _fx.Advance(board2, worker2, 6f);

            Assert.That(_fx.Count("plank"), Is.EqualTo(1));
            Assert.That(restoredBill.Done, Is.EqualTo(1));
            Assert.That(board2.TryGetJob(originalJobId, out _), Is.False);
        }

        [Test]
        public void StationUnregisteredMidJob_BlocksTicksAndFurtherStarts()
        {
            _fx.Stations.Register("bench", StationTypes.Workbench, 2, new Vector3(3f, 0f, 4f), "");
            _fx.Seed("wood", 2);
            var bill = CountBill(_fx, CraftBoardFixture.GearRecipe, 1, "bench");
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);
            _fx.Advance(worker, 2f);
            Assert.That(bill.ProgressMinutes, Is.EqualTo(2f).Within(1e-4f));

            _fx.Stations.Unregister("bench");
            _fx.Advance(worker, 2f);
            Assert.That(bill.ProgressMinutes, Is.EqualTo(2f).Within(1e-4f), "no progress without a station");

            Assert.That(_fx.Board.Release(worker.WorkerId, InterruptReason.Ordered), Is.True);
            worker.IsAtWorkPoint = false;
            Assert.That(_fx.Board.TryClaimNext(worker, CraftBoardFixture.Context, out _), Is.False);

            JobView view;
            Assert.That(_fx.TryView(bill, out view), Is.True);
            Assert.That(_fx.Craft.CanStart(worker, view), Is.False);
            Assert.That(_fx.Craft.LastBlockReason, Is.EqualTo(CraftBlockReason.StationRequired));
        }

        [Test]
        public void TryGetWorkPoint_UsesTheRegisteredStationPosition()
        {
            _fx.Stations.Register("bench", StationTypes.Workbench, 2, new Vector3(10f, 0f, 20f), "");
            _fx.Seed("wood", 1);
            CountBill(_fx, CraftBoardFixture.GearRecipe, 1, "bench");
            var worker = _fx.NewWorker(1L, "mara", 1);

            JobClaim claim;
            Assert.That(_fx.Board.TryClaimNext(worker, CraftBoardFixture.Context, out claim), Is.True);
            Assert.That(claim.WorkPoint.X, Is.EqualTo(10f));
            Assert.That(claim.WorkPoint.Z, Is.EqualTo(20f));
            Assert.That(claim.Radius, Is.EqualTo(CraftBillBook.WorkRadius));
        }

        [Test]
        public void HandCraft_TryGetWorkPointUsesThePostedPosition()
        {
            _fx.Seed("wood", 2);
            var bill = _fx.Book.AddBill(
                CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1, new Vector3(7f, 0f, 9f));
            Assert.That(bill, Is.Not.Null);
            var worker = _fx.NewWorker(1L, "mara", 1);

            JobClaim claim;
            Assert.That(_fx.Board.TryClaimNext(worker, CraftBoardFixture.Context, out claim), Is.True);
            Assert.That(claim.WorkPoint.X, Is.EqualTo(7f));
            Assert.That(claim.WorkPoint.Z, Is.EqualTo(9f));
            Assert.That(claim.Radius, Is.EqualTo(CraftBillBook.WorkRadius));
        }

        [Test]
        public void UntilStockBill_StopsAtTheTargetStock()
        {
            _fx.Seed("cloth", 6);
            var bill = _fx.AddBill(
                CraftBoardFixture.BandageRecipe, "", CraftBillMode.UntilStock, 2);
            var worker = _fx.NewWorker(1L, "mara", 1);
            Assert.That(_fx.Claim(worker), Is.True);

            _fx.Advance(worker, 16f);

            Assert.That(_fx.Count("med_bandage"), Is.EqualTo(2));
            Assert.That(bill.Done, Is.EqualTo(2));
            Assert.That(bill.Closed, Is.True);
        }

        [Test]
        public void AddBill_PostsTheSquadJobsSpecFields()
        {
            _fx.Seed("cloth", 2);
            var bill = CountBill(_fx, CraftBoardFixture.BandageRecipe, 1);
            var state = _fx.Board.Capture();

            Assert.That(state.jobs.Count, Is.EqualTo(1));
            var entry = state.jobs[0];
            Assert.That(entry.typeId, Is.EqualTo(CraftBillBook.CraftTypeId));
            Assert.That(entry.columnId, Is.EqualTo(JobColumns.Craft));
            Assert.That(OwnerKey.KindOf(entry.ownerKey), Is.EqualTo(OwnerKind.Bill));
            Assert.That(OwnerKey.IdOf(entry.ownerKey), Is.EqualTo(bill.OwnerId));
            Assert.That(entry.stationId, Is.Empty);
            Assert.That(entry.workAmount, Is.EqualTo(8f).Within(1e-4f));
            Assert.That(entry.skillKey, Is.EqualTo("crafting"));
            Assert.That(entry.minLevel, Is.EqualTo(0));
            Assert.That(entry.maxWorkers, Is.EqualTo(1));
            Assert.That(entry.radius, Is.EqualTo(CraftBillBook.WorkRadius));
            Assert.That(entry.noise, Is.EqualTo(NoiseClass.Quiet));
            Assert.That(entry.handlerAwardsXp, Is.True);
            Assert.That(entry.repeat, Is.False);
            Assert.That(entry.requiredItems, Is.EqualTo(new[] { "#cloth:2" }));
        }
    }
}
