// World-level XP ledger: falloff per job visit (not per commit), 24 game-hour
// reset, bounded 256-entry LRU, zero allocation, save/restore.
using System;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class XpTests
    {
        [Test]
        public void OneJobFourLayersOnOneCell_AllPayFull()
        {
            var ledger = new LandscapeXpLedger();
            for (int layer = 0; layer < 4; layer++)
            {
                Assert.AreEqual(10f, ledger.Grant(7L, 100L, 10f, layer * 0.5f), 1e-5f,
                                "layer " + layer);
            }

            Assert.AreEqual(1, ledger.GetJobVisits(7L));
            Assert.AreEqual(100L, ledger.GetLastJobId(7L));
        }

        [Test]
        public void NewJobsOnOneCell_PaySixtyThirtyTenZero()
        {
            var ledger = new LandscapeXpLedger();
            Assert.AreEqual(10f, ledger.Grant(7L, 1L, 10f, 0f), 1e-5f);
            Assert.AreEqual(6f, ledger.Grant(7L, 2L, 10f, 1f), 1e-5f);
            Assert.AreEqual(3f, ledger.Grant(7L, 3L, 10f, 2f), 1e-5f);
            Assert.AreEqual(1f, ledger.Grant(7L, 4L, 10f, 3f), 1e-5f);
            Assert.AreEqual(0f, ledger.Grant(7L, 5L, 10f, 4f), 1e-5f);
            Assert.AreEqual(0f, ledger.Grant(7L, 6L, 10f, 5f), 1e-5f);
        }

        [Test]
        public void IdleReset_AtTwentyFourHoursPaysFull_AtTwentyThreePointNineDoesNot()
        {
            var reset = new LandscapeXpLedger();
            Assert.AreEqual(10f, reset.Grant(7L, 1L, 10f, 0f), 1e-5f);
            Assert.AreEqual(10f, reset.Grant(7L, 2L, 10f, 24f), 1e-5f);
            Assert.AreEqual(1, reset.GetJobVisits(7L));

            var early = new LandscapeXpLedger();
            Assert.AreEqual(10f, early.Grant(7L, 1L, 10f, 0f), 1e-5f);
            Assert.AreEqual(6f, early.Grant(7L, 2L, 10f, 23.9f), 1e-5f);
            Assert.AreEqual(2, early.GetJobVisits(7L));
        }

        [Test]
        public void TwoHundredFiftySevenCells_EvictTheOldest()
        {
            var ledger = new LandscapeXpLedger();
            for (int i = 0; i < LandscapeXpLedger.Capacity; i++)
            {
                ledger.Grant(i, 1L, 1f, i);
            }

            Assert.IsTrue(ledger.Contains(0L));
            ledger.Grant(256L, 1L, 1f, 256f);
            Assert.IsFalse(ledger.Contains(0L), "oldest cell must be evicted");
            Assert.IsTrue(ledger.Contains(1L));
            Assert.IsTrue(ledger.Contains(256L));
            Assert.AreEqual(1, ledger.GetJobVisits(256L));
            Assert.AreEqual(LandscapeXpLedger.Capacity, ledger.UsedCount);
        }

        [Test]
        public void ZeroVolume_PaysZeroAndDoesNotRecord()
        {
            var ledger = new LandscapeXpLedger();
            Assert.AreEqual(0f, ledger.Grant(3L, 1L, 0f, 0f));
            Assert.AreEqual(0, ledger.GetJobVisits(3L));
            Assert.IsFalse(ledger.Contains(3L));
        }

        [Test]
        public void Grant_AllocatesNoBytes()
        {
#if UNITY_2021_1_OR_NEWER || NETCOREAPP3_0_OR_GREATER
            var ledger = new LandscapeXpLedger();
            for (int i = 0; i < 300; i++)
            {
                ledger.Grant(i, i % 7 + 1L, 1f, i * 0.1f);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                ledger.Grant(i % 300, 1000L + i / 300, 1f, 1000f + i * 0.001f);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.AreEqual(0L, after - before);
#else
            Assert.Ignore("GC.GetAllocatedBytesForCurrentThread is unavailable on this runtime.");
#endif
        }

        [Test]
        public void LedgerSaveRestore_RoundTripsExactly()
        {
            var ledger = new LandscapeXpLedger();
            ledger.Grant(7L, 100L, 10f, 0f);
            ledger.Grant(8L, 100L, 5f, 1f);
            ledger.Grant(7L, 101L, 10f, 2f);
            LandscapeXpLedgerState state = ledger.Capture();
            var restored = new LandscapeXpLedger();
            restored.Restore(state);

            Assert.AreEqual(ledger.UsedCount, restored.UsedCount);
            Assert.AreEqual(2, restored.GetJobVisits(7L));
            Assert.AreEqual(101L, restored.GetLastJobId(7L));
            Assert.AreEqual(2f, restored.GetLastGameHour(7L), 1e-6f);
            Assert.AreEqual(1, restored.GetJobVisits(8L));
            Assert.AreEqual(1f, restored.GetLastGameHour(8L), 1e-6f);

            float expected = ledger.Grant(7L, 102L, 10f, 3f);
            float actual = restored.Grant(7L, 102L, 10f, 3f);
            Assert.AreEqual(3f, expected, 1e-5f);
            Assert.AreEqual(expected, actual, 1e-5f);
            Assert.AreEqual(3, restored.GetJobVisits(7L));
        }
    }
}
