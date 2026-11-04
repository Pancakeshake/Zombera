// C6 prop-salvage proof: (houseKey, propIndex) state roundtrip, the game-minute session + 1 s noise
// throttle, the resolver priority order and Inventory's untouched-vs-looted Destroy distinction.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Inventory;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class PropSalvageTests
    {
        [Test]
        public void LedgerRoundtripKeepsTheStableHouseKeyAndIndex()
        {
            var ledger = new PropSalvageLedger();
            Assert.That(ledger.Mark("house|7", 3), Is.True);
            Assert.That(ledger.Mark("house|7", 3), Is.False, "marking twice does not duplicate");
            Assert.That(ledger.IsSalvaged("house|7", 3), Is.True);

            var state = ledger.Capture();
            Assert.That(state.props.Count, Is.EqualTo(1));

            var restored = new PropSalvageLedger();
            restored.Load(state);
            Assert.That(restored.IsSalvaged("house|7", 3), Is.True);
            Assert.That(restored.IsSalvaged("house|7", 4), Is.False);
        }

        [Test]
        public void SessionIsSlowLoudAndThrottledToOneSecond()
        {
            var session = PropSalvageSession.Begin("house|7", 3, 60f, 18f);
            Assert.That(session.Progress01, Is.EqualTo(0f));

            bool noise;
            Assert.That(session.Tick(30f, 10f, out noise), Is.False);
            Assert.That(noise, Is.True, "the first tick starts the work noise");
            Assert.That(session.Progress01, Is.EqualTo(0.5f).Within(1e-5f));

            Assert.That(session.Tick(1f, 10.5f, out noise), Is.False);
            Assert.That(noise, Is.False, "0.5 s later is still inside the throttle");
            Assert.That(session.Tick(1f, 11f, out noise), Is.False);
            Assert.That(noise, Is.True);
            Assert.That(session.Tick(30f, 11f, out noise), Is.True, "60 game minutes completes");
        }

        [Test]
        public void PropRollsStayInsideTheD5Band()
        {
            var low = PropSalvageSession.Begin("h", 1, new FixedRandomSource(0f));
            var high = PropSalvageSession.Begin("h", 1, new FixedRandomSource(0.9999f));
            Assert.That(low.WorkMinutes, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(high.WorkMinutes, Is.EqualTo(90f).Within(0.01f));
            Assert.That(low.NoiseRadius, Is.EqualTo(12f).Within(1e-3f));
            Assert.That(high.NoiseRadius, Is.EqualTo(25f).Within(0.01f));
        }

        [Test]
        public void SalvagePrioritySitsBelowTheContainerLootProvider()
        {
            Assert.That(CraftingInteractionPriorities.PropSalvage, Is.LessThan(
                CraftingInteractionPriorities.ContainerLoot));
            Assert.That(PropSalvageRules.KindName, Is.EqualTo("prop_salvage"));
        }

        [Test]
        public void ContainerDestroyAddsNothingWhenUntouchedAndDropsContentsWhenLooted()
        {
            var untouched = BuildContainer("house:h:1");
            var drops = new List<ItemInstance>();
            var registry = new ContainerRegistry();
            registry.Register(Record("house:h:1", untouched));
            Assert.That(registry.Destroy("house:h:1", true, drops), Is.True);
            Assert.That(drops.Count, Is.EqualTo(0), "an untouched container generates/drops nothing");

            var touched = BuildContainer("house:h:2");
            Assert.That(touched.TryAdd("mat_cloth", 2, ItemQuality.Common), Is.True);
            registry.Register(Record("house:h:2", touched));
            drops.Clear();
            Assert.That(registry.Destroy("house:h:2", true, drops), Is.True);
            Assert.That(drops.Count, Is.EqualTo(1), "a looted container hands back its remaining contents");
            Assert.That(drops[0].DefId, Is.EqualTo("mat_cloth"));
            Assert.That(drops[0].Quantity, Is.EqualTo(2));
        }

        private static ItemContainer BuildContainer(string id)
        {
            var def = new ItemDef(
                "mat_cloth", "Cloth", ItemCategory.Material, new[] { "cloth" },
                0.1f, 0.1f, true, 50, 0, 0, 1, "", "", 0f, EquipSlotHint.None);
            var catalog = new ItemCatalog(new[] { def });
            return new ItemContainer(
                id, ItemOwner.None, new WeightCapacity(() => 100f),
                new ItemInstanceIdAllocator(), catalog);
        }

        private static ContainerRecord Record(string id, ItemContainer container)
        {
            return new ContainerRecord(
                id, ContainerKind.Crate, ItemOwner.None, new WorldPoint(0f, 0f, 0f),
                0, container, "", "", "", 0u);
        }
    }
}
