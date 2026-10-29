// Guards the hot path promise: awareness updates must not allocate after warm-up.
using System;
using System.Threading;
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class AwarenessTableAllocationTests
    {
        [Test]
        public void TenThousandSightAndNoiseUpdatesAllocateNothing()
        {
            long allocated = -1;

            // Measure on a dedicated thread so no test-runner bookkeeping is charged to the loop.
            var worker = new Thread(() => allocated = MeasureBurstAllocations());
            worker.IsBackground = true;
            worker.Start();
            worker.Join();

            Assert.That(allocated, Is.EqualTo(0L));
        }

        private static long MeasureBurstAllocations()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(64, tuning);
            var position = new PVec2(1f, 2f);

            // Prime the per-thread counter: its very first call lazily allocates runtime state.
            GC.GetAllocatedBytesForCurrentThread();
            RunBurst(table, position);
            RunBurst(table, position);

            long before = GC.GetAllocatedBytesForCurrentThread();
            RunBurst(table, position);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        private static void RunBurst(AwarenessTable table, PVec2 position)
        {
            for (int i = 0; i < 10000; i++)
            {
                float visibility = (i & 1) == 0 ? 0.5f : 0f;
                table.ApplySight(1, 2, visibility, position, 0.1f);
                table.ApplyNoise(1, 2, 0.5f, 1f, position);
                table.ApplySight(3, 4, 0f, position, 0.1f);
                table.StateOf(1, 2);
                table.MaxValueForTarget(2);
                table.TryGetLastKnown(1, 2, out PVec2 known);
            }
        }
    }
}
