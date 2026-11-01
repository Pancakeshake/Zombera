// Construction handler tests (PLAN §6.1-§6.3): exactly-once material consumption, a shortfall that
// leaves the job posted, interrupt/resume across a handler restart, both cancel refund bands, the
// deconstruct refund, the save round trip of progress + consumed, and the §6.1 work amounts.
using NUnit.Framework;
using Zombera.Building;
using Zombera.Jobs;

namespace Zombera.Tests.Building
{
    public sealed class ConstructionJobHandlerTests
    {
        private static FakeConstructionContext BuildContext(
            out StructureRecord record,
            out BuildJobHandler handler,
            out FakeWorker worker,
            out JobView job)
        {
            var context = new FakeConstructionContext();
            var wall = BuildCatalog.Get("wall");
            record = ConstructionJobTestData.Record(1L, "wall", 1, StructureState.Site, 0f);
            context.Add(record, wall);
            context.Pose = new Vec3(10f, 0f, 20f);
            handler = new BuildJobHandler(context, new ConstructionJobPoster());
            worker = new FakeWorker(11L, new JobVec2(12.1f, 20f));
            job = ConstructionJobTestData.Job(7L, 1L, ConstructionJobSpec.BuildTypeId, 30f, new JobVec2(12.1f, 20f));
            return context;
        }

        [Test]
        public void FirstTickTakesTheMaterialsExactlyOnce()
        {
            var context = BuildContext(out var record, out var handler, out var worker, out var job);
            var wall = BuildCatalog.Get("wall");

            Assert.That(handler.Tick(worker, job, 5f), Is.EqualTo(WorkResult.Continue));

            Assert.That(context.ConsumeCalls, Is.EqualTo(1), "one atomic take on the first tick");
            Assert.That(record.Consumed, Is.True);
            DataTestAssert.Costs(wall.CostAt(1), context.Consumed[0]);

            Assert.That(handler.Tick(worker, job, 5f), Is.EqualTo(WorkResult.Continue));
            Assert.That(context.ConsumeCalls, Is.EqualTo(1), "later ticks never charge again");
        }

        [Test]
        public void ShortfallFailsCanStartAndLeavesTheJobUnstarted()
        {
            var context = BuildContext(out var record, out var handler, out var worker, out var job);
            context.MaterialsAvailable = false;

            Assert.That(handler.CanStart(worker, job), Is.False);
            Assert.That(handler.Tick(worker, job, 5f), Is.EqualTo(WorkResult.Blocked));
            Assert.That(record.Progress, Is.EqualTo(0f));
            Assert.That(record.Consumed, Is.False);
            Assert.That(context.ConsumeCalls, Is.EqualTo(1));

            context.MaterialsAvailable = true;
            Assert.That(handler.CanStart(worker, job), Is.True);
            Assert.That(handler.Tick(worker, job, 5f), Is.EqualTo(WorkResult.Continue));
            Assert.That(record.Progress, Is.EqualTo(5f / 30f).Within(1e-5f));
        }

        [Test]
        public void InterruptKeepsProgressAndMaterialsAndResumeDoesNotChargeTwice()
        {
            var context = BuildContext(out var record, out var handler, out var worker, out var job);

            Assert.That(handler.Tick(worker, job, 12f), Is.EqualTo(WorkResult.Continue));
            handler.OnInterrupted(worker, job, InterruptReason.Encounter);

            Assert.That(record.Progress, Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(record.Consumed, Is.True);
            Assert.That(context.ConsumeCalls, Is.EqualTo(1));

            // A new handler instance sees only the record, which is exactly a domain reload.
            var resumed = new BuildJobHandler(context, new ConstructionJobPoster());
            Assert.That(resumed.Tick(worker, job, 3f), Is.EqualTo(WorkResult.Continue));

            Assert.That(record.Progress, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(context.ConsumeCalls, Is.EqualTo(1), "resume never charges the cost again");
        }

        [Test]
        public void ForgetActive_DropsTheStaleEntry_SoTheNextTickResumesFromTheRecord()
        {
            var context = BuildContext(out var record, out var handler, out var worker, out var job);

            Assert.That(handler.Tick(worker, job, 9f), Is.EqualTo(WorkResult.Continue));
            Assert.That(record.Progress, Is.EqualTo(0.3f).Within(1e-5f));

            handler.ForgetActive(job.Id);

            // A released hold re-posts under a new id; the record is the only surviving state.
            record.Progress = 0.5f;
            Assert.That(handler.Tick(worker, job, 3f), Is.EqualTo(WorkResult.Continue));

            Assert.That(record.Progress, Is.EqualTo(0.6f).Within(1e-5f),
                "the tick resolved a fresh site from the record, not the stale in-memory entry");
            Assert.That(context.ConsumeCalls, Is.EqualTo(1), "resume never charges again");
        }

        [Test]
        public void CancelBelowTenPercentRefundsTheFullTake()
        {
            var context = BuildContext(out var record, out var handler, out var worker, out var job);
            var wall = BuildCatalog.Get("wall");

            handler.Tick(worker, job, 2.9f);
            Assert.That(record.Progress, Is.LessThan(0.10f));

            var refund = handler.Cancel(job.Id.Value, job.OwnerId, worker.WorkerId);

            DataTestAssert.Costs(wall.CostAt(1), refund);
            Assert.That(context.RefundCalls, Is.EqualTo(1));
            Assert.That(record.Progress, Is.EqualTo(0f));
            Assert.That(record.Consumed, Is.False);
        }

        [Test]
        public void CancelAtOrAboveTenPercentRefundsHalfRoundedDown()
        {
            var context = BuildContext(out var record, out var handler, out var worker, out var job);

            handler.Tick(worker, job, 15f);
            Assert.That(record.Progress, Is.EqualTo(0.5f).Within(1e-5f));

            var refund = handler.Cancel(job.Id.Value, job.OwnerId, worker.WorkerId);

            DataTestAssert.Costs(
                new[]
                {
                    new ItemCost(BuildItemIds.Log, 2),
                    new ItemCost(BuildItemIds.WoodPlank, 3),
                    new ItemCost(BuildItemIds.Nails, 3)
                },
                refund);
        }

        [Test]
        public void CancelBeforeTheFirstTickRefundsNothing()
        {
            var context = BuildContext(out _, out var handler, out var worker, out var job);

            var refund = handler.Cancel(job.Id.Value, job.OwnerId, worker.WorkerId);

            Assert.That(refund.Length, Is.EqualTo(0));
            Assert.That(context.RefundCalls, Is.EqualTo(0));
        }

        [Test]
        public void TakeAndRefundUseTheWorkerTickingNow()
        {
            var context = BuildContext(out var record, out var handler, out var first, out var job);
            var second = new FakeWorker(22L, new JobVec2(12.1f, 20f));

            // The first worker has nothing in their bag and is turned away by the take.
            context.WorkersWithoutMaterials.Add(first.WorkerId);
            Assert.That(handler.Tick(first, job, 5f), Is.EqualTo(WorkResult.Blocked));
            Assert.That(record.Consumed, Is.False);

            // A second worker takes the job over: their bag must be the one charged.
            Assert.That(handler.Tick(second, job, 5f), Is.EqualTo(WorkResult.Continue));
            Assert.That(context.ConsumeWorkerIds.Count, Is.EqualTo(2));
            Assert.That(context.ConsumeWorkerIds[1], Is.EqualTo(second.WorkerId));
            Assert.That(record.Consumed, Is.True);

            var refund = handler.Cancel(job.Id.Value, job.OwnerId, second.WorkerId);

            Assert.That(refund.Length, Is.GreaterThan(0));
            Assert.That(context.RefundWorkerIds[0], Is.EqualTo(second.WorkerId));
        }

        [Test]
        public void DeconstructCompletionRefundsHalfOfTheCurrentTier()
        {
            var context = new FakeConstructionContext();
            var wall = BuildCatalog.Get("wall");
            var record = ConstructionJobTestData.Record(2L, "wall", 2, StructureState.Complete, 660f);
            context.Add(record, wall);
            context.Pose = new Vec3(10f, 0f, 20f);

            var handler = new DeconstructJobHandler(context, new ConstructionJobPoster());
            var worker = new FakeWorker(11L, new JobVec2(12.1f, 20f));
            var job = ConstructionJobTestData.Job(
                9L, 2L, ConstructionJobSpec.DeconstructTypeId, 33f, new JobVec2(12.1f, 20f));

            Assert.That(handler.Tick(worker, job, 33f), Is.EqualTo(WorkResult.Done));

            Assert.That(context.Refunds.Count, Is.EqualTo(1));
            DataTestAssert.Costs(
                new[]
                {
                    new ItemCost(BuildItemIds.ScrapMetal, 2),
                    new ItemCost(BuildItemIds.WoodPlank, 2),
                    new ItemCost(BuildItemIds.Nails, 2)
                },
                context.Refunds[0]);
            Assert.That(context.Completed.Count, Is.EqualTo(1));
            Assert.That(context.Completed[0], Is.EqualTo(ConstructionJobType.Deconstruct));
            Assert.That(record.State, Is.EqualTo(StructureState.Broken));
        }

        [Test]
        public void UpgradeCompletionKeepsTheHpFractionAndRaisesTheTier()
        {
            var context = new FakeConstructionContext();
            var wall = BuildCatalog.Get("wall");
            var record = ConstructionJobTestData.Record(3L, "wall", 1, StructureState.Complete, 150f);
            context.Add(record, wall);
            context.Pose = new Vec3(10f, 0f, 20f);

            var handler = new UpgradeJobHandler(context, new ConstructionJobPoster());
            var worker = new FakeWorker(11L, new JobVec2(12.1f, 20f));
            var job = ConstructionJobTestData.Job(
                10L, 3L, ConstructionJobSpec.UpgradeTypeId, 36f, new JobVec2(12.1f, 20f));

            Assert.That(handler.Tick(worker, job, 36f), Is.EqualTo(WorkResult.Done));

            Assert.That(record.Tier, Is.EqualTo(2));
            Assert.That(record.Hp, Is.EqualTo(0.5f * 660f).Within(1e-3f));
            Assert.That(record.State, Is.EqualTo(StructureState.Complete));
        }

        [Test]
        public void RepairCompletionRestoresFullHpAndBrokenRepairRestoresThirtyThreePercent()
        {
            var context = new FakeConstructionContext();
            var wall = BuildCatalog.Get("wall");
            var record = ConstructionJobTestData.Record(4L, "wall", 1, StructureState.Complete, 150f);
            context.Add(record, wall);
            context.Pose = new Vec3(10f, 0f, 20f);

            var handler = new RepairJobHandler(context, new ConstructionJobPoster());
            var worker = new FakeWorker(11L, new JobVec2(12.1f, 20f));
            var job = ConstructionJobTestData.Job(
                11L, 4L, ConstructionJobSpec.RepairTypeId, 7.5f, new JobVec2(12.1f, 20f));

            Assert.That(handler.Tick(worker, job, 7.5f), Is.EqualTo(WorkResult.Done));
            Assert.That(record.Hp, Is.EqualTo(300f).Within(1e-3f));

            var broken = ConstructionJobTestData.Record(5L, "wall", 1, StructureState.Broken, 0f);
            context.Add(broken, wall);
            var brokenJob = ConstructionJobTestData.Job(
                12L, 5L, ConstructionJobSpec.RepairTypeId, 15f, new JobVec2(12.1f, 20f));

            Assert.That(handler.Tick(worker, brokenJob, 15f), Is.EqualTo(WorkResult.Done));
            Assert.That(broken.Hp, Is.EqualTo(99f).Within(1e-3f));
            Assert.That(broken.State, Is.EqualTo(StructureState.Complete));
        }

        [Test]
        public void RestoredRecordResumesWithoutConsumingAgain()
        {
            var store = new StructureTileStore();
            var tile = store.GetOrAdd(0, 0, 1234);
            tile.Structures.Add(new StructureRecord(
                new StructureId(42L),
                "wall",
                1,
                new Vec3(10f, 0f, 20f),
                0f,
                0f,
                StructureState.Building,
                0.4f,
                true,
                System.Array.Empty<ItemCost>(),
                null,
                null,
                null,
                false));

            var restored = StructureTileStore.Deserialize(store.Serialize());
            Assert.That(restored.TryGet(0, 0, out var restoredTile), Is.True);
            var record = restoredTile.Structures[0];

            Assert.That(record.Progress, Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(record.Consumed, Is.True);
            Assert.That(record.State, Is.EqualTo(StructureState.Building));

            var context = new FakeConstructionContext();
            context.Add(record, BuildCatalog.Get("wall"));
            var handler = new BuildJobHandler(context, new ConstructionJobPoster());
            var worker = new FakeWorker(11L, new JobVec2(12.1f, 20f));
            var job = ConstructionJobTestData.Job(20L, 42L, ConstructionJobSpec.BuildTypeId, 30f, new JobVec2(12.1f, 20f));

            Assert.That(handler.CanStart(worker, job), Is.True);
            Assert.That(handler.Tick(worker, job, 3f), Is.EqualTo(WorkResult.Continue));

            Assert.That(record.Progress, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(context.ConsumeCalls, Is.EqualTo(0), "a consumed record is never charged again");
        }
    }
}
