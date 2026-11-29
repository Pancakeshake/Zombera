// S2 item-loss proof: when the stores refuse a craft output, the held inputs must stay held and the
// bill must not count a completion; the craft finishes once the output fits.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Tests.EditMode.Crafting;

namespace Zombera.OfflineCrafting.Tests
{
    [TestFixture]
    public sealed class OutputRefusedTests
    {
        [Test]
        public void RefusedOutputKeepsInputsHeldAndRetriesWhenItFits()
        {
            List<string> errors;
            var catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(
                CatalogTestData.Recipe(
                    id: "r1",
                    inputs: "[{\"defId\":\"wood\",\"qty\":2}]",
                    outputs: "[{\"defId\":\"plank\",\"qty\":1}]",
                    workMinutes: "10",
                    qualityMode: "None")), out errors);
            Assert.That(errors, Is.Empty);
            var ledger = new BillLedger();
            var handler = new CraftJobHandler(catalog, ledger, new RepeatCraftFalloff());
            var stores = new FakeCraftStores { FailAddDefId = "plank" };
            stores.Seed("wood", 2, 1);
            var stations = new StationRegistry();
            var completions = new CraftCompletion[4];
            var bill = new CraftBill { BillId = "bill_1", RecipeId = "r1", Mode = CraftBillMode.Count, Count = 1 };
            var progress = 0f;

            var done = handler.Tick(bill, ref progress, 20f, 1f, stations, stores, null, new FixedRandomSource(0.5f), completions);

            Assert.That(done, Is.EqualTo(0), "a refused output is not a completion");
            Assert.That(bill.Done, Is.EqualTo(0));
            Assert.That(ledger.HasHeld(bill.BillId), Is.True, "the wood must stay held, not vanish");
            Assert.That(stores.Count("plank"), Is.EqualTo(0));

            stores.FailAddDefId = null;
            done = handler.Tick(bill, ref progress, 20f, 1f, stations, stores, null, new FixedRandomSource(0.5f), completions);

            Assert.That(done, Is.EqualTo(1));
            Assert.That(stores.Count("plank"), Is.EqualTo(1));
            Assert.That(ledger.HasHeld(bill.BillId), Is.False);
        }
    }
}
