// C6 repair proof: the §10 math applies to the chosen instance, the target tag line is never consumed,
// a missing target blocks instead of throwing, and the durable target id survives the bill save shape.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class RepairJobTests
    {
        private const string RepairRecipe =
            "{\"id\":\"repair_blade\",\"displayName\":\"Repair Blade\",\"category\":\"Misc\"," +
            "\"inputs\":[{\"tag\":\"blade\",\"qty\":1},{\"tag\":\"scrap\",\"qty\":1}]," +
            "\"tools\":[],\"station\":{\"typeId\":\"none\",\"minTier\":1}," +
            "\"workMinutes\":5,\"minLevel\":0,\"outputs\":[]," +
            "\"qualityMode\":\"None\",\"discovery\":\"Starter\"," +
            "\"repairOf\":[\"blade\"]}";

        [Test]
        public void RepairAppliesMathAndNeverConsumesTheTarget()
        {
            var catalog = Parse(RepairRecipe);
            RecipeDef recipe;
            Assert.That(catalog.TryGet("repair_blade", out recipe), Is.True);

            var stores = new FakeItemInstanceStores();
            var target = stores.Seed("weapon_katana", 1, 1, 0.4f, 0.8f, "blade");
            stores.Seed("mat_scrap_metal", 2, 1, 1f, 1f, "scrap");

            var bill = new CraftBill
            {
                BillId = "bill:1",
                RecipeId = "repair_blade",
                Mode = CraftBillMode.Count,
                Count = 1,
                TargetInstanceId = target.Id
            };
            var handler = new CraftJobHandler(catalog, new BillLedger(), new RepeatCraftFalloff());
            CraftBlockReason reason;
            Assert.That(
                handler.CanStart(bill, 50f, new StationRegistry(), stores, null, out reason, stores),
                Is.True, reason.ToString());

            var completions = new CraftCompletion[4];
            var progress = 0f;
            var written = handler.Tick(
                bill, ref progress, 5f, 50f, new StationRegistry(), stores, null,
                new FixedRandomSource(0.5f), completions, stores);

            var expected = RepairRules.Apply(0.4f, 0.8f, 50f);
            Assert.That(written, Is.EqualTo(1));
            Assert.That(stores.Contains(target.Id), Is.True, "the target instance must still exist");
            Assert.That(target.Qty, Is.EqualTo(1));
            Assert.That(target.Condition, Is.EqualTo(expected.Condition).Within(1e-5f));
            Assert.That(target.MaxCondition, Is.EqualTo(expected.MaxCondition).Within(1e-5f));
            Assert.That(stores.Count("mat_scrap_metal"), Is.EqualTo(1), "scrap is consumed");
            Assert.That(stores.CountTag("blade"), Is.EqualTo(1), "the target tag line is not consumed");
            Assert.That(completions[0].XpAwarded,
                Is.EqualTo(RepairRules.RepairXp(recipe, 50f, 1f)).Within(1e-5f));
        }

        [Test]
        public void MissingTargetBlocksAndLeavesInputsUntouched()
        {
            var catalog = Parse(RepairRecipe);
            var stores = new FakeItemInstanceStores();
            stores.Seed("mat_scrap_metal", 2, 1, 1f, 1f, "scrap");
            var bill = new CraftBill
            {
                BillId = "bill:2",
                RecipeId = "repair_blade",
                Mode = CraftBillMode.Count,
                Count = 1,
                TargetInstanceId = 999L
            };

            var handler = new CraftJobHandler(catalog, new BillLedger(), new RepeatCraftFalloff());
            CraftBlockReason reason;
            Assert.That(
                handler.CanStart(bill, 50f, new StationRegistry(), stores, null, out reason, stores),
                Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.TargetMissing));

            var completions = new CraftCompletion[2];
            var progress = 0f;
            Assert.That(handler.Tick(
                bill, ref progress, 5f, 50f, new StationRegistry(), stores, null,
                new FixedRandomSource(0.5f), completions, stores), Is.EqualTo(0));
            Assert.That(stores.Count("mat_scrap_metal"), Is.EqualTo(2), "no throw, no consumption");
        }

        // Director default (S2 wave 2): repairing an item already at full condition is refused and uses no materials.
        [Test]
        public void FullConditionTargetIsRefusedAndKeepsItsCeiling()
        {
            var catalog = Parse(RepairRecipe);
            var stores = new FakeItemInstanceStores();
            var target = stores.Seed("weapon_katana", 1, 1, 0.8f, 0.8f, "blade");
            stores.Seed("mat_scrap_metal", 2, 1, 1f, 1f, "scrap");
            var bill = new CraftBill
            {
                BillId = "bill:3", RecipeId = "repair_blade", Mode = CraftBillMode.Count, Count = 1,
                TargetInstanceId = target.Id
            };
            var handler = new CraftJobHandler(catalog, new BillLedger(), new RepeatCraftFalloff());
            Assert.That(handler.CanStart(bill, 50f, new StationRegistry(), stores, null, out var reason, stores), Is.False);
            Assert.That(reason, Is.EqualTo(CraftBlockReason.TargetUndamaged));

            var progress = 0f;
            Assert.That(handler.Tick(
                bill, ref progress, 50f, 50f, new StationRegistry(), stores, null,
                new FixedRandomSource(0.5f), new CraftCompletion[2], stores), Is.EqualTo(0));
            Assert.That(stores.Count("mat_scrap_metal"), Is.EqualTo(2), "no materials are used");
            Assert.That(target.MaxCondition, Is.EqualTo(0.8f).Within(1e-5f), "the ceiling is not lowered");
        }

        [Test]
        public void TargetInstanceIdSurvivesCaptureAndLoad()
        {
            var catalog = Parse(RepairRecipe);
            var board = new JobBoard();
            var book = new CraftBillBook(catalog, new BillLedger(), new StationRegistry(), board);
            var bill = book.AddBill(
                "repair_blade", "", CraftBillMode.Count, 1, System.Numerics.Vector3.Zero, 41L);
            Assert.That(bill, Is.Not.Null);

            var state = book.Capture();
            var restored = new CraftBillBook(catalog, new BillLedger(), new StationRegistry(), new JobBoard());
            restored.LoadState(state);

            CraftBill loaded;
            Assert.That(restored.TryGetBill(bill.BillId, out loaded), Is.True);
            Assert.That(loaded.TargetInstanceId, Is.EqualTo(41L));
        }

        [Test]
        public void RepairThroughTheBoardReportsXpExactlyOnce()
        {
            var fixture = new CraftBoardFixture();
            fixture.Seed("weapon_katana", 1);
            var target = fixture.Bag.Contents[0];
            fixture.Damage("weapon_katana", 60);
            fixture.Seed("mat_scrap_metal", 1);

            var bill = fixture.Book.AddBill(
                CraftBoardFixture.RepairRecipe, "", CraftBillMode.Count, 1,
                System.Numerics.Vector3.Zero, target.InstanceId);
            Assert.That(bill, Is.Not.Null);
            var worker = fixture.NewWorker(7L, "repair-worker", 50);
            var awards = fixture.Awards();
            Assert.That(fixture.Claim(worker), Is.True);

            fixture.Advance(worker, 6f);

            RecipeDef recipe;
            Assert.That(fixture.Catalog.TryGet(CraftBoardFixture.RepairRecipe, out recipe), Is.True);
            Assert.That(awards.Count, Is.EqualTo(1), "one ReportXp for one repair completion");
            Assert.That(awards[0].SkillKey, Is.EqualTo("crafting"));
            Assert.That(awards[0].Xp, Is.EqualTo(RepairRules.RepairXp(recipe, 50f, 1f)).Within(1e-5f));
            Assert.That(fixture.Count("weapon_katana"), Is.EqualTo(1), "the target is not consumed");
            Assert.That(target.Condition,
                Is.EqualTo(RepairRules.Apply(0.4f, 1f, 50f).Condition).Within(1e-5f));
        }

        private static RecipeCatalog Parse(params string[] recipes)
        {
            List<string> errors;
            var catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(recipes), out errors);
            Assert.That(errors, Is.Empty, string.Join("\n", errors));
            return catalog;
        }
    }
}
