// L2 queue: one commit per tile per Pump, <=4096 samples, sync cadence, zero Pump allocation.
using System;
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class TerrainEditQueueTests
    {
        [Test]
        public void FiftyCommitsOnOneTile_ApplyExactlyOnePerPump()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var queue = new TerrainEditQueue(world);
            var heights = new float[4];
            for (int i = 0; i < 50; i++)
            {
                queue.Enqueue(MakeCommit(0, 0, 2, 2, heights, i));
            }

            for (int i = 0; i < 50; i++)
            {
                queue.Pump(i * 0.01);
                Assert.AreEqual(1, queue.LastPumpCommits, "pump " + i);
                Assert.AreEqual(49 - i, queue.PendingCount, "pending after " + i);
            }

            Assert.AreEqual(50, surface.WriteCount);
            Assert.LessOrEqual(surface.SyncCount, 2);
            queue.Flush();
            Assert.AreEqual(0, queue.PendingCount);
            Assert.AreEqual(0, queue.ActiveDirtyCount);
            Assert.LessOrEqual(surface.SyncCount, 2);
        }

        [Test]
        public void SixTilesWithBigCommits_NeverExceed4096SamplesPerPump()
        {
            var world = new FakeTerrainWorld();
            for (int t = 0; t < 6; t++)
            {
                world.Add(t, 0, 10f);
            }

            var queue = new TerrainEditQueue(world);
            var heights = new float[1000];
            for (int t = 0; t < 6; t++)
            {
                for (int copy = 0; copy < 2; copy++)
                {
                    queue.Enqueue(MakeCommit(t, 0, 40, 25, heights, t * 10 + copy));
                }
            }

            int pumps = 0;
            while (queue.PendingCount > 0 && pumps++ < 100)
            {
                queue.Pump(pumps * 0.01);
                Assert.LessOrEqual(queue.LastPumpSamples, TerrainEditQueue.MaxSamplesPerPump);
            }

            Assert.AreEqual(0, queue.PendingCount);
            for (int t = 0; t < 6; t++)
            {
                Assert.AreEqual(2, world.Get(t, 0).WriteCount, "tile " + t);
            }
        }

        [Test]
        public void SyncsAtMostOncePerHalfSecond_AndFlushSyncsTheRest()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var queue = new TerrainEditQueue(world);
            var heights = new float[4];
            for (int i = 0; i < 5; i++)
            {
                queue.Enqueue(MakeCommit(0, 0, 2, 2, heights, i));
            }

            queue.Pump(0.0);
            Assert.AreEqual(1, surface.SyncCount);
            for (int i = 0; i < 5; i++)
            {
                queue.Enqueue(MakeCommit(0, 0, 2, 2, heights, i));
            }

            queue.Pump(0.1);
            Assert.AreEqual(1, surface.SyncCount);
            queue.Pump(0.49);
            Assert.AreEqual(1, surface.SyncCount);
            queue.Pump(0.51);
            Assert.AreEqual(2, surface.SyncCount);
            for (int i = 0; i < 3; i++)
            {
                queue.Enqueue(MakeCommit(0, 0, 2, 2, heights, i));
            }

            queue.Pump(0.55);
            Assert.AreEqual(2, surface.SyncCount);
            queue.Flush();
            Assert.AreEqual(3, surface.SyncCount);
            Assert.AreEqual(0, queue.ActiveDirtyCount);
        }

        [Test]
        public void Pump_AllocatesNothingAfterWarmUp()
        {
#if UNITY_2021_1_OR_NEWER || NETCOREAPP3_0_OR_GREATER
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 0f);
            var queue = new TerrainEditQueue(world);
            var heights = new float[4];
            for (int i = 0; i < 200; i++)
            {
                queue.Enqueue(MakeCommit(0, 0, 2, 2, heights, i));
                queue.Pump(i * 0.01);
            }

            queue.Flush();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                queue.Pump(1000.0 + i * 0.001);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.AreEqual(0L, after - before);
#else
            Assert.Ignore("GC.GetAllocatedBytesForCurrentThread is unavailable on this runtime.");
#endif
        }

        private static TileCommit MakeCommit(int tileX, int tileZ, int width, int height, float[] heights,
                                             int seed)
        {
            var buffer = new float[width * height];
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = seed + i * 0.01f;
            }

            return new TileCommit
            {
                TileX = tileX,
                TileZ = tileZ,
                LocalX = seed % 17,
                LocalZ = seed % 19,
                Width = width,
                Height = height,
                PaintDirt = true,
                HeightsMetres = buffer,
            };
        }
    }
}
