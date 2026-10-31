// PLAN.md §13: held-input roundtrip and cancel refunds (100% below 10%, else 50% floored per line).
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class BillLedgerTests
    {
        private static List<TakenItem> Items()
        {
            return new List<TakenItem>
            {
                TakenItem.Create("wood", 5, 1),
                TakenItem.Create("scrap", 3, 2),
                TakenItem.Create("cloth", 1, 3)
            };
        }

        [Test]
        public void HoldThenTryGetHeldRoundtrips()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_1", Items());

            IReadOnlyList<TakenItem> held;
            Assert.That(ledger.TryGetHeld("bill_1", out held), Is.True);
            Assert.That(held.Count, Is.EqualTo(3));
            Assert.That(held[0].DefId, Is.EqualTo("wood"));
            Assert.That(held[0].Qty, Is.EqualTo(5));
            Assert.That(held[1].QualityTier, Is.EqualTo(2));
        }

        [Test]
        public void HasHeldAndLineCount()
        {
            var ledger = new BillLedger();
            Assert.That(ledger.HasHeld("bill_1"), Is.False);
            ledger.Hold("bill_1", Items());
            Assert.That(ledger.HasHeld("bill_1"), Is.True);
            Assert.That(ledger.HeldLineCount("bill_1"), Is.EqualTo(3));
        }

        [Test]
        public void ReleaseClearsWithoutRefund()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_1", Items());
            Assert.That(ledger.Release("bill_1"), Is.True);
            Assert.That(ledger.HasHeld("bill_1"), Is.False);
            Assert.That(ledger.Release("bill_1"), Is.False);
            Assert.That(ledger.Refund("bill_1", 0f).Count, Is.EqualTo(0));
        }

        [Test]
        public void RefundAtNinePointNinePercentIsFull()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_1", Items());
            var refund = ledger.Refund("bill_1", 0.099f);
            Assert.That(refund.Count, Is.EqualTo(3));
            Assert.That(refund[0].Qty, Is.EqualTo(5));
            Assert.That(refund[1].Qty, Is.EqualTo(3));
            Assert.That(refund[2].Qty, Is.EqualTo(1));
        }

        [Test]
        public void RefundAtTenPercentIsFiftyPercentFloored()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_1", Items());
            var refund = ledger.Refund("bill_1", 0.10f);
            Assert.That(refund.Count, Is.EqualTo(2));
            Assert.That(refund[0].Qty, Is.EqualTo(2));
            Assert.That(refund[1].Qty, Is.EqualTo(1));
        }

        [Test]
        public void RefundAtFiftyPercentIsFiftyPercentFloored()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_1", Items());
            var refund = ledger.Refund("bill_1", 0.5f);
            Assert.That(refund[0].Qty, Is.EqualTo(2));
            Assert.That(refund[1].Qty, Is.EqualTo(1));
        }

        [Test]
        public void RefundClearsTheHeldBlock()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_1", Items());
            ledger.Refund("bill_1", 0.5f);
            Assert.That(ledger.HasHeld("bill_1"), Is.False);
            IReadOnlyList<TakenItem> held;
            Assert.That(ledger.TryGetHeld("bill_1", out held), Is.False);
        }

        [Test]
        public void RefundOfUnknownBillIsEmpty()
        {
            var ledger = new BillLedger();
            Assert.That(ledger.Refund("missing", 0f).Count, Is.EqualTo(0));
        }

        [Test]
        public void SecondHoldReplacesTheFirst()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_1", Items());
            ledger.Hold("bill_1", new List<TakenItem> { TakenItem.Create("stone", 2, 0) });
            IReadOnlyList<TakenItem> held;
            ledger.TryGetHeld("bill_1", out held);
            Assert.That(held.Count, Is.EqualTo(1));
            Assert.That(held[0].DefId, Is.EqualTo("stone"));
        }

        [Test]
        public void SaveStateRoundtripsAndIsSorted()
        {
            var ledger = new BillLedger();
            ledger.Hold("bill_b", Items());
            ledger.Hold("bill_a", new List<TakenItem> { TakenItem.Create("stone", 2, 0) });

            var state = ledger.ToState();
            Assert.That(state.Count, Is.EqualTo(2));
            Assert.That(state[0].BillId, Is.EqualTo("bill_a"));

            var restored = new BillLedger();
            restored.LoadState(state);
            Assert.That(restored.HasHeld("bill_a"), Is.True);
            Assert.That(restored.HasHeld("bill_b"), Is.True);
            IReadOnlyList<TakenItem> held;
            restored.TryGetHeld("bill_b", out held);
            Assert.That(held[0].Qty, Is.EqualTo(5));
        }

        [Test]
        public void EmptyBillIdIsIgnored()
        {
            var ledger = new BillLedger();
            ledger.Hold("", Items());
            Assert.That(ledger.HasHeld(""), Is.False);
        }
    }
}
