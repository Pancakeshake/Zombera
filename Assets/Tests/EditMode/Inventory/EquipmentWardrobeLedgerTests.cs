using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class EquipmentWardrobeLedgerTests
    {
        [Test]
        public void TryRelease_RestoresRecipeThatWasInSlot()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "Profile", "Armor");

            Assert.IsTrue(ledger.TryRelease("Chest", "Armor", out var restore));
            Assert.AreEqual("Profile", restore);
        }

        [Test]
        public void TryRelease_EmptySlot_RestoresEmpty()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "", "Armor");

            Assert.IsTrue(ledger.TryRelease("Chest", "Armor", out var restore));
            Assert.AreEqual(string.Empty, restore);
        }

        [Test]
        public void TryRelease_SecondWrite_KeepsOriginalUnderlying()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "Profile", "Armor");
            ledger.Record("Chest", "Armor", "Vest");

            Assert.IsTrue(ledger.TryRelease("Chest", "Vest", out var restore));
            Assert.AreEqual("Profile", restore);
        }

        [Test]
        public void TryRelease_WhenSomethingElseWroteSlot_ReturnsFalseTwice()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "Profile", "Armor");

            Assert.IsFalse(ledger.TryRelease("Chest", "Other", out var restore));
            Assert.AreEqual(string.Empty, restore);
            Assert.IsFalse(ledger.TryRelease("Chest", "Other", out _));
        }

        [Test]
        public void TryRelease_OldSaveWithWornItemAsProfileRecipe_RestoresEmpty()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "Armor", "Armor");

            Assert.IsTrue(ledger.TryRelease("Chest", "Armor", out var restore));
            Assert.AreEqual(string.Empty, restore);
        }

        [Test]
        public void TryReleaseAndGetUnderlying_UnrecordedSlot_ReturnFalse()
        {
            var ledger = new EquipmentWardrobeLedger();

            Assert.IsFalse(ledger.TryRelease("Chest", "Profile", out var restore));
            Assert.AreEqual(string.Empty, restore);
            Assert.IsFalse(ledger.TryGetUnderlying("Chest", "Profile", out var underlying));
            Assert.AreEqual(string.Empty, underlying);
        }

        [Test]
        public void TryGetUnderlying_MatchesOnlyCurrentWrite()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "Profile", "Armor");

            Assert.IsTrue(ledger.TryGetUnderlying("Chest", "Armor", out var underlying));
            Assert.AreEqual("Profile", underlying);
            Assert.IsFalse(ledger.TryGetUnderlying("Chest", "Other", out var other));
            Assert.AreEqual(string.Empty, other);
        }

        [Test]
        public void TryRelease_WriteAfterSomethingElseChangedSlot_UsesNewUnderlying()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "Profile", "Armor");
            ledger.Record("Chest", "NewProfile", "Vest");

            Assert.IsTrue(ledger.TryRelease("Chest", "Vest", out var restore));
            Assert.AreEqual("NewProfile", restore);
        }

        [Test]
        public void CopySlots_ListsClaimedSlotsAndClearsDestination()
        {
            var ledger = new EquipmentWardrobeLedger();
            ledger.Record("Chest", "Profile", "Armor");
            ledger.Record("Legs", "", "Pants");
            var destination = new List<string> { "Stale" };

            ledger.CopySlots(destination);

            CollectionAssert.AreEquivalent(new[] { "Chest", "Legs" }, destination);
        }
    }
}
