using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The single take-all loot path. The invariant under test is conservation: whatever leaves the
    ///     container arrives in the bag, and whatever does not fit stays put — nothing is created or lost.
    /// </summary>
    [TestFixture]
    public sealed class ContainerLootTransferTests
    {
        private ItemDef _wood;
        private ItemDef _stone;
        private ItemDef _cloth;
        private ItemCatalog _catalog;

        [SetUp]
        public void SetUp()
        {
            _wood = Support.CoreDef("wood", weightKg: 1f);
            _stone = Support.CoreDef("stone", weightKg: 1f);
            _cloth = Support.CoreDef("cloth", weightKg: 1f);
            _catalog = Support.Catalog(_wood, _stone, _cloth);
            InventorySeams.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            InventorySeams.ResetForTests();
        }

        private ItemContainer Source(params (ItemDef def, int quantity)[] contents)
        {
            var from = Support.Container("from", ItemOwner.Household("house:7"), _catalog);
            for (var i = 0; i < contents.Length; i++)
            {
                Assert.That(from.TryAdd(contents[i].def.Id, contents[i].quantity), Is.True,
                    "test setup: the source container must accept its own contents");
            }

            return from;
        }

        private ItemContainer Bag(float maxWeightKg, string storeId = "bag")
        {
            return Support.Container(storeId, ItemOwner.Player, _catalog, maxWeightKg);
        }

        private static int Units(ItemContainer container, ItemDef def)
        {
            return container.Count(def.Id);
        }

        [Test]
        public void TakeAll_NullOrEmptySource_MovesNothing()
        {
            var bag = Bag(100f);
            var empty = Support.Container("empty", ItemOwner.Household("h"), _catalog);

            Assert.That(ContainerLootTransfer.TakeAll(
                null, bag, ItemOwner.Household("h"), false, null, null, default, out var reported1), Is.EqualTo(0));
            Assert.That(reported1, Is.False);

            Assert.That(ContainerLootTransfer.TakeAll(
                empty, null, ItemOwner.Household("h"), false, null, null, default, out var reported2), Is.EqualTo(0));
            Assert.That(reported2, Is.False);

            Assert.That(ContainerLootTransfer.TakeAll(
                empty, bag, ItemOwner.Household("h"), false, null, null, default, out var reported3), Is.EqualTo(0));
            Assert.That(reported3, Is.False);
        }

        [Test]
        public void TakeAll_WhenEverythingFits_MovesEveryUnit()
        {
            var from = Source((_wood, 3), (_stone, 2));
            var bag = Bag(100f);

            var moved = ContainerLootTransfer.TakeAll(
                from, bag, ItemOwner.Household("house:7"), false, null, null, default, out _);

            Assert.That(moved, Is.EqualTo(5));
            Assert.That(from.Contents, Is.Empty);
            Assert.That(Units(bag, _wood), Is.EqualTo(3));
            Assert.That(Units(bag, _stone), Is.EqualTo(2));
        }

        [Test]
        public void TakeAll_WhenTheBagFills_LeavesTheRestInTheContainerAndConservesTheTotal()
        {
            // Four wood fit in a 5 kg bag; the six-stone stack does not, so it must stay behind.
            var from = Source((_wood, 4), (_stone, 6));
            var bag = Bag(5f);

            var moved = ContainerLootTransfer.TakeAll(
                from, bag, ItemOwner.Household("house:7"), false, null, null, default, out _);

            Assert.That(moved, Is.EqualTo(4), "only whole stacks that fit are moved");
            Assert.That(Units(bag, _wood), Is.EqualTo(4));
            Assert.That(Units(bag, _stone), Is.EqualTo(0));
            Assert.That(Units(from, _wood), Is.EqualTo(0));
            Assert.That(Units(from, _stone), Is.EqualTo(6), "the stack that did not fit stays in the container");
            Assert.That(Units(bag, _wood) + Units(bag, _stone) + Units(from, _wood) + Units(from, _stone),
                Is.EqualTo(10), "a partial transfer conserves every unit");
        }

        [Test]
        public void TakeAll_EachStackIsAttemptedIndependently()
        {
            // A heavy stack that cannot fit must not abort the smaller stack behind it.
            var heavy = Support.CoreDef("anvil", weightKg: 20f);
            var catalog = Support.Catalog(heavy, _cloth);
            var from = Support.Container("from", ItemOwner.None, catalog);
            from.TryAdd(heavy.Id, 1);
            from.TryAdd(_cloth.Id, 1);
            var bag = Support.Container("bag", ItemOwner.Player, catalog, maxWeightKg: 5f);

            var moved = ContainerLootTransfer.TakeAll(
                from, bag, ItemOwner.None, false, null, null, default, out _);

            Assert.That(moved, Is.EqualTo(1));
            Assert.That(Units(bag, _cloth), Is.EqualTo(1));
            Assert.That(Units(bag, heavy), Is.EqualTo(0));
            Assert.That(Units(from, heavy), Is.EqualTo(1), "the anvil is still in the container");
        }

        [Test]
        public void TakeAll_AcrossTwoBags_StillConservesTheTotal()
        {
            // Non-stackable bolts: ten separate instances, so the bags can be filled one unit at a time.
            var bolt = Support.CoreDef("bolt", weightKg: 1f, stackable: false, maxStack: 1);
            var catalog = Support.Catalog(bolt);
            var from = Support.Container("from", ItemOwner.None, catalog);
            for (var i = 0; i < 10; i++)
            {
                Assert.That(from.TryAdd(bolt.Id, 1), Is.True);
            }

            var first = Support.Container("bag-a", ItemOwner.Player, catalog, maxWeightKg: 3f);
            var second = Support.Container("bag-b", ItemOwner.Player, catalog, maxWeightKg: 4f);

            var firstMoved = ContainerLootTransfer.TakeAll(
                from, first, ItemOwner.None, false, null, null, default, out _);
            var secondMoved = ContainerLootTransfer.TakeAll(
                from, second, ItemOwner.None, false, null, null, default, out _);

            Assert.That(firstMoved, Is.EqualTo(3));
            Assert.That(secondMoved, Is.EqualTo(4));
            Assert.That(Units(from, bolt), Is.EqualTo(3));
            Assert.That(Units(first, bolt) + Units(second, bolt) + Units(from, bolt), Is.EqualTo(10));
        }

        [Test]
        public void TakeAll_ReportsStealingOnce_ForEveryStackTaken()
        {
            var from = Source((_wood, 1), (_stone, 1), (_cloth, 1));
            var bag = Bag(100f);
            var reporter = new RecordingTheftReporter();
            var owner = ItemOwner.Household("house:7");

            var moved = ContainerLootTransfer.TakeAll(
                from, bag, owner, false, reporter, "actor", default, out var theftReported);

            Assert.That(moved, Is.EqualTo(3));
            Assert.That(theftReported, Is.True);
            Assert.That(reporter.Reports.Count, Is.EqualTo(1), "one witness report per take-all action");
            Assert.That(reporter.Reports[0].Key, Is.EqualTo(owner.StolenKey));
        }

        [Test]
        public void TakeAll_MarksTheMovedInstancesStolen_WhenTheTakeIsTheft()
        {
            var from = Source((_wood, 2));
            var bag = Bag(100f);
            var owner = ItemOwner.Household("house:7");

            ContainerLootTransfer.TakeAll(from, bag, owner, false, null, null, default, out _);

            Assert.That(bag.Contents[0].StolenFromOwnerKey, Is.EqualTo(owner.StolenKey));
        }

        [Test]
        public void TakeAll_WhenNothingFits_DoesNotReportTheft()
        {
            var from = Source((_wood, 2));
            var bag = Bag(0f);
            var reporter = new RecordingTheftReporter();

            var moved = ContainerLootTransfer.TakeAll(
                from, bag, ItemOwner.Household("house:7"), false, reporter, null, default, out var theftReported);

            Assert.That(moved, Is.EqualTo(0));
            Assert.That(theftReported, Is.False, "an empty take is not a theft report");
            Assert.That(reporter.Reports, Is.Empty);
        }

        [Test]
        public void TakeAll_WhenTheHouseHasLapsed_DoesNotReportTheft()
        {
            var from = Source((_wood, 2));
            var bag = Bag(100f);
            var reporter = new RecordingTheftReporter();

            var moved = ContainerLootTransfer.TakeAll(
                from, bag, ItemOwner.Household("house:7"), true, reporter, null, default, out var theftReported);

            Assert.That(moved, Is.EqualTo(2));
            Assert.That(theftReported, Is.False, "an uninhabited house has no victim to report to");
            Assert.That(reporter.Reports, Is.Empty);
            Assert.That(bag.Contents[0].StolenFromOwnerKey, Is.EqualTo(0L),
                "loot from a lapsed house is not marked stolen");
        }

        [Test]
        public void TakeAll_UnownedOrPlayerContainers_AreNeverTheft()
        {
            var unowned = Source((_wood, 1));
            var playerOwned = Support.Container("player", ItemOwner.Player, _catalog);
            playerOwned.TryAdd(_wood.Id, 1);
            var bag = Bag(100f);
            var reporter = new RecordingTheftReporter();

            ContainerLootTransfer.TakeAll(unowned, bag, ItemOwner.None, false, reporter, null, default, out var a);
            ContainerLootTransfer.TakeAll(playerOwned, bag, ItemOwner.Player, false, reporter, null, default, out var b);

            Assert.That(a, Is.False);
            Assert.That(b, Is.False);
            Assert.That(reporter.Reports, Is.Empty);
        }

        // ---------------------------------------------------------------- D4 lapse

        [Test]
        public void ResidentsAllDeadOrTurned_OnlyAppliesToAKeyedHousehold()
        {
            var residency = new FakeResidency();
            residency.Residents["house:7"] = new[] { 1, 2 };
            residency.Alive[1] = false;
            residency.Alive[2] = false;
            InventorySeams.InstallHouseResidency(residency);

            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:7")), Is.True);
            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Player), Is.False);
            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.None), Is.False);
            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household(string.Empty)), Is.False);
        }

        [Test]
        public void ResidentsAllDeadOrTurned_UsesTheAggregateQueryWhenItCanAnswer()
        {
            var residency = new FakeResidency();
            residency.Residents["house:7"] = new[] { 1, 2, 3 };
            InventorySeams.InstallHouseResidency(residency);

            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:7")), Is.True,
                "three residents, none alive: the house has lapsed");

            residency.Alive[2] = true;
            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:7")), Is.False,
                "one living resident keeps the house owned");

            residency.Residents["house:9"] = new int[0];
            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:9")), Is.False,
                "a house with no residents at all is not the D4 lapse");
        }

        [Test]
        public void ResidentsAllDeadOrTurned_FallsBackToPerPersonReads()
        {
            var residency = new PersonOnlyResidency();
            residency.Residents["house:7"] = new[] { 1, 2 };
            residency.Alive[1] = false;
            residency.Alive[2] = false;
            InventorySeams.InstallHouseResidency(residency);

            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:7")), Is.True);

            residency.Alive[2] = true;
            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:7")), Is.False);

            residency.Unknown.Add(1);
            residency.Alive[2] = false;
            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:7")), Is.False,
                "an unreadable resident counts as living, so the lapse is not declared on unknown data");
        }

        [Test]
        public void ResidentsAllDeadOrTurned_NoSeamInstalled_IsFalse()
        {
            InventorySeams.ResetForTests();

            Assert.That(ContainerLootTransfer.ResidentsAllDeadOrTurned(ItemOwner.Household("house:7")), Is.False);
        }
    }
}
