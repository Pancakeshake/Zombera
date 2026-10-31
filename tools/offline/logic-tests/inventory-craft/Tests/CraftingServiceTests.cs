using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Building.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.LogicTests.InventoryCraft.Shims;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     Crafting-service gating and queue admission: what may be crafted, what may be queued, and
    ///     how the skill/trait speed bonus and the one-entry-at-a-time rule behave.
    /// </summary>
    [TestFixture]
    public sealed class CraftingServiceTests : CraftingServiceFixture
    {
        // ---------------------------------------------------------------- CanCraftNow

        [Test]
        public void CanCraftNow_NullRecipeOrInventory_IsFalse()
        {
            var recipe = SimpleRecipe("r", ingredients: Support.Ingredient(Support.Def("wood"), 1));

            Assert.That(Service.CanCraftNow(null, null, Inventory), Is.False);
            Assert.That(Service.CanCraftNow(recipe, null, null), Is.False);
        }

        [Test]
        public void CanCraftNow_StationRequirement_NeedsAKnownStation()
        {
            Inventory.AddItem(Support.Def("wood"), 2);
            var recipe = SimpleRecipe("r", station: CraftingStationType.Campfire,
                ingredients: Support.Ingredient(Support.Def("wood"), 1));

            Assert.That(Service.CanCraftNow(recipe, null, Inventory), Is.False,
                "no campfire is registered, so the station requirement is not met");

            CraftingStation.Registered = new CraftingStation();
            Assert.That(Service.CanCraftNow(recipe, null, Inventory), Is.True);
        }

        [Test]
        public void CanCraftNow_UnparseableSkillName_FailsClosed()
        {
            Inventory.AddItem(Support.Def("wood"), 2);
            var recipe = SimpleRecipe("r", skill: "Bogus",
                ingredients: Support.Ingredient(Support.Def("wood"), 1));

            Assert.That(Service.CanCraftNow(recipe, null, Inventory), Is.False,
                "an unparseable stat name is a content error and must not open the gate for anyone");
        }

        [Test]
        public void CanCraftNow_SkillLevelIsRequiredOnlyWhenTheRecipeAsksForOne()
        {
            Inventory.AddItem(Support.Def("wood"), 4);
            var gated = SimpleRecipe("gated", skill: "Engineering", skillLevel: 3,
                ingredients: Support.Ingredient(Support.Def("wood"), 1));

            Assert.That(Service.CanCraftNow(gated, null, Inventory), Is.False,
                "no unit at all cannot satisfy a level-3 recipe");

            var untrained = new Unit { UnitId = "u", Stats = new UnitStats() };
            Assert.That(Service.CanCraftNow(gated, untrained, Inventory), Is.False);

            var trained = new Unit { UnitId = "u", Stats = new UnitStats() };
            trained.Stats.SetStatLevel(UnitStatKey.Engineering, 3);
            Assert.That(Service.CanCraftNow(gated, trained, Inventory), Is.True);

            var free = SimpleRecipe("free", skill: "Engineering", skillLevel: 0,
                ingredients: Support.Ingredient(Support.Def("wood"), 1));
            Assert.That(Service.CanCraftNow(free, null, Inventory), Is.True,
                "a level-0 recipe needs no unit to stand in for the crafter");
        }

        [Test]
        public void CanCraftNow_ChecksTheIngredientsAndWeight()
        {
            var recipe = PlankRecipe(woodPerCraft: 2);

            Assert.That(Service.CanCraftNow(recipe, null, Inventory), Is.False);

            Inventory.AddItem(Support.Def("wood"), 2);
            Assert.That(Service.CanCraftNow(recipe, null, Inventory), Is.True);
        }

        // ---------------------------------------------------------------- QueueCraft

        [Test]
        public void QueueCraft_RejectsNullRecipeNullInventoryAndNonPositiveQuantity()
        {
            var recipe = PlankRecipe();

            Service.QueueCraft(null, null, Inventory, 1);
            Service.QueueCraft(recipe, null, null, 1);
            Service.QueueCraft(recipe, null, Inventory, 0);
            Service.QueueCraft(recipe, null, Inventory, -2);

            Assert.That(Service.Queue, Is.Empty);
        }

        [Test]
        public void QueueCraft_RefusesARecipeWhoseStationIsNotThere()
        {
            var recipe = SimpleRecipe("smelt", station: CraftingStationType.Forge,
                ingredients: Support.Ingredient(Support.Def("ore"), 1));

            Service.QueueCraft(recipe, null, Inventory, 1);

            Assert.That(Service.Queue, Is.Empty);
        }

        [Test]
        public void QueueCraft_FirstEntryStartsImmediatelyAndSecondWaits()
        {
            Register(PlankRecipe());
            var unit = new Unit { UnitId = "crafter-1" };
            Time.timeAsDouble = 42.5d;

            Service.QueueCraft(Registry.GetRecipeById("plank"), unit, Inventory, 2);
            Service.QueueCraft(Registry.GetRecipeById("plank"), unit, Inventory, 1);

            Assert.That(Service.Queue.Count, Is.EqualTo(2));
            Assert.That(Service.Queue[0].status, Is.EqualTo(CraftingStatus.Active));
            Assert.That(Service.Queue[0].startedAtGameTime, Is.EqualTo(42.5d),
                "an immediately started entry records the game time it started");
            Assert.That(Service.Queue[0].quantityRemaining, Is.EqualTo(2));
            Assert.That(Service.Queue[1].status, Is.EqualTo(CraftingStatus.Queued),
                "a crafter works on one entry at a time");
        }

        [Test]
        public void QueueCraft_TwoDifferentCraftersBothStart()
        {
            Register(PlankRecipe());

            Service.QueueCraft(Registry.GetRecipeById("plank"), new Unit { UnitId = "a" }, Inventory, 1);
            Service.QueueCraft(Registry.GetRecipeById("plank"), new Unit { UnitId = "b" }, Inventory, 1);

            Assert.That(Service.Queue[0].status, Is.EqualTo(CraftingStatus.Active));
            Assert.That(Service.Queue[1].status, Is.EqualTo(CraftingStatus.Active));
        }

        [Test]
        public void QueueCraft_SkillSpeedBonus_IsTwoPercentPerLevel()
        {
            Register(PlankRecipe(seconds: 20f));
            var unit = new Unit { UnitId = "u", Stats = new UnitStats() };
            unit.Stats.SetStatLevel(UnitStatKey.Engineering, 5);

            Service.QueueCraft(Registry.GetRecipeById("plank"), unit, Inventory, 1);

            // 1 + (level 5 * 0.02) = 1.10, so 20 s / 1.10 s.
            Assert.That(Service.Queue[0].perItemDurationSeconds,
                Is.EqualTo(20f / 1.10f).Within(0.0001f));
        }

        [Test]
        public void QueueCraft_HandyAndExpertTraitsShortenTheCraft()
        {
            Register(PlankRecipe(seconds: 10f));
            var unit = new Unit { UnitId = "u", Stats = new UnitStats() };
            unit.Stats.SetStatLevel(UnitStatKey.Engineering, 5);
            var survivor = new Zombera.Systems.SurvivorController();
            UnityTestDoubles.Attach(unit, survivor);

            survivor.Traits.Add("Handy");
            Service.QueueCraft(Registry.GetRecipeById("plank"), unit, Inventory, 1);
            // Level 5 -> +10%, Handy -> +25%, so 10 s / 1.35.
            Assert.That(Service.Queue[0].perItemDurationSeconds,
                Is.EqualTo(10f / 1.35f).Within(0.0001f));

            survivor.Traits.Add("Expert");
            Service.QueueCraft(Registry.GetRecipeById("plank"), unit, Inventory, 1);
            // Expert adds another +50%, so 10 s / 1.85.
            Assert.That(Service.Queue[1].perItemDurationSeconds,
                Is.EqualTo(10f / 1.85f).Within(0.0001f));
        }

        [Test]
        public void QueueCraft_UnresolvableSkillName_GrantsNoSpeedBonus()
        {
            var recipe = Support.Recipe("r", new[] { Support.Ingredient(Support.Def("wood"), 1) },
                new[] { Support.Output(Support.Def("p"), 1) },
                baseCraftSeconds: 8f,
                requiredSkillType: "Retired",
                requiredSkillLevel: 9);
            Register(recipe);
            var unit = new Unit { UnitId = "u", Stats = new UnitStats() };

            Service.QueueCraft(Registry.GetRecipeById("r"), unit, Inventory, 1);

            Assert.That(Service.Queue[0].perItemDurationSeconds, Is.EqualTo(8f),
                "a stat name that does not resolve simply grants no bonus");
        }

        [Test]
        public void QueueCraft_WithoutAUnit_UsesTheRecipeDuration()
        {
            Register(PlankRecipe(seconds: 12f));

            Service.QueueCraft(Registry.GetRecipeById("plank"), null, Inventory, 1);

            Assert.That(Service.Queue[0].perItemDurationSeconds, Is.EqualTo(12f));
            Assert.That(Service.Queue[0].crafterUnitId, Is.Null);
        }

        // ---------------------------------------------------------------- Cancel / clear

        [Test]
        public void SetQueue_NullBecomesAnEmptyQueue()
        {
            Service.SetQueue(null);

            Assert.That(Service.Queue, Is.Not.Null);
            Assert.That(Service.Queue, Is.Empty);
        }

        [Test]
        public void CancelEntry_StopsProgressAndLeavesOtherEntriesAlone()
        {
            Register(PlankRecipe(seconds: 10f));
            Inventory.AddItem(Support.Def("wood"), 10);
            var doomed = Active("plank", 1, 10f);
            var running = Active("plank", 1, 10f);
            Service.SetQueue(new List<CraftingQueueEntry> { doomed, running });

            Service.CancelEntry(doomed.queueEntryId);
            Service.TickQueue(1f);

            Assert.That(doomed.status, Is.EqualTo(CraftingStatus.Cancelled));
            Assert.That(doomed.progressSeconds, Is.EqualTo(0f), "a cancelled entry must not keep ticking");
            Assert.That(running.progressSeconds, Is.EqualTo(1f));
        }

        [Test]
        public void CancelEntry_UnknownId_ChangesNothing()
        {
            var entry = Active("plank", 1, 10f);
            Service.SetQueue(new List<CraftingQueueEntry> { entry });

            Assert.DoesNotThrow(() => Service.CancelEntry("not-a-queue-id"));
            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Active));
        }

        [Test]
        public void ClearFinishedEntries_KeepsEverythingStillInFlight()
        {
            var queued = new CraftingQueueEntry("r", 1, 1f) { status = CraftingStatus.Queued };
            var active = new CraftingQueueEntry("r", 1, 1f) { status = CraftingStatus.Active };
            var paused = new CraftingQueueEntry("r", 1, 1f) { status = CraftingStatus.Paused };
            var complete = new CraftingQueueEntry("r", 1, 1f) { status = CraftingStatus.Complete };
            var failed = new CraftingQueueEntry("r", 1, 1f) { status = CraftingStatus.Failed };
            var cancelled = new CraftingQueueEntry("r", 1, 1f) { status = CraftingStatus.Cancelled };
            Service.SetQueue(new List<CraftingQueueEntry> { queued, active, paused, complete, failed, cancelled });

            Service.ClearFinishedEntries();

            Assert.That(Service.Queue, Is.EquivalentTo(new[] { queued, active, paused }));
        }

        // ---------------------------------------------------------------- CraftInstant

        [Test]
        public void CraftInstant_ExecutesTheRecipeImmediately()
        {
            var recipe = PlankRecipe(woodPerCraft: 2);
            Inventory.AddItem(Support.Def("wood"), 2);

            Assert.That(Service.CraftInstant(recipe, Inventory), Is.True);
            Assert.That(Inventory.GetQuantity(Support.Def("wood")), Is.EqualTo(0));
            Assert.That(Inventory.GetQuantity(Support.Def("plank")), Is.EqualTo(1));

            Assert.That(Service.CraftInstant(null, Inventory), Is.False);
        }
    }
}
