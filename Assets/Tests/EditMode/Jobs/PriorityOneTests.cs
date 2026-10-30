// Priority 1 is never automatic, and only a player-set 1 preempts a busy worker - through RunScheduler.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class PriorityOneTests
    {
        [Test]
        public void DefaultsNeverWritePriorityOneEvenAtTopSkill()
        {
            var leader = new FakeWorker(1L, "you") { IsPlayerLeader = true }.WithAllSkills(100);
            var member = new FakeWorker(2L, "mara").WithAllSkills(100);
            var squad = JobsTestKit.Roster(leader, member);
            var board = new JobBoard();

            var leaderProfile = board.Profiles.GetOrCreate(leader.WorkerId, leader.SaveKey);
            var memberProfile = board.Profiles.GetOrCreate(member.WorkerId, member.SaveKey);
            PriorityDefaults.Generate(leader, squad, leaderProfile);
            PriorityDefaults.Generate(member, squad, memberProfile);

            for (var column = 0; column < JobColumns.Count; column++)
            {
                Assert.AreEqual(0, leaderProfile.Priorities[column], "leader " + JobColumns.IdAt(column));
                Assert.AreNotEqual(1, memberProfile.Priorities[column], "member " + JobColumns.IdAt(column));
            }
        }

        [Test]
        public void PresetsNeverWritePriorityOne()
        {
            var member = new FakeWorker(2L, "mara").WithAllSkills(100);
            var squad = JobsTestKit.Roster(new FakeWorker(1L, "you") { IsPlayerLeader = true }, member);
            var presets = new[]
            {
                JobPreset.Builder, JobPreset.Scavenger, JobPreset.Guard,
                JobPreset.Medic, JobPreset.AllRounder, JobPreset.Suggested
            };

            for (var p = 0; p < presets.Length; p++)
            {
                var profile = new MemberJobProfile();
                PriorityDefaults.ApplyPreset(presets[p], member, squad, profile);
                for (var column = 0; column < JobColumns.Count; column++)
                {
                    Assert.AreNotEqual(1, profile.Priorities[column], presets[p] + " " + JobColumns.IdAt(column));
                }
            }
        }

        [Test]
        public void PostureStepsNeverMakeAPriorityOne()
        {
            var postures = new[] { ThreatPosture.Calm, ThreatPosture.Wary, ThreatPosture.Alert };
            for (var p = 0; p < postures.Length; p++)
            {
                for (var column = 0; column < JobColumns.Count; column++)
                {
                    for (var stored = 2; stored <= 4; stored++)
                    {
                        var effective = ThreatPostureModel.EffectivePriorityFor(
                            postures[p], JobColumns.IdAt(column), stored, false);
                        Assert.AreNotEqual(1, effective);
                        Assert.GreaterOrEqual(effective, 2);
                    }
                }
            }

            Assert.AreEqual(1, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Guard, 1, true));
            Assert.AreEqual(2, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Guard, 1, false));
        }

        [Test]
        public void PriorityBiasNeverMakesAPriorityOne()
        {
            for (var stored = 2; stored <= 4; stored++)
            {
                for (var bias = -10; bias <= 10; bias++)
                {
                    var value = JobBoard.ApplyPriorityBias(stored, bias);
                    Assert.AreNotEqual(1, value);
                    Assert.GreaterOrEqual(value, 2);
                    Assert.LessOrEqual(value, 4);
                }
            }

            Assert.AreEqual(1, JobBoard.ApplyPriorityBias(1, -5));
        }

        [Test]
        public void MigrationKeepsALegacyOneOnlyWithThePlayerSetBit()
        {
            var names = new[] { "Looting", "Mining", "Building", "Guarding", "Cooking", "Crafting" };
            var migration = JobSaveMigration.MigrateLegacyProfile(
                new[] { 1, 0, 0, 0, 0, 0 }, names);
            Assert.AreEqual(1, migration.Priorities[JobColumns.ScavengeIndex]);
            Assert.IsTrue((migration.PlayerSetMask & (1 << JobColumns.ScavengeIndex)) != 0);
            Assert.IsTrue((migration.PlayerSetMask & (1 << JobColumns.HaulIndex)) == 0);

            var profile = new MemberJobProfile();
            migration.ApplyTo(profile);
            Assert.IsTrue(profile.IsPlayerSet(JobColumns.ScavengeIndex));
            Assert.AreEqual(1, profile.Effective(JobColumns.ScavengeIndex));

            // A restored 1 whose player bit was lost is not trusted and degrades to 2.
            var data = new JobBoardSaveData();
            var entry = new MemberProfileSaveEntry { saveKey = "legacy" };
            entry.priorities[JobColumns.HaulIndex] = 1;
            data.profiles.Add(entry);
            var restored = new JobBoard();
            restored.Restore(data);
            Assert.IsTrue(restored.Profiles.TryGetPending("legacy", out var restoredProfile));
            Assert.AreEqual(2, restoredProfile.Priorities[JobColumns.HaulIndex]);
            Assert.IsFalse(restoredProfile.IsPlayerSet(JobColumns.HaulIndex));
        }

        [Test]
        public void PlayerSetOnePreemptsABusyWorkerThroughRunScheduler()
        {
            var buildHandler = new FakeHandler();
            var haulHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", buildHandler);
            board.RegisterHandler("haul", haulHandler);
            var worker = new FakeWorker(1L, "a");
            var profile = JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var constructSpec = JobsTestKit.Spec("build", JobColumns.Construct);
            constructSpec.WorkAmount = 60f;
            var construct = board.Post(constructSpec);
            var roster = JobsTestKit.Roster(worker);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(30f, roster);
            Assert.AreEqual(0.5f, JobsTestKit.ProgressOf(board, construct), 0.0001f);

            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 1f, 0f));
            profile.SetByPlayer(JobColumns.HaulIndex, 1);
            board.NotifyProfileChanged(worker.WorkerId);

            var decisions = board.RunScheduler(roster, JobsTestKit.Context(), 2);

            Assert.AreEqual(1, decisions);
            Assert.AreEqual(haul, JobsTestKit.ClaimedJobId(board, worker));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, construct));
            Assert.AreEqual(0.5f, JobsTestKit.ProgressOf(board, construct), 0.0001f);
            Assert.AreEqual(1, buildHandler.Interrupted);
            Assert.AreEqual(InterruptReason.Preempted, buildHandler.LastReason);
        }

        [Test]
        public void PostedPriorityOneJobPreemptsABusyWorkerThroughRunScheduler()
        {
            var buildHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", buildHandler);
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 1);
            var roster = JobsTestKit.Roster(worker);

            var construct = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            Assert.AreEqual(construct, JobsTestKit.ClaimedJobId(board, worker));

            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 2f, 0f));
            board.RunScheduler(roster, JobsTestKit.Context(), 2);

            Assert.AreEqual(haul, JobsTestKit.ClaimedJobId(board, worker));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, construct));
            Assert.AreEqual(InterruptReason.Preempted, buildHandler.LastReason);
        }

        [Test]
        public void PlayerSetOnePreemptsABusyPriorityThreeWorker()
        {
            var haulHandler = new FakeHandler();
            var buildHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("haul", haulHandler);
            board.RegisterHandler("build", buildHandler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 3);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 1);
            var roster = JobsTestKit.Roster(worker);

            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            var build = board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 2f, 0f));

            board.RunScheduler(roster, JobsTestKit.Context(), 2);

            Assert.AreEqual(build, JobsTestKit.ClaimedJobId(board, worker));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, haul));
            Assert.AreEqual(1, haulHandler.Interrupted);
            Assert.AreEqual(InterruptReason.Preempted, haulHandler.LastReason);
        }

        [Test]
        public void FreedPriorityOneSlotWakesABusyPreemptionCandidate()
        {
            var buildHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            board.RegisterHandler("build", buildHandler);
            var busy = new FakeWorker(1L, "a");
            var holder = new FakeWorker(2L, "b");
            JobsTestKit.PlayerPriority(board, busy, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, busy, JobColumns.HaulIndex, 1);
            JobsTestKit.PlayerPriority(board, holder, JobColumns.HaulIndex, 2);
            var roster = JobsTestKit.Roster(busy, holder);

            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 2f, 0f));
            Assert.IsTrue(board.TryClaimNext(holder, JobsTestKit.Context(), out _));
            var construct = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(busy, JobsTestKit.Context(), out _));
            Assert.AreEqual(construct, JobsTestKit.ClaimedJobId(board, busy));

            Assert.IsTrue(board.Release(holder.WorkerId, InterruptReason.Ordered));
            board.RunScheduler(roster, JobsTestKit.Context(), 2);

            Assert.AreEqual(haul, JobsTestKit.ClaimedJobId(board, busy));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, construct));
            Assert.AreEqual(InterruptReason.Preempted, buildHandler.LastReason);
        }

        [Test]
        public void PriorityTwoNeverPreemptsAPriorityThreeWorker()
        {
            var haulHandler = new FakeHandler();
            var buildHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("haul", haulHandler);
            board.RegisterHandler("build", buildHandler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 3);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var roster = JobsTestKit.Roster(worker);

            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            var build = board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 2f, 0f));

            board.RunScheduler(roster, JobsTestKit.Context(), 2);

            Assert.AreEqual(haul, JobsTestKit.ClaimedJobId(board, worker));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, build));
            Assert.AreEqual(0, haulHandler.Interrupted);
            Assert.AreEqual(0, buildHandler.Interrupted);
        }

        [Test]
        public void PlayerSetOneIsHonouredWhenTheWorkerIsFree()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 1);

            board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 1f, 0f));
            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 200f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(haul, claim.Id);
        }
    }
}
