using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.LogicTests.InventoryCraft.Shims;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The queue tick: per-item timing, batch accounting, the one-at-a-time crafter rule and the
    ///     failed-completion paths. A tick is the only thing that moves an entry forward.
    /// </summary>
    [TestFixture]
    public sealed class CraftingQueueTickTests : CraftingServiceFixture
    {
        [Test]
        public void TickQueue_AccumulatesTimeWithoutCompletingBeforeTheDuration()
        {
            Register(PlankRecipe(seconds: 2f, woodPerCraft: 2));
            Inventory.AddItem(Support.Def("wood"), 4);
            var entry = Active("plank", 1, 2f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(1f);

            Assert.That(entry.progressSeconds, Is.EqualTo(1f));
            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Active));
            Assert.That(Inventory.GetQuantity(Support.Def("wood")), Is.EqualTo(4),
                "ingredients are spent only when an item completes");
        }

        [Test]
        public void TickQueue_CompletesExactlyAtTheDuration()
        {
            Register(PlankRecipe(seconds: 2f, woodPerCraft: 2));
            Inventory.AddItem(Support.Def("wood"), 4);
            var entry = Active("plank", 1, 2f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(2f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Complete));
            Assert.That(entry.quantityRemaining, Is.EqualTo(0));
            Assert.That(entry.progressSeconds, Is.EqualTo(0f));
            Assert.That(Inventory.GetQuantity(Support.Def("wood")), Is.EqualTo(2));
            Assert.That(Inventory.GetQuantity(Support.Def("plank")), Is.EqualTo(1));
        }

        [Test]
        public void TickQueue_BatchOfTwo_CompletesAfterTheSecondItem()
        {
            Register(PlankRecipe(seconds: 2f, woodPerCraft: 2));
            Inventory.AddItem(Support.Def("wood"), 4);
            var entry = Active("plank", 2, 2f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(2f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Active));
            Assert.That(entry.quantityRemaining, Is.EqualTo(1));
            Assert.That(Inventory.GetQuantity(Support.Def("plank")), Is.EqualTo(1));

            Service.TickQueue(2f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Complete));
            Assert.That(entry.quantityRemaining, Is.EqualTo(0));
            Assert.That(Inventory.GetQuantity(Support.Def("plank")), Is.EqualTo(2));
            Assert.That(Inventory.GetQuantity(Support.Def("wood")), Is.EqualTo(0));
        }

        [Test]
        public void TickQueue_LeftoverTimeIsDiscardedAtItemCompletion()
        {
            Register(PlankRecipe(seconds: 2f));
            Inventory.AddItem(Support.Def("wood"), 4);
            var entry = Active("plank", 2, 2f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(2.5f);

            Assert.That(entry.quantityRemaining, Is.EqualTo(1));
            Assert.That(entry.progressSeconds, Is.EqualTo(0f),
                "the per-item clock resets, so 0.5 s of overshoot does not carry into the next item");
        }

        [Test]
        public void TickQueue_UnknownRecipe_MarksTheEntryFailed()
        {
            var entry = Active("ghost", 1, 1f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(1f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Failed));
            Assert.That(entry.quantityRemaining, Is.EqualTo(1), "a failed item is not counted as made");
        }

        [Test]
        public void TickQueue_IngredientsGone_MarksTheEntryFailedAndGrantsNothing()
        {
            Register(PlankRecipe(seconds: 1f, woodPerCraft: 2));
            var entry = Active("plank", 1, 1f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(1f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Failed));
            Assert.That(Inventory.GetQuantity(Support.Def("plank")), Is.EqualTo(0));
        }

        [Test]
        public void TickQueue_NoResolvableInventory_MarksTheEntryFailed()
        {
            UnityTestDoubles.SetFound<InventoryManager>(null);
            Register(PlankRecipe(seconds: 1f));
            Inventory.AddItem(Support.Def("wood"), 2);
            var entry = Active("plank", 1, 1f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(1f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Failed));
        }

        [Test]
        public void TickQueue_StartsTheNextQueuedEntryForTheSameCrafterOnlyWhenTheFirstIsDone()
        {
            Register(PlankRecipe(seconds: 1f, woodPerCraft: 1));
            Inventory.AddItem(Support.Def("wood"), 10);
            var first = Active("plank", 1, 1f);
            var second = new CraftingQueueEntry("plank", 1, 1f) { status = CraftingStatus.Queued };
            Service.SetQueue(new List<CraftingQueueEntry> { first, second });

            Service.TickQueue(0.5f);

            Assert.That(first.progressSeconds, Is.EqualTo(0.5f));
            Assert.That(second.status, Is.EqualTo(CraftingStatus.Queued),
                "a queued entry does not run while the crafter is busy");
            Assert.That(second.progressSeconds, Is.EqualTo(0f));

            Service.TickQueue(0.5f);

            Assert.That(first.status, Is.EqualTo(CraftingStatus.Complete));
            Assert.That(second.status, Is.EqualTo(CraftingStatus.Active));
            Assert.That(second.progressSeconds, Is.EqualTo(0.5f),
                "the newly started entry begins advancing on the same tick that freed the crafter");
        }

        [Test]
        public void TickQueue_TwoCraftersBothAdvanceInOneTick()
        {
            Register(PlankRecipe(seconds: 10f));
            Inventory.AddItem(Support.Def("wood"), 10);
            var a = Active("plank", 1, 10f);
            a.crafterUnitId = "a";
            var b = Active("plank", 1, 10f);
            b.crafterUnitId = "b";
            Service.SetQueue(new List<CraftingQueueEntry> { a, b });

            Service.TickQueue(1f);

            Assert.That(a.progressSeconds, Is.EqualTo(1f));
            Assert.That(b.progressSeconds, Is.EqualTo(1f));
        }

        [Test]
        public void TickQueue_ZeroDelta_ChangesNothing()
        {
            Register(PlankRecipe(seconds: 1f));
            Inventory.AddItem(Support.Def("wood"), 2);
            var entry = Active("plank", 1, 1f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Service.TickQueue(0f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Active));
            Assert.That(entry.progressSeconds, Is.EqualTo(0f));
            Assert.That(Inventory.GetQuantity(Support.Def("plank")), Is.EqualTo(0));
        }

        [Test]
        public void TickQueue_EmptyQueue_IsHarmless()
        {
            Service.SetQueue(null);

            Assert.DoesNotThrow(() => Service.TickQueue(1f));
            Assert.That(Service.Queue, Is.Empty);
        }
    }
}
