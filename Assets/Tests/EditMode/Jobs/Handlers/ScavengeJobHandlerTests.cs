// Scavenge handler tests against Inventory's real ContainerSearch/ContainerRegistry: completion moves
// the loot into the bag, interrupt cancels the search, the board keeps one searcher per container, and
// the search timer finishes exactly when the board's Progress01 does for any skill level.
using System;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class ScavengeJobHandlerTests
    {
        private const string ContainerId = "house:h1:0";

        private ItemCatalog _catalog;
        private ItemInstanceIdAllocator _ids;
        private ContainerRegistry _registry;
        private TestScavengeSource _source;
        private ScavengeJobHandler _handler;
        private ItemContainer _container;
        private ItemContainer _bag;
        private FakeWorker _worker;

        [SetUp]
        public void SetUp()
        {
            _catalog = HandlerFixtures.Catalog();
            _ids = new ItemInstanceIdAllocator();
            _registry = new ContainerRegistry();
            _container = HandlerFixtures.Store(_catalog, _ids, ContainerId, 500f, HandlerFixtures.Bandage, 3);
            _registry.Register(new ContainerRecord(
                ContainerId,
                ContainerKind.Crate,
                ItemOwner.Player,
                new WorldPoint(0f, 0f, 0f),
                0,
                _container,
                string.Empty,
                string.Empty,
                string.Empty,
                1u));
            _bag = HandlerFixtures.Store(_catalog, _ids, "bag", 100f);
            _source = new TestScavengeSource(_registry, _catalog, _ids).AddBag(1L, _bag);
            _handler = new ScavengeJobHandler(_source);
            _worker = new FakeWorker(1L, "scavenger");
        }

        [Test]
        public void CompletedSearchMovesTheLootIntoTheWorkerBag()
        {
            var view = LootView();

            Assert.IsTrue(_handler.CanStart(_worker, view));
            Assert.AreEqual(WorkResult.Continue, _handler.Tick(_worker, view, 1f));
            Assert.AreEqual(0, _bag.Count(HandlerFixtures.Bandage), "nothing moves mid-search");

            Assert.AreEqual(WorkResult.Continue, _handler.Tick(_worker, view, 10f), "search finished this tick");
            Assert.AreEqual(3, _bag.Count(HandlerFixtures.Bandage));
            Assert.AreEqual(0, _container.Count(HandlerFixtures.Bandage));
            Assert.AreEqual(WorkResult.Done, _handler.Tick(_worker, view, 0.1f), "the next tick ends the job");
        }

        [Test]
        public void InterruptCancelsTheSearchAndLeavesTheContainerAlone()
        {
            var view = LootView();

            Assert.AreEqual(WorkResult.Continue, _handler.Tick(_worker, view, 1f));
            Assert.IsTrue(_source.Created[0].IsRunning);

            _handler.OnInterrupted(_worker, view, InterruptReason.Ordered);
            Assert.IsFalse(_source.Created[0].IsRunning);
            Assert.AreEqual(3, _container.Count(HandlerFixtures.Bandage));
            Assert.AreEqual(0, _bag.Count(HandlerFixtures.Bandage));
        }

        [Test]
        public void TwoWorkersCannotSearchOneContainer()
        {
            var second = new FakeWorker(2L, "second");
            _source.AddBag(2L, HandlerFixtures.Store(_catalog, _ids, "bag2", 100f));
            var board = new JobBoard();
            board.RegisterHandler(ScavengeJobArgs.LootTypeId, _handler);
            JobsTestKit.PlayerPriority(board, _worker, JobColumns.ScavengeIndex, 2);
            JobsTestKit.PlayerPriority(board, second, JobColumns.ScavengeIndex, 2);
            var spec = ScavengeJobArgs.CreateJob(
                ScavengeJobArgs.LootTypeId, ContainerId, JobVec2.Zero, 1.5f, 1L, 0);
            var id = board.Post(spec);

            Assert.IsTrue(board.TryClaimNext(_worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
            Assert.IsFalse(board.TryClaimNext(second, JobsTestKit.Context(), out _));
        }

        [TestCase(0)]
        [TestCase(20)]
        [TestCase(80)]
        public void SearchFinishesWhenBoardWorkReachesOne(int level)
        {
            var view = LootView();
            var dtWork = 0.5f * (1f + SkillProgressionCurve.Eased(level));
            var progress = 0f;
            var ticks = 0;
            var done = false;
            while (!done && ticks < 100)
            {
                var result = _handler.Tick(_worker, view, dtWork);
                ticks++;
                if (result == WorkResult.Done)
                {
                    done = true;
                    break;
                }

                progress = Math.Min(1f, progress + (dtWork / ScavengeJobArgs.DisplayWorkMinutes));
            }

            var searchTicks = (int)Math.Ceiling(ScavengeJobArgs.DisplayWorkMinutes / dtWork);
            Assert.IsTrue(done, "the job must finish");
            Assert.AreEqual(1f, progress, 1e-4f, "Progress01 is 1 when the search completes");
            Assert.AreEqual(searchTicks + 1, ticks, "one extra tick drains the completed claim");
        }

        [Test]
        public void SkilledWorkerFinishesInFewerTicksThanUnskilled()
        {
            Assert.Less(TicksFor(80), TicksFor(0), "skill speed must not be applied twice or ignored");
        }

        [Test]
        public void MultiplierStaysInRangeAndAlignsEveryDefaultKind()
        {
            var targetSeconds = ScavengeJobArgs.DisplayWorkMinutes * ScavengeJobHandler.RealSecondsPerGameMinute;
            var kinds = ContainerKindCatalog.CreateDefault().All;
            for (var i = 0; i < kinds.Count; i++)
            {
                var baseSeconds = kinds[i].BaseSearchSeconds;
                var multiplier = ScavengeJobHandler.DurationMultiplierFor(baseSeconds);
                Assert.That(multiplier, Is.InRange(0.1f, 10f));
                Assert.AreEqual(
                    targetSeconds,
                    baseSeconds * ContainerSearchTuning.ScavengingFactor(1) * multiplier,
                    1e-3f);
            }
        }

        private int TicksFor(int level)
        {
            var view = LootView();
            var dtWork = 0.5f * (1f + SkillProgressionCurve.Eased(level));
            for (var tick = 1; tick <= 100; tick++)
            {
                if (_handler.Tick(_worker, view, dtWork) == WorkResult.Done)
                {
                    return tick;
                }
            }

            return 100;
        }

        private JobView LootView()
        {
            var spec = ScavengeJobArgs.CreateJob(
                ScavengeJobArgs.LootTypeId, ContainerId, JobVec2.Zero, 1.5f, 1L, 0);
            return HandlerFixtures.View(spec);
        }
    }
}
