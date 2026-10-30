// Proves the haul handler's reusable ItemTransaction: a warmed load+deliver leg pair allocates 0 bytes.
// The BeginTrip tick (reservation) is deliberately outside the measured window; that is one per trip.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class HaulTransferAllocationTests
    {
        private const int Legs = 128;
        private const int WarmUpLegs = 8;

        [Test]
        public void WarmHaulLegsAllocateNothing()
        {
            var catalog = HandlerFixtures.Catalog();
            var ids = new ItemInstanceIdAllocator();
            var resolver = new FakeHaulResolver().AddWeight(HandlerFixtures.Scrap, 1f);
            var handler = new HaulJobHandler(resolver);
            var worker = new FakeWorker(1L, "hauler");
            var destination = HandlerFixtures.Store(catalog, ids, "base", 1_000_000f);
            var bag = HandlerFixtures.Store(catalog, ids, "bag", 1_000_000f);
            resolver.AddStore("base", destination, 10f, 0f).AddWorker(1L, bag, 1f);

            var sources = new ItemContainer[Legs];
            var views = new JobView[Legs];
            for (var i = 0; i < Legs; i++)
            {
                sources[i] = HandlerFixtures.Store(
                    catalog, ids, "spoil", 1_000_000f, HandlerFixtures.Scrap, 1);
                views[i] = HandlerFixtures.HaulView(
                    HandlerFixtures.Scrap, 1, "spoil", "base", id: 1000L + i);
            }

            for (var i = 0; i < WarmUpLegs; i++)
            {
                RunWarmLeg(handler, resolver, worker, sources[i], views[i]);
            }

            var allocated = 0L;
            for (var i = WarmUpLegs; i < Legs; i++)
            {
                resolver.AddStore("spoil", sources[i], 0f, 0f);
                Assert.AreEqual(WorkResult.Retarget, handler.Tick(worker, views[i], 1f), "reserve (not measured)");

                var before = GC.GetAllocatedBytesForCurrentThread();
                var load = handler.Tick(worker, views[i], 1f);
                var deliver = handler.Tick(worker, views[i], 1f);
                allocated += GC.GetAllocatedBytesForCurrentThread() - before;

                Assert.AreEqual(WorkResult.Retarget, load, "load leg");
                Assert.AreEqual(WorkResult.Done, deliver, "deliver leg");
            }

            Assert.AreEqual(0L, allocated, "a warm haul leg allocated " + allocated + " bytes");
        }

        [Test]
        public void DataOnlyStoreCannotStart()
        {
            var catalog = HandlerFixtures.Catalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = HandlerFixtures.Store(catalog, ids, "bag", 100f);
            var resolver = new FakeHaulResolver()
                .AddWeight(HandlerFixtures.Scrap, 1f)
                .AddWorker(1L, bag, 10f)
                .AddStore("data-only", new DataOnlyStore(), 0f, 0f);
            var handler = new HaulJobHandler(resolver);
            var worker = new FakeWorker(1L, "hauler");
            var view = HandlerFixtures.HaulView(HandlerFixtures.Scrap, 1, "data-only", "base");

            Assert.IsFalse(
                handler.CanStart(worker, view),
                "the interface's default TryReserve returns false, so there is no unreserved stock");
        }

        private static void RunWarmLeg(
            HaulJobHandler handler,
            FakeHaulResolver resolver,
            FakeWorker worker,
            IItemStore source,
            in JobView view)
        {
            resolver.AddStore("spoil", source, 0f, 0f);
            Assert.AreEqual(WorkResult.Retarget, handler.Tick(worker, view, 1f));
            Assert.AreEqual(WorkResult.Retarget, handler.Tick(worker, view, 1f));
            Assert.AreEqual(WorkResult.Done, handler.Tick(worker, view, 1f));
        }

        // A data-only IItemStore keeps the interface default for TryReserve(defId, ...).
        private sealed class DataOnlyStore : IItemStore
        {
            public string StoreId => "data-only";
            public ItemOwner Owner => ItemOwner.Player;
            public int Version => 0;
            public long ReservationViewOwnerKey { get; set; }

            public int Count(string defId) => 0;
            public int Count(in ItemStackKey key) => 0;
            public int CountTag(string tag) => 0;
            public int CountStolen(string defId) => 0;

            public bool CanAdd(in ItemStackKey key, int qty) => false;
            public bool TryAdd(in ItemStackKey key, int qty) => false;
            public bool CanAdd(string defId, int quantity) => false;
            public bool CanAdd(ItemInstance instance, int quantity) => false;

            public bool TryAdd(ItemInstance instance, out ItemInstance stored)
            {
                stored = null;
                return false;
            }

            public bool TryAdd(
                string defId,
                int quantity,
                ItemQuality quality = ItemQuality.Common,
                long stolenFromOwnerKey = 0L) => false;

            public bool TryRemove(in ItemStackKey key, int qty, List<ItemInstance> takenOrNull) => false;
            public bool TryRemove(string defId, int quantity, List<ItemInstance> taken) => false;
            public bool TryRemoveTag(string tag, int quantity, List<ItemInstance> taken) => false;
            public bool TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken) => false;

            public bool TryReserve(
                in ItemStackKey key,
                long instanceId,
                int qty,
                long ownerKey,
                out long reservationId)
            {
                reservationId = 0L;
                return false;
            }

            public void Release(long reservationId)
            {
            }

            public int RemoveAll(List<ItemInstance> taken) => 0;
            public IReadOnlyList<ItemInstance> Contents => Array.Empty<ItemInstance>();
            public void CopyInstances(List<ItemInstance> buffer) { }
            public int CopyInstances(ItemInstance[] buffer, int offset) => 0;
        }
    }
}
