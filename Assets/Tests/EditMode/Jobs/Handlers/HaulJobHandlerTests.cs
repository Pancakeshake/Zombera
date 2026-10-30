// Haul handler tests against Inventory's real ItemContainer/ItemTransactions: trips, reservations,
// carry caps, interrupts, cancellation, a full destination and the board's blocked transition.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.Tests.Jobs
{
    public sealed class HaulJobHandlerTests
    {
        private ItemCatalog _catalog;
        private ItemInstanceIdAllocator _ids;
        private FakeHaulResolver _resolver;
        private HaulJobHandler _handler;
        private FakeWorker _worker;

        [SetUp]
        public void SetUp()
        {
            _catalog = HandlerFixtures.Catalog();
            _ids = new ItemInstanceIdAllocator();
            _resolver = new FakeHaulResolver().AddWeight(HandlerFixtures.Scrap, 1f);
            _handler = new HaulJobHandler(_resolver);
            _worker = new FakeWorker(1L, "hauler");
        }

        [Test]
        public void OneTripReservesLoadsAndDeliversThenCompletes()
        {
            var source = Source(10);
            var destination = Destination(1000);
            var bag = Bag(100);
            _resolver.AddWorker(1L, bag, 10f);
            var view = HandlerFixtures.HaulView(HandlerFixtures.Scrap, 10, "spoil", "base");

            Assert.IsTrue(_handler.CanStart(_worker, view));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(0, bag.Count(HandlerFixtures.Scrap));

            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(10, bag.Count(HandlerFixtures.Scrap));
            Assert.AreEqual(0, source.Count(HandlerFixtures.Scrap));

            Assert.AreEqual(WorkResult.Done, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(10, destination.Count(HandlerFixtures.Scrap));
            Assert.AreEqual(0, bag.Count(HandlerFixtures.Scrap));
        }

        [Test]
        public void MultiTripRepeatsUntilTheJobQuantityIsDelivered()
        {
            var source = Source(10);
            var destination = Destination(1000);
            _resolver.AddWorker(1L, Bag(100), 4f);
            var view = HandlerFixtures.HaulView(HandlerFixtures.Scrap, 10, "spoil", "base");

            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(4, destination.Count(HandlerFixtures.Scrap), "first trip carries 4");

            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(8, destination.Count(HandlerFixtures.Scrap), "second trip carries 4");

            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(WorkResult.Done, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(10, destination.Count(HandlerFixtures.Scrap));
            Assert.AreEqual(0, source.Count(HandlerFixtures.Scrap));
        }

        [Test]
        public void CarryLimitCapsEachTrip()
        {
            var source = Source(6);
            var destination = Destination(1000);
            _resolver.AddWeight(HandlerFixtures.Scrap, 1.5f);
            _resolver.AddWorker(1L, Bag(100), 3f);
            var view = HandlerFixtures.HaulView(HandlerFixtures.Scrap, 6, "spoil", "base");

            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(2, destination.Count(HandlerFixtures.Scrap));

            _handler.Tick(_worker, view, 1f);
            _handler.Tick(_worker, view, 1f);
            Assert.AreEqual(4, destination.Count(HandlerFixtures.Scrap));

            _handler.Tick(_worker, view, 1f);
            Assert.AreEqual(WorkResult.Done, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(6, destination.Count(HandlerFixtures.Scrap));
        }

        [Test]
        public void ReservationSpansStacksAndTheLoadConsumesIt()
        {
            var source = Source(2);
            source.TryAdd(HandlerFixtures.Scrap, 1, ItemQuality.Common, 77L);
            var destination = Destination(1000);
            var bag = Bag(100);
            _resolver.AddWorker(1L, bag, 3f);
            var view = HandlerFixtures.HaulView(HandlerFixtures.Scrap, 3, "spoil", "base");

            Assert.IsTrue(_handler.CanStart(_worker, view));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f), "one id spans both stacks");
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(3, bag.Count(HandlerFixtures.Scrap));
            source.ReservationViewOwnerKey = 0L;
            Assert.AreEqual(0, source.Count(HandlerFixtures.Scrap), "the reserved units were consumed, not double-counted");

            Assert.AreEqual(WorkResult.Done, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(3, destination.Count(HandlerFixtures.Scrap));
        }

        [Test]
        public void ReservationBlocksTheSecondHaulerUntilInterruptReleasesIt()
        {
            var source = Source(5);
            Destination(1000);
            var second = new FakeWorker(2L, "other");
            _resolver.AddWorker(1L, Bag(100), 5f).AddWorker(2L, Bag(100), 5f);
            var view = HandlerFixtures.HaulView(HandlerFixtures.Scrap, 5, "spoil", "base");

            Assert.IsTrue(_handler.CanStart(_worker, view));
            Assert.AreEqual(WorkResult.Retarget, _handler.Tick(_worker, view, 1f));

            Assert.IsFalse(_handler.CanStart(second, view), "reserved stock must not be visible to the second hauler");
            Assert.AreEqual(WorkResult.Blocked, _handler.Tick(second, view, 1f));

            _handler.OnInterrupted(_worker, view, InterruptReason.Ordered);
            Assert.IsTrue(_handler.CanStart(second, view), "interrupt releases the reservation");
        }

        [Test]
        public void InterruptWhileCarryingDropsTheLoadIntoTheDestination()
        {
            Source(5);
            var destination = Destination(1000);
            var bag = Bag(100);
            _resolver.AddWorker(1L, bag, 5f);
            var view = HandlerFixtures.HaulView(HandlerFixtures.Scrap, 5, "spoil", "base");

            _handler.Tick(_worker, view, 1f);
            _handler.Tick(_worker, view, 1f);
            Assert.AreEqual(5, bag.Count(HandlerFixtures.Scrap));

            _handler.OnInterrupted(_worker, view, InterruptReason.Ordered);
            Assert.AreEqual(5, destination.Count(HandlerFixtures.Scrap));
            Assert.AreEqual(0, bag.Count(HandlerFixtures.Scrap));
        }

        [Test]
        public void FullDestinationBlocksAndTheBoardMarksTheJobBlocked()
        {
            Source(5);
            Destination(4);
            var bag = Bag(100);
            _resolver.AddWorker(1L, bag, 5f);
            var board = new JobBoard();
            board.RegisterHandler(HaulJobArgs.TypeId, _handler);
            var spec = HaulJobArgs.CreateJob(
                HandlerFixtures.Scrap, 5, JobVec2.Zero, 1.5f, "spoil", "base", string.Empty, 1, 0);
            var id = board.Post(spec);
            JobsTestKit.PlayerPriority(board, _worker, JobColumns.HaulIndex, 2);
            Assert.IsTrue(board.TryClaimNext(_worker, JobsTestKit.Context(), out _));
            _worker.IsAtWorkPoint = true;

            board.AdvanceWork(0.5f, JobsTestKit.Roster(_worker));
            board.AdvanceWork(0.5f, JobsTestKit.Roster(_worker));
            board.AdvanceWork(0.5f, JobsTestKit.Roster(_worker));
            Assert.AreEqual(5, bag.Count(HandlerFixtures.Scrap), "the load stays in the bag");

            board.AdvanceWork(121f, JobsTestKit.Roster(_worker));
            Assert.AreEqual(JobState.Blocked, JobsTestKit.StateOf(board, id));
        }

        [Test]
        public void CancelMidCarryDropsTheLoadAndEndsTheJob()
        {
            Source(5);
            var destination = Destination(1000);
            var bag = Bag(100);
            _resolver.AddWorker(1L, bag, 5f);
            var board = new JobBoard();
            board.RegisterHandler(HaulJobArgs.TypeId, _handler);
            var spec = HaulJobArgs.CreateJob(
                HandlerFixtures.Scrap, 5, JobVec2.Zero, 1.5f, "spoil", "base", string.Empty, 1, 0);
            var id = board.Post(spec);
            JobsTestKit.PlayerPriority(board, _worker, JobColumns.HaulIndex, 2);
            Assert.IsTrue(board.TryClaimNext(_worker, JobsTestKit.Context(), out _));
            _worker.IsAtWorkPoint = true;

            board.AdvanceWork(0.5f, JobsTestKit.Roster(_worker));
            board.AdvanceWork(0.5f, JobsTestKit.Roster(_worker));
            Assert.AreEqual(5, bag.Count(HandlerFixtures.Scrap));

            Assert.IsTrue(board.Cancel(id, "test"));
            Assert.IsFalse(board.TryGetJob(id, out _));
            Assert.AreEqual(5, destination.Count(HandlerFixtures.Scrap));
            Assert.AreEqual(0, bag.Count(HandlerFixtures.Scrap));
        }

        private ItemContainer Source(int quantity)
        {
            var store = HandlerFixtures.Store(_catalog, _ids, "spoil", 1000f, HandlerFixtures.Scrap, quantity);
            _resolver.AddStore("spoil", store, 0f, 0f);
            return store;
        }

        private ItemContainer Destination(float capacityKg)
        {
            var store = HandlerFixtures.Store(_catalog, _ids, "base", capacityKg);
            _resolver.AddStore("base", store, 10f, 0f);
            return store;
        }

        private ItemContainer Bag(float capacityKg)
        {
            return HandlerFixtures.Store(_catalog, _ids, "bag", capacityKg);
        }
    }
}
