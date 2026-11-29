// S2 wave 2 proof: a cancel refund the stores refuse stays held and leaves the bill open, and an
// UntilStock bill whose stock fills mid-craft hands its held inputs back before it closes.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Jobs;
using Zombera.Tests.EditMode.Crafting;

namespace Zombera.OfflineCrafting.Tests
{
    [TestFixture]
    public sealed class RefundAndUntilStockTests
    {
        private static RecipeCatalog Catalog()
        {
            var catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(
                CatalogTestData.Recipe(id: "r1",
                    inputs: "[{\"defId\":\"wood\",\"qty\":2},{\"defId\":\"nail\",\"qty\":1}]",
                    outputs: "[{\"defId\":\"plank\",\"qty\":1}]",
                    workMinutes: "10", qualityMode: "None")), out List<string> errors);
            Assert.That(errors, Is.Empty);
            return catalog;
        }

        private static FakeCraftStores SeededStores()
        {
            var stores = new FakeCraftStores();
            stores.Seed("wood", 2, 1);
            stores.Seed("nail", 1, 1);
            return stores;
        }

        private static int Work(CraftJobHandler handler, CraftBill bill, FakeCraftStores stores, ref float progress)
        {
            return handler.Tick(bill, ref progress, 5f, 1f, new StationRegistry(), stores, null,
                new FixedRandomSource(0.5f), new CraftCompletion[4]);
        }

        [Test]
        public void CancelRefusedByAFullBagKeepsEveryInputHeld()
        {
            var ledger = new BillLedger();
            var handler = new CraftJobHandler(Catalog(), ledger, new RepeatCraftFalloff());
            var stores = SeededStores();
            var bill = new CraftBill { BillId = "bill_1", RecipeId = "r1", Mode = CraftBillMode.Count, Count = 1 };
            var progress = 0f;
            Assert.That(Work(handler, bill, stores, ref progress), Is.EqualTo(0));
            Assert.That(ledger.HeldLineCount(bill.BillId), Is.EqualTo(2));

            stores.FailAddDefId = "nail";
            Assert.That(handler.Cancel(bill, 0.05f, stores), Is.Empty, "a refused line refunds nothing");
            Assert.That(ledger.HeldLineCount(bill.BillId), Is.EqualTo(2), "the refund must stay held, not vanish");
            Assert.That(stores.Count("wood"), Is.EqualTo(0), "the wood added before the refusal is taken back");

            stores.FailAddDefId = null;
            Assert.That(handler.Cancel(bill, 0.05f, stores).Count, Is.EqualTo(2));
            Assert.That(stores.Count("wood"), Is.EqualTo(2));
            Assert.That(stores.Count("nail"), Is.EqualTo(1));
            Assert.That(ledger.HasHeld(bill.BillId), Is.False);
        }

        [Test]
        public void CancelBillRefusedByAFullBagLeavesTheBillOpen()
        {
            var ledger = new BillLedger();
            var book = new CraftBillBook(Catalog(), ledger, new StationRegistry(), new JobBoard());
            var bill = book.AddBill("r1", null, CraftBillMode.Count, 1);
            ledger.Hold(bill.BillId, new List<TakenItem> { TakenItem.Create("wood", 2, 1), TakenItem.Create("nail", 1, 1) });
            var stores = new FakeCraftStores { FailAddDefId = "nail" };

            Assert.That(book.CancelBill(bill.BillId, "test", stores, out var refund), Is.False);
            Assert.That(refund, Is.Empty);
            Assert.That(bill.Closed, Is.False, "a refused refund must not close the bill");
            Assert.That(ledger.HeldLineCount(bill.BillId), Is.EqualTo(2));
            Assert.That(book.TryGetJobId(bill.BillId, out _), Is.True, "the job stays posted");

            stores.FailAddDefId = null;
            Assert.That(book.CancelBill(bill.BillId, "test", stores, out refund), Is.True);
            Assert.That(refund.Count, Is.EqualTo(2));
            Assert.That(bill.Closed, Is.True);
            Assert.That(stores.Count("wood"), Is.EqualTo(2));
        }

        [Test]
        public void UntilStockFilledMidCraftHandsTheInputsBack()
        {
            var ledger = new BillLedger();
            var handler = new CraftJobHandler(Catalog(), ledger, new RepeatCraftFalloff());
            var stores = SeededStores();
            var bill = new CraftBill { BillId = "bill_1", RecipeId = "r1", Mode = CraftBillMode.UntilStock, Count = 1 };
            var progress = 0f;
            Assert.That(Work(handler, bill, stores, ref progress), Is.EqualTo(0));
            Assert.That(stores.Count("wood"), Is.EqualTo(0));

            stores.Seed("plank", 1, 1);
            Assert.That(Work(handler, bill, stores, ref progress), Is.EqualTo(0));
            Assert.That(ledger.HasHeld(bill.BillId), Is.False, "a satisfied bill holds nothing");
            Assert.That(stores.Count("wood"), Is.EqualTo(2));
            Assert.That(stores.Count("nail"), Is.EqualTo(1));
        }

        [Test]
        public void UntilStockClosedOnTheBoardReturnsItsInputs()
        {
            var fx = new CraftBoardFixture();
            fx.Seed("cloth", 2);
            var bill = fx.AddBill(CraftBoardFixture.BandageRecipe, "", CraftBillMode.UntilStock, 1);
            var worker = fx.NewWorker(1L, "mara", 1);
            Assert.That(fx.Claim(worker), Is.True);
            fx.Advance(worker, 1f);
            Assert.That(fx.Ledger.HasHeld(bill.BillId), Is.True, "the craft started and holds its cloth");

            fx.Seed("med_bandage", 1);
            fx.Advance(worker, 1f);
            Assert.That(bill.Closed, Is.True);
            Assert.That(fx.Ledger.HasHeld(bill.BillId), Is.False);
            Assert.That(fx.Count("cloth"), Is.EqualTo(2), "closing the bill must not strand its inputs");
        }
    }
}
