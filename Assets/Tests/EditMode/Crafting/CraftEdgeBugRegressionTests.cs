using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftEdgeBugRegressionTests
    {
        [Test]
        public void FullSpanSalvageReturnsMidpoint()
        {
            var table = new SalvageTable();
            table.AddDef("crate", SalvageLine.Create("wood", 0, int.MaxValue));
            var result = SalvageRules.Roll(table, "crate", null, null, 1f, 100f,
                new FixedRandomSource(0.5f), null, new SalvageYield[1]);

            Assert.That(result.TotalQuantity, Is.EqualTo(1_073_741_824));
        }

        [Test]
        public void BladeRepairRejectsHammerByInstanceId()
        {
            var fixture = new CraftBoardFixture();
            var stores = new FakeItemInstanceStores();
            var hammer = stores.Seed("hammer", 1, 1, 0.4f, 1f, "blunt");
            stores.Seed("knife", 1, 1, 0.4f, 1f, "blade");
            stores.Seed("metal", 1, 1, 1f, 1f, "scrap");
            var bill = fixture.AddBill(CraftBoardFixture.RepairRecipe, "", CraftBillMode.Count, 1);
            bill.TargetInstanceId = hammer.Id;
            var handler = new CraftJobHandler(fixture.Catalog, fixture.Ledger, new RepeatCraftFalloff());
            var written = handler.Tick(bill, ref bill.ProgressMinutes, 5f, 1f, fixture.Stations,
                stores, null, null, new CraftCompletion[1], stores);

            Assert.That(written, Is.Zero);
            Assert.That(hammer.Condition, Is.EqualTo(0.4f));
            Assert.That(stores.Count("metal"), Is.EqualTo(1));
            Assert.That(handler.CanStart(bill, 1f, fixture.Stations, stores, null, out var reason, stores), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.TargetMissing));
        }

        [Test]
        public void LoadAssignsLegacyBillAResolvableOwner()
        {
            var fixture = new CraftBoardFixture();
            var bill = fixture.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            var other = fixture.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            fixture.Ledger.Hold(bill.BillId, new[] { TakenItem.Create("wood", 2, 1) });
            var state = fixture.Book.Capture();
            state.Bills[0].OwnerId = 0;
            state.Bills[1].OwnerId = 1;
            state.Bills.Add(new CraftBill { BillId = "bill:4", OwnerId = -1, RecipeId = bill.RecipeId });

            var loaded = new CraftBoardFixture();
            loaded.Book.LoadState(state);

            Assert.That(loaded.Book.TryGetBill(bill.BillId, out var migrated), Is.True);
            Assert.That(migrated.OwnerId, Is.GreaterThan(0L));
            Assert.That(loaded.Book.TryGetBillByOwnerId(migrated.OwnerId, out var found), Is.True);
            Assert.That(found, Is.SameAs(migrated));
            Assert.That(loaded.Book.TryGetBillByOwnerId(1, out var saved), Is.True);
            Assert.That(saved.BillId, Is.EqualTo(other.BillId));
            var next = loaded.AddBill(bill.RecipeId, "", CraftBillMode.Count, 1);
            Assert.That(next.BillId, Is.Not.EqualTo("bill:4"));
            Assert.That(loaded.Book.TryGetBill("bill:4", out var legacy), Is.True);
            Assert.That(loaded.Book.TryGetBillByOwnerId(legacy.OwnerId, out var owner), Is.True);
            Assert.That(owner, Is.SameAs(legacy));
            Assert.That(loaded.Book.CancelBill(found.BillId, "cancel", loaded.Stores, out _), Is.True);
            Assert.That(loaded.Count("wood"), Is.EqualTo(2));
        }

        [Test]
        public void RefusedOutputCannotBeGrantedTwice()
        {
            var fixture = new CraftBoardFixture();
            var bill = fixture.AddBill(CraftBoardFixture.PlankRecipe, "", CraftBillMode.Count, 1);
            Assert.That(fixture.Catalog.TryGet(bill.RecipeId, out var recipe), Is.True);
            recipe.Outputs.Add(new OutputLine { DefId = "sawdust", Qty = 1 });
            var stores = new FakeCraftStores { FailAddDefId = "sawdust" };
            stores.Seed("wood", 2, 1);
            var handler = new CraftJobHandler(fixture.Catalog, fixture.Ledger, new RepeatCraftFalloff());
            var completions = new CraftCompletion[1];
            int Tick() => handler.Tick(bill, ref bill.ProgressMinutes, recipe.EffectiveWorkMinutes,
                1f, fixture.Stations, stores, null, completions);

            Assert.That(Tick(), Is.Zero);
            Assert.That(stores.Count("plank"), Is.Zero);
            Assert.That(fixture.Ledger.HasHeld(bill.BillId), Is.True);

            stores.AllowTake = false;
            Assert.That(Tick(), Is.EqualTo(1));
            Assert.That(completions[0].BillId, Is.EqualTo(bill.BillId));
            Assert.That(fixture.Ledger.HasHeld(bill.BillId), Is.False);
            Assert.That(Tick(), Is.Zero);
            Assert.That(stores.Count("plank"), Is.EqualTo(recipe.Outputs[0].Qty));
            Assert.That(stores.Count("sawdust"), Is.Zero);
        }

        [Test]
        public void RefundRetryPaysEachLineOnce()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill", new[]
            {
                TakenItem.Create("thread", 1, 1),
                TakenItem.Create("cloth", 4, 1),
                TakenItem.Create("wood", 6, 1)
            });
            var stores = new FakeCraftStores { FailAddDefId = "wood", AllowTake = false };
            var refunded = new List<TakenItem>();
            Assert.That(ledger.TryRefundInto("bill", 0.5f, stores, refunded), Is.False);
            Assert.That(stores.Count("cloth"), Is.EqualTo(2));

            stores.FailAddDefId = null;
            Assert.That(ledger.TryRefundInto("bill", 0.5f, stores, refunded), Is.True);
            Assert.That(stores.Count("cloth"), Is.EqualTo(2));
            Assert.That(stores.Count("wood"), Is.EqualTo(3));
            Assert.That(ledger.HasHeld("bill"), Is.False);
        }
    }
}
