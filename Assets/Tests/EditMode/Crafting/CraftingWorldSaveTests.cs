// C3 save proof: mid-craft capture -> restored board -> Load + Rebind -> same JobId,
// no AwaitingOwner left, and the held inputs are not taken a second time.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftingWorldSaveTests
    {
        [Test]
        public void SaveRoundtrip_MidCraft_RebindsSameJobAndConsumesInputsOnce()
        {
            var fixtureOne = new CraftBoardFixture();
            var fixtureTwo = new CraftBoardFixture();
            var boardOne = new JobBoard();
            var worldOne = NewWorld(boardOne, fixtureOne.Catalog, fixtureOne.Stores);
            RegisterHandlers(boardOne, worldOne);
            fixtureOne.Seed("cloth", 4);

            var bill = worldOne.Bills.AddBill(
                CraftBoardFixture.BandageRecipe, "", CraftBillMode.Count, 1);
            var workerOne = fixtureOne.NewWorker(boardOne, 1L, "worker-1", 5);
            Assert.That(fixtureOne.Claim(boardOne, workerOne), Is.True);

            fixtureOne.Advance(boardOne, workerOne, 2f);
            Assert.That(worldOne.Ledger.HasHeld(bill.BillId), Is.True, "inputs are held mid-craft");
            Assert.That(bill.Closed, Is.False);

            JobId savedJobId;
            Assert.That(worldOne.Bills.TryGetJobId(bill.BillId, out savedJobId), Is.True);
            var worldState = worldOne.Capture();
            var boardState = boardOne.Capture();

            var boardTwo = new JobBoard();
            var worldTwo = NewWorld(boardTwo, fixtureTwo.Catalog, fixtureTwo.Stores);
            RegisterHandlers(boardTwo, worldTwo);
            boardTwo.Restore(boardState);
            worldTwo.Load(worldState);
            worldTwo.Rebind();

            Assert.That(worldTwo.Bills.NextOwnerId, Is.EqualTo(worldOne.Bills.NextOwnerId),
                "the owner-id counter survives the save so ids are never reused");

            JobId reboundJobId;
            Assert.That(worldTwo.Bills.TryGetJobId(bill.BillId, out reboundJobId), Is.True);
            Assert.That(reboundJobId.Value, Is.EqualTo(savedJobId.Value), "Rebind must return the saved JobId");

            boardTwo.CancelUnclaimedOwners();
            JobView view;
            Assert.That(boardTwo.TryGetJob(reboundJobId, out view), Is.True, "no AwaitingOwner left to cancel");

            // The held block is authoritative: bag two starts with exactly the recipe quantity and
            // must still have it after the completion, or the inputs were taken twice.
            fixtureTwo.Seed("cloth", 2);
            var workerTwo = fixtureTwo.NewWorker(boardTwo, 2L, "worker-2", 5);
            Assert.That(fixtureTwo.Claim(boardTwo, workerTwo), Is.True);

            var awards = Awards(boardTwo);
            fixtureTwo.Advance(boardTwo, workerTwo, 10f);

            CraftBill restoredBill;
            Assert.That(worldTwo.Bills.TryGetBill(bill.BillId, out restoredBill), Is.True);
            Assert.That(restoredBill.Closed, Is.True);
            Assert.That(fixtureTwo.Count("med_bandage"), Is.EqualTo(1), "one output, not two");
            Assert.That(fixtureTwo.Count("cloth"), Is.EqualTo(2), "held inputs were not consumed a second time");
            Assert.That(worldTwo.Ledger.HasHeld(bill.BillId), Is.False);
            Assert.That(awards.Count, Is.EqualTo(1), "one XP report for one completion");
        }

        [Test]
        public void BindThenEmptyRebindThenLoadThenRebind_RebindsTheRestoredJob()
        {
            var fixture = new CraftBoardFixture();
            var boardOne = new JobBoard();
            var worldOne = NewWorld(boardOne, fixture.Catalog, fixture.Stores);
            RegisterHandlers(boardOne, worldOne);
            fixture.Seed("cloth", 2);

            var bill = worldOne.Bills.AddBill(
                CraftBoardFixture.BandageRecipe, "", CraftBillMode.Count, 1);
            JobId savedJobId;
            Assert.That(worldOne.Bills.TryGetJobId(bill.BillId, out savedJobId), Is.True);
            var boardState = boardOne.Capture();
            var worldState = worldOne.Capture();

            // A restored board already holds the saved job; the service then binds an EMPTY book to it.
            var boardTwo = new JobBoard();
            boardTwo.Restore(boardState);
            var worldTwo = NewWorld(boardTwo, fixture.Catalog, fixture.Stores);
            RegisterHandlers(boardTwo, worldTwo);
            worldTwo.Rebind();
            Assert.That(worldTwo.Bills.BillCount, Is.EqualTo(0), "the book is still empty at bind");

            // CraftingSaveProvider.OnLoad now brings the saved bills in on the SAME board and rebinds.
            worldTwo.Load(worldState);
            Assert.That(worldTwo.Bills.BillCount, Is.EqualTo(1));
            worldTwo.Rebind();

            JobId reboundJobId;
            Assert.That(worldTwo.Bills.TryGetJobId(bill.BillId, out reboundJobId), Is.True);
            Assert.That(reboundJobId.Value, Is.EqualTo(savedJobId.Value), "same saved JobId");

            // Observable proof AwaitingOwner was cleared: an un-rebound restored job is cancelled here.
            boardTwo.CancelUnclaimedOwners();
            JobView view;
            Assert.That(boardTwo.TryGetJob(reboundJobId, out view), Is.True,
                "the restored job must not be cancelled as unclaimed");
            Assert.That(view.OwnerKind, Is.EqualTo(Zombera.Jobs.OwnerKind.Bill));
            Assert.That(view.OwnerId, Is.EqualTo(bill.OwnerId));

            CraftBill restoredBill;
            Assert.That(worldTwo.Bills.TryGetBill(bill.BillId, out restoredBill), Is.True);
            Assert.That(restoredBill.Closed, Is.False, "the bill stays open and keeps its job");
        }

        private static CraftingWorld NewWorld(
            JobBoard board,
            RecipeCatalog catalog,
            ICraftStores stores)
        {
            return new CraftingWorld(
                board,
                catalog,
                _ => stores,
                _ => null,
                new FixedRandomSource(0.5f));
        }

        private static void RegisterHandlers(JobBoard board, CraftingWorld world)
        {
            board.RegisterHandler(CraftBillBook.CraftTypeId, world.CraftHandler);
            board.RegisterHandler(CraftBillBook.CookTypeId, world.CookHandler);
        }

        private static List<(long WorkerId, string SkillKey, float Xp)> Awards(JobBoard board)
        {
            var awards = new List<(long WorkerId, string SkillKey, float Xp)>();
            board.XpAwarded += (workerId, skillKey, xp) => awards.Add((workerId, skillKey, xp));
            return awards;
        }
    }
}
