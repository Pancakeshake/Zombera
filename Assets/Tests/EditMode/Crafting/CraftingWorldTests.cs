// C3 world tests: full board flow, second-world isolation and the per-worker store seam.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftingWorldTests
    {
        [Test]
        public void WorldFlow_PostsBillWorkerTicksOutputAndAwardsXpOnce()
        {
            var fixture = new CraftBoardFixture();
            var board = new JobBoard();
            var world = NewWorld(board, fixture.Catalog, fixture.Stores);
            RegisterHandlers(board, world);
            fixture.Seed("cloth", 2);

            var bill = world.Bills.AddBill(
                CraftBoardFixture.BandageRecipe, "", CraftBillMode.Count, 1);
            Assert.That(bill, Is.Not.Null);

            var awards = Awards(board);
            var worker = fixture.NewWorker(board, 1L, "worker-1", 5);
            Assert.That(fixture.Claim(board, worker), Is.True, "worker should claim the hand-craft bill");

            fixture.Advance(board, worker, 20f);

            Assert.That(bill.Closed, Is.True);
            Assert.That(world.Bills.BillCount, Is.EqualTo(1));
            Assert.That(fixture.Count("med_bandage"), Is.EqualTo(1), "one output per completion");
            Assert.That(fixture.Count("cloth"), Is.EqualTo(0), "inputs consumed exactly once");
            Assert.That(awards.Count, Is.EqualTo(1), "ReportXp is delivered once per completion");
            Assert.That(world.Ledger.HasHeld(bill.BillId), Is.False);
        }

        [Test]
        public void SecondWorld_StartsWithNoBillsFromTheFirst()
        {
            var fixture = new CraftBoardFixture();
            var boardOne = new JobBoard();
            var boardTwo = new JobBoard();
            var worldOne = NewWorld(boardOne, fixture.Catalog, fixture.Stores);
            var worldTwo = NewWorld(boardTwo, fixture.Catalog, fixture.Stores);

            worldOne.Bills.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 2);

            Assert.That(worldOne.Bills.BillCount, Is.EqualTo(1));
            Assert.That(worldTwo.Bills.BillCount, Is.EqualTo(0), "a fresh board gets a fresh world");
            Assert.That(worldTwo.Capture().bills.Bills, Is.Empty);
            Assert.That(worldTwo.Recipes.Count, Is.GreaterThan(0), "a fresh world still knows starters");
        }

        [Test]
        public void PerWorkerResolvers_KeepTwoBagsIsolated()
        {
            var catalogFixture = new CraftBoardFixture();
            var workerAFixture = new CraftBoardFixture();
            var workerBFixture = new CraftBoardFixture();
            workerBFixture.Seed("cloth", 2);

            var board = new JobBoard();
            var world = new CraftingWorld(
                board,
                catalogFixture.Catalog,
                worker => worker != null && worker.WorkerId == 2L
                    ? workerBFixture.Stores
                    : workerAFixture.Stores,
                _ => null,
                new FixedRandomSource(0.5f));
            RegisterHandlers(board, world);

            var bill = world.Bills.AddBill(
                CraftBoardFixture.BandageRecipe, "", CraftBillMode.Count, 1);
            Assert.That(bill, Is.Not.Null);

            var workerA = catalogFixture.NewWorker(board, 1L, "worker-a", 5);
            var workerB = catalogFixture.NewWorker(board, 2L, "worker-b", 5);

            JobClaim ignored;
            Assert.That(
                board.TryClaimNext(workerA, CraftBoardFixture.Context, out ignored),
                Is.False,
                "worker A's bag has no cloth");
            Assert.That(
                board.TryClaimNext(workerB, CraftBoardFixture.Context, out ignored),
                Is.True,
                "worker B's bag has the inputs");

            workerB.IsAtWorkPoint = true;
            catalogFixture.Advance(board, workerB, 20f);

            Assert.That(bill.Closed, Is.True);
            Assert.That(workerBFixture.Count("med_bandage"), Is.EqualTo(1));
            Assert.That(workerAFixture.Count("med_bandage"), Is.EqualTo(0));
            Assert.That(workerAFixture.Count("cloth"), Is.EqualTo(0));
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
