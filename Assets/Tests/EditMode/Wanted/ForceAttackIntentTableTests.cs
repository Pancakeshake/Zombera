// Behaviour and allocation tests for the fixed-capacity force-attack intent table.
using System;
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class ForceAttackIntentTableTests
    {
        [Test]
        public void Grant_ThenHas_ReturnsTrueForThatPairOnly()
        {
            var table = new ForceAttackIntentTable(4);

            table.Grant(attackerId: 7, targetId: 21, now: 0f, seconds: 10f);

            Assert.IsTrue(table.Has(attackerId: 7, targetId: 21, now: 0f));
            Assert.IsFalse(table.Has(attackerId: 7, targetId: 22, now: 0f));
            Assert.IsFalse(table.Has(attackerId: 8, targetId: 21, now: 0f));
        }

        [Test]
        public void Has_ExpiresExactlyAtExpiresAt()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 1, targetId: 2, now: 5f, seconds: 10f);

            Assert.IsTrue(table.Has(1, 2, 14.999f), "just before expiry must still hold");
            Assert.IsFalse(table.Has(1, 2, 15f), "now == expiresAt must expire");
            Assert.IsFalse(table.Has(1, 2, 15.001f));
            Assert.AreEqual(0, table.Count, "lazy expiry removes the entry");
        }

        [Test]
        public void Grant_NewTarget_ReplacesThePreviousIntent()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 3, targetId: 10, now: 0f, seconds: 10f);

            table.Grant(attackerId: 3, targetId: 11, now: 1f, seconds: 10f);

            Assert.AreEqual(1, table.Count, "one intent per attacker");
            Assert.IsFalse(table.Has(3, 10, 1f));
            Assert.IsTrue(table.Has(3, 11, 1f));
        }

        [Test]
        public void Grant_SameTarget_RefreshesExpiry()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 3, targetId: 10, now: 0f, seconds: 10f);
            table.Grant(attackerId: 3, targetId: 10, now: 8f, seconds: 10f);

            Assert.IsTrue(table.Has(3, 10, 17.999f));
            Assert.AreEqual(1, table.Count);
            Assert.IsFalse(table.Has(3, 10, 18f));
        }

        [Test]
        public void Refresh_WithoutGrant_DoesNotCreateAnIntent()
        {
            var table = new ForceAttackIntentTable(4);

            Assert.IsFalse(table.Refresh(attackerId: 7, targetId: 21, now: 0f, seconds: 10f),
                "a refresh must never grant");
            Assert.AreEqual(0, table.Count);
            Assert.IsFalse(table.Has(attackerId: 7, targetId: 21, now: 0f));
        }

        [Test]
        public void Refresh_ExistingGrant_ExtendsOnlyThatPair()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 7, targetId: 21, now: 0f, seconds: 10f);

            Assert.IsTrue(table.Refresh(attackerId: 7, targetId: 21, now: 8f, seconds: 10f));

            Assert.IsTrue(table.Has(7, 21, 17.999f), "the lease was extended from the refresh time");
            Assert.AreEqual(1, table.Count);
            Assert.IsFalse(table.Has(7, 21, 18f));
            Assert.IsFalse(table.Has(7, 22, 8f), "refresh did not add a second target");
        }

        [Test]
        public void Refresh_ForAnotherTarget_DoesNotRetargetOrGrant()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 7, targetId: 21, now: 0f, seconds: 10f);

            Assert.IsFalse(table.Refresh(attackerId: 7, targetId: 22, now: 1f, seconds: 100f));
            Assert.IsFalse(table.Refresh(attackerId: 8, targetId: 21, now: 1f, seconds: 100f));

            Assert.IsTrue(table.Has(7, 21, 9.999f), "the original lease is untouched");
            Assert.AreEqual(1, table.Count);
            Assert.IsFalse(table.Has(7, 21, 10f));
            Assert.IsFalse(table.Has(7, 22, 1f));
            Assert.IsFalse(table.Has(8, 21, 1f));
            Assert.AreEqual(0, table.Count);
        }

        [Test]
        public void Refresh_ExpiredGrant_DoesNotResurrect()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 7, targetId: 21, now: 0f, seconds: 10f);

            Assert.IsFalse(table.Refresh(7, 21, now: 10f, seconds: 10f), "expired leases cannot be renewed");
            Assert.AreEqual(0, table.Count);
            Assert.IsFalse(table.Has(7, 21, 10f));
        }

        [Test]
        public void Clear_RemovesOnlyThatAttacker()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 1, targetId: 10, now: 0f, seconds: 10f);
            table.Grant(attackerId: 2, targetId: 10, now: 0f, seconds: 10f);

            table.Clear(1);

            Assert.IsFalse(table.Has(1, 10, 0f));
            Assert.IsTrue(table.Has(2, 10, 0f));
            Assert.AreEqual(1, table.Count);
        }

        [Test]
        public void ClearTarget_RemovesEveryIntentPointingAtIt()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 1, targetId: 10, now: 0f, seconds: 10f);
            table.Grant(attackerId: 2, targetId: 10, now: 0f, seconds: 10f);
            table.Grant(attackerId: 3, targetId: 11, now: 0f, seconds: 10f);

            table.ClearTarget(10);

            Assert.AreEqual(1, table.Count);
            Assert.IsFalse(table.Has(1, 10, 0f));
            Assert.IsFalse(table.Has(2, 10, 0f));
            Assert.IsTrue(table.Has(3, 11, 0f));
        }

        [Test]
        public void ClearAll_RemovesEverything()
        {
            var table = new ForceAttackIntentTable(4);
            table.Grant(attackerId: 1, targetId: 10, now: 0f, seconds: 10f);
            table.Grant(attackerId: 2, targetId: 11, now: 0f, seconds: 10f);

            table.ClearAll();

            Assert.AreEqual(0, table.Count);
            Assert.IsFalse(table.Has(1, 10, 0f));
        }

        [Test]
        public void Grant_AtCapacity_EvictsTheSoonestExpiringIntent()
        {
            var table = new ForceAttackIntentTable(2);
            table.Grant(attackerId: 1, targetId: 10, now: 0f, seconds: 5f);
            table.Grant(attackerId: 2, targetId: 11, now: 0f, seconds: 20f);

            table.Grant(attackerId: 3, targetId: 12, now: 1f, seconds: 30f);

            Assert.AreEqual(2, table.Count);
            Assert.IsFalse(table.Has(1, 10, 1f), "soonest-expiring entry was evicted");
            Assert.IsTrue(table.Has(2, 11, 1f));
            Assert.IsTrue(table.Has(3, 12, 1f));
        }

        [Test]
        public void Grant_AtCapacity_ReusesExpiredSlotBeforeEvictingLiveIntent()
        {
            var table = new ForceAttackIntentTable(2);
            table.Grant(attackerId: 1, targetId: 10, now: 0f, seconds: 1f);
            table.Grant(attackerId: 2, targetId: 11, now: 0f, seconds: 100f);

            table.Grant(attackerId: 3, targetId: 12, now: 5f, seconds: 100f);

            Assert.AreEqual(2, table.Count);
            Assert.IsTrue(table.Has(2, 11, 5f), "live intent survives an expired-slot purge");
            Assert.IsTrue(table.Has(3, 12, 5f));
        }

        [Test]
        public void Capacity_DefaultIsThirtyTwo()
        {
            var table = new ForceAttackIntentTable();

            Assert.AreEqual(32, table.Capacity);
            Assert.AreEqual(ForceAttackIntentTable.DefaultCapacity, table.Capacity);
        }

        [Test]
        public void GrantAndHas_TenThousandCalls_DoNotAllocate()
        {
            var table = new ForceAttackIntentTable(32);

            // Warm the JIT and fill the table before measuring.
            for (int i = 0; i < 256; i++)
            {
                int attacker = i & 7;
                table.Grant(attacker, 500 + attacker, i, 10f);
                table.Has(attacker, 500 + attacker, i);
            }

            long before = GC.GetTotalMemory(forceFullCollection: true);
            for (int i = 0; i < 10000; i++)
            {
                int attacker = i & 7;
                table.Grant(attacker, 1000 + attacker, i, 10f);
                table.Has(attacker, 1000 + attacker, i);
            }
            long after = GC.GetTotalMemory(forceFullCollection: false);

            Assert.Less(after - before, 65536L,
                "Grant/Has allocated " + (after - before) + " bytes across 10,000 calls.");
        }
    }
}
