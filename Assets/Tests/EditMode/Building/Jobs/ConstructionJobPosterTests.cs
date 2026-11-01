// Job-content tests (PLAN §6.1): one post per (StructureId, typeId), and the exact work amount,
// column and required-item bag of each of the four typeIds. The poster callback stands in for
// JobBoard.Post, which is not part of the offline core project.
using NUnit.Framework;
using Zombera.Building;
using Zombera.Jobs;

namespace Zombera.Tests.Building
{
    public sealed class ConstructionJobPosterTests
    {
        private sealed class RecordingBoard
        {
            internal int Calls;
            internal long NextId = 1L;

            internal JobId Post(in JobSpec spec)
            {
                Calls++;
                return new JobId(NextId++);
            }
        }

        private static readonly Vec3 PieceCentre = new(10f, 0f, 20f);

        [Test]
        public void SecondPostForTheSameStructureAndTypeIsRefused()
        {
            var poster = new ConstructionJobPoster();
            var board = new RecordingBoard();
            var record = ConstructionJobTestData.Record(1L, "wall", 1, StructureState.Site, 0f);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Build, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(poster.TryPost(record, ConstructionJobType.Build, spec, board.Post, out var jobId), Is.True);
            Assert.That(jobId.Value, Is.EqualTo(1L));
            Assert.That(poster.IsPending(1L, ConstructionJobType.Build), Is.True);

            Assert.That(poster.TryPost(record, ConstructionJobType.Build, spec, board.Post, out var duplicate), Is.False);
            Assert.That(duplicate, Is.EqualTo(jobId));
            Assert.That(board.Calls, Is.EqualTo(1), "the board must never see a second post");

            Assert.That(poster.Release(1L, ConstructionJobType.Build), Is.True);
            Assert.That(poster.TryPost(record, ConstructionJobType.Build, spec, board.Post, out _), Is.True);
            Assert.That(board.Calls, Is.EqualTo(2));
        }

        [Test]
        public void PostingResetsTheRecordToTheNewJobsState()
        {
            var poster = new ConstructionJobPoster();
            var board = new RecordingBoard();
            var record = ConstructionJobTestData.Record(1L, "wall", 1, StructureState.Complete, 150f, 0.8f, true);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Repair, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(poster.TryPost(record, ConstructionJobType.Repair, spec, board.Post, out _), Is.True);

            Assert.That(record.Progress, Is.EqualTo(0f));
            Assert.That(record.Consumed, Is.False);
            Assert.That(record.ReservedMaterials.Length, Is.GreaterThan(0));
            Assert.That(record.State, Is.EqualTo(StructureState.Complete), "a repair never demotes the piece");
        }

        [Test]
        public void RebuildAfterLoadRefusesTheDuplicateAndKeepsSavedProgress()
        {
            var first = new ConstructionJobPoster();
            var board = new RecordingBoard();
            var record = ConstructionJobTestData.Record(1L, "wall", 1, StructureState.Building, 0f);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Build, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(first.TryPost(record, ConstructionJobType.Build, spec, board.Post, out var jobId), Is.True);

            // Ticks then a save: the record carries the live job's progress and consumed flag.
            record.Progress = 0.4f;
            record.Consumed = true;

            // A fresh process: only the board's restored jobs survive, the poster table is memory only.
            var afterLoad = new ConstructionJobPoster();
            afterLoad.Rebuild(new[] { new PostedConstructionJob(1L, ConstructionJobType.Build, jobId) });

            Assert.That(afterLoad.IsPending(1L, ConstructionJobType.Build), Is.True);
            Assert.That(
                afterLoad.TryPost(record, ConstructionJobType.Build, spec, board.Post, out var duplicate),
                Is.False);
            Assert.That(duplicate, Is.EqualTo(jobId));
            Assert.That(board.Calls, Is.EqualTo(1), "no second job is posted after a load");
            Assert.That(record.Progress, Is.EqualTo(0.4f), "the saved progress is untouched");
            Assert.That(record.Consumed, Is.True, "the consumed flag is untouched");
        }

        [Test]
        public void ResumedPost_KeepsSavedProgressAndConsumedFlag()
        {
            var poster = new ConstructionJobPoster();
            var board = new RecordingBoard();
            var record = ConstructionJobTestData.Record(
                1L, "wall", 1, StructureState.Building, 120f, 0.4f, true);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Build, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(poster.TryPostResumed(record, ConstructionJobType.Build, spec, board.Post, out var jobId),
                Is.True);
            Assert.That(board.Calls, Is.EqualTo(1));
            Assert.That(record.Progress, Is.EqualTo(0.4f), "a reload must not reset the work");
            Assert.That(record.Consumed, Is.True, "a consumed site must not be charged again");
            Assert.That(record.State, Is.EqualTo(StructureState.Building));

            Assert.That(poster.TryPostResumed(record, ConstructionJobType.Build, spec, board.Post, out var dup),
                Is.False);
            Assert.That(dup, Is.EqualTo(jobId));
            Assert.That(board.Calls, Is.EqualTo(1), "an existing job is never posted twice");
        }

        [Test]
        public void RebuildReplacesTheTableWithTheBoardsLiveJobs()
        {
            var poster = new ConstructionJobPoster();
            var board = new RecordingBoard();
            var record = ConstructionJobTestData.Record(1L, "wall", 1, StructureState.Site, 0f);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Build, record, BuildCatalog.Get("wall"), PieceCentre, 0f);
            Assert.That(poster.TryPost(record, ConstructionJobType.Build, spec, board.Post, out _), Is.True);

            poster.Rebuild(System.Array.Empty<PostedConstructionJob>());

            Assert.That(poster.IsPending(1L, ConstructionJobType.Build), Is.False, "a job the board lost is dropped");
            Assert.That(poster.PendingCount, Is.EqualTo(0));
        }

        [Test]
        public void OnlyBuildRegistersWorldServicesOnComplete()
        {
            Assert.That(ConstructionJobSpec.RegistersWorldServicesOnComplete(ConstructionJobType.Build), Is.True);
            Assert.That(ConstructionJobSpec.RegistersWorldServicesOnComplete(ConstructionJobType.Upgrade), Is.False);
            Assert.That(ConstructionJobSpec.RegistersWorldServicesOnComplete(ConstructionJobType.Deconstruct), Is.False);
            Assert.That(ConstructionJobSpec.RegistersWorldServicesOnComplete(ConstructionJobType.Repair), Is.False);
        }

        [Test]
        public void BuildSpecMatchesSection61()
        {
            var record = ConstructionJobTestData.Record(1L, "wall", 1, StructureState.Site, 0f);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Build, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(spec.TypeId, Is.EqualTo("build"));
            Assert.That(spec.ColumnId, Is.EqualTo(JobColumns.Construct));
            Assert.That(spec.WorkAmount, Is.EqualTo(30f).Within(1e-4f));
            Assert.That(spec.SkillKey, Is.EqualTo("engineering"));
            Assert.That(spec.OwnerKind, Is.EqualTo((byte)OwnerKind.Structure));
            Assert.That(spec.OwnerId, Is.EqualTo(1L));
            Assert.That(spec.MaxWorkers, Is.EqualTo(2));
            Assert.That(spec.RequiredItems.Length, Is.EqualTo(3));
            Assert.That(spec.RequiredItems[0], Is.EqualTo("mat_wood:4"));
            var centre = new JobVec2(PieceCentre.X, PieceCentre.Z);
            Assert.That(spec.Position.Distance(centre), Is.GreaterThan(0.6f), "the work point is on the outer ring");
        }

        [Test]
        public void UpgradeSpecMatchesSection61()
        {
            var record = ConstructionJobTestData.Record(2L, "wall", 1, StructureState.Complete, 300f);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Upgrade, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(spec.TypeId, Is.EqualTo("upgrade"));
            Assert.That(spec.ColumnId, Is.EqualTo(JobColumns.Construct));
            Assert.That(spec.WorkAmount, Is.EqualTo(36f).Within(1e-4f), "tier minutes delta");
            Assert.That(spec.MaxWorkers, Is.EqualTo(2));
            Assert.That(spec.RequiredItems[0], Is.EqualTo("mat_scrap_metal:4"), "full target-tier cost");
        }

        [Test]
        public void DeconstructSpecMatchesSection61()
        {
            var record = ConstructionJobTestData.Record(3L, "wall", 1, StructureState.Complete, 300f);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Deconstruct, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(spec.TypeId, Is.EqualTo("deconstruct"));
            Assert.That(spec.ColumnId, Is.EqualTo(JobColumns.Construct));
            Assert.That(spec.WorkAmount, Is.EqualTo(15f).Within(1e-4f));
            Assert.That(spec.MaxWorkers, Is.EqualTo(2));
            Assert.That(spec.RequiredItems.Length, Is.EqualTo(0), "deconstruct reserves nothing");
        }

        [Test]
        public void RepairSpecMatchesSection61()
        {
            var record = ConstructionJobTestData.Record(4L, "wall", 1, StructureState.Complete, 150f);
            var spec = ConstructionJobSpec.Create(
                ConstructionJobType.Repair, record, BuildCatalog.Get("wall"), PieceCentre, 0f);

            Assert.That(spec.TypeId, Is.EqualTo("repair"));
            Assert.That(spec.ColumnId, Is.EqualTo(JobColumns.Repair));
            Assert.That(spec.WorkAmount, Is.EqualTo(7.5f).Within(1e-4f));
            Assert.That(spec.MaxWorkers, Is.EqualTo(2));
            Assert.That(spec.RequiredItems[0], Is.EqualTo("mat_wood:1"), "missing 0.5 x 50% of 4 logs, rounded up");
        }
    }
}
