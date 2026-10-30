// HaulDemand tests: shortfall arithmetic, one worker slot per 25 kg capped at 3, and one spec per
// missing required item.
using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.Tests.Jobs
{
    public sealed class HaulDemandTests
    {
        private ItemCatalog _catalog;
        private ItemInstanceIdAllocator _ids;

        [SetUp]
        public void SetUp()
        {
            _catalog = HandlerFixtures.Catalog();
            _ids = new ItemInstanceIdAllocator();
        }

        [Test]
        public void WorkersAreOnePerTwentyFiveKilogramsCappedAtThree()
        {
            Assert.AreEqual(1, HaulDemand.WorkersFor(10, 0.5f));
            Assert.AreEqual(2, HaulDemand.WorkersFor(30, 1f));
            Assert.AreEqual(3, HaulDemand.WorkersFor(80, 1f));
            Assert.AreEqual(3, HaulDemand.WorkersFor(1000, 5f));
            Assert.AreEqual(0, HaulDemand.WorkersFor(0, 1f));
        }

        [Test]
        public void ShortfallBecomesADestinationBoundHaulSpec()
        {
            var site = HandlerFixtures.Store(_catalog, _ids, "site", 500f, HandlerFixtures.Scrap, 40);
            var requirement = new HaulRequirement(HandlerFixtures.Scrap, 120, 1f);

            Assert.IsTrue(HaulDemand.TryBuild(
                in requirement, site, new JobVec2(5f, 7f), "spoil", "site", "Materials", 0, out var spec));

            Assert.AreEqual(HaulJobArgs.TypeId, spec.TypeId);
            Assert.AreEqual(JobColumns.Haul, spec.ColumnId);
            Assert.AreEqual("strength", spec.SkillKey);
            Assert.AreEqual((byte)JobOwnerKind.Board, spec.OwnerKind);
            Assert.AreEqual(3, spec.MaxWorkers, "80 kg short needs 4 slots, capped at 3");

            Assert.IsTrue(HaulJobArgs.TryRead(View(spec), out var args));
            Assert.AreEqual(HandlerFixtures.Scrap, args.DefId);
            Assert.AreEqual(80, args.Quantity);
            Assert.AreEqual("spoil", args.SourceKey);
            Assert.AreEqual("site", args.DestinationKey);
            Assert.AreEqual("Materials", args.FilterTag);
        }

        [Test]
        public void NoSpecWhenTheSiteAlreadyHasEnough()
        {
            var site = HandlerFixtures.Store(_catalog, _ids, "site", 500f, HandlerFixtures.Scrap, 40);
            var requirement = new HaulRequirement(HandlerFixtures.Scrap, 40, 1f);

            Assert.IsFalse(HaulDemand.TryBuild(
                in requirement, site, JobVec2.Zero, "spoil", "site", "Materials", 0, out _));
        }

        [Test]
        public void BuildAllWritesOneSpecPerShortItem()
        {
            var site = HandlerFixtures.Store(_catalog, _ids, "site", 500f, HandlerFixtures.Scrap, 4);
            HandlerFixtures.Add(site, HandlerFixtures.Bandage, 1);
            var requirements = new[]
            {
                new HaulRequirement(HandlerFixtures.Scrap, 10, 1f),
                new HaulRequirement(HandlerFixtures.Parts, 10, 2.5f),
                new HaulRequirement(HandlerFixtures.Bandage, 1, 0.1f)
            };
            var output = new JobSpec[4];

            var written = HaulDemand.BuildAll(
                requirements, site, JobVec2.Zero, "spoil", "site", "Materials", 0, output);

            Assert.AreEqual(2, written, "bandage is not short");
            Assert.AreEqual(HandlerFixtures.Scrap, output[0].RequiredItems[0]);
            Assert.AreEqual(HandlerFixtures.Parts, output[1].RequiredItems[0]);
            Assert.AreEqual(1, output[1].MaxWorkers, "10 parts at 2.5 kg is exactly one 25 kg slot");
        }

        private static JobView View(JobSpec spec)
        {
            return new JobView(
                new JobId(1L),
                JobState.Posted,
                0f,
                spec.Position,
                spec.Radius,
                spec.TypeId,
                spec.WorkAmount,
                (JobOwnerKind)spec.OwnerKind,
                spec.OwnerId,
                spec.StationId,
                spec.RequiredItems);
        }
    }
}
