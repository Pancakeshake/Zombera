using System;
using NUnit.Framework;
using Zombera.Inventory.Crafting;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     A queue entry's initial state. The constructor is the only place a batch's totals are
    ///     written, so a wrong initial value would surface as a wrong item count after ticking.
    /// </summary>
    [TestFixture]
    public sealed class CraftingQueueEntryTests
    {
        [Test]
        public void Constructor_StartsQueuedWithNothingDone()
        {
            var entry = new CraftingQueueEntry("plank", 3, 2.5f);

            Assert.That(entry.status, Is.EqualTo(CraftingStatus.Queued));
            Assert.That(entry.progressSeconds, Is.EqualTo(0f));
            Assert.That(entry.startedAtGameTime, Is.EqualTo(0d));
        }

        [Test]
        public void Constructor_CountsTheWholeBatchAndLeavesAllOfItRemaining()
        {
            var entry = new CraftingQueueEntry("plank", 3, 2.5f);

            Assert.That(entry.totalQuantity, Is.EqualTo(3));
            Assert.That(entry.quantityRemaining, Is.EqualTo(3));
        }

        [Test]
        public void Constructor_KeepsTheCallersDurationRecipeAndOwners()
        {
            var entry = new CraftingQueueEntry("plank", 1, 7.25f, "unit-7", "station-2");

            Assert.That(entry.recipeId, Is.EqualTo("plank"));
            Assert.That(entry.perItemDurationSeconds, Is.EqualTo(7.25f));
            Assert.That(entry.crafterUnitId, Is.EqualTo("unit-7"));
            Assert.That(entry.stationId, Is.EqualTo("station-2"));
        }

        [Test]
        public void Constructor_GivesEveryEntryItsOwnQueueId()
        {
            var first = new CraftingQueueEntry("plank", 1, 1f);
            var second = new CraftingQueueEntry("plank", 1, 1f);

            Assert.That(first.queueEntryId, Is.Not.Empty);
            Assert.That(first.queueEntryId, Is.Not.EqualTo(second.queueEntryId));
            Assert.That(Guid.TryParse(first.queueEntryId, out _), Is.True,
                "the queue id is a GUID string, so it is unique across a save/load round trip");
        }
    }
}
