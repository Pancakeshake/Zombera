// The preset button's value: generator -> Suggested, a preset -> itself, a player edit -> Custom,
// and the saved LastPreset survives a round trip (an old save without one reads Suggested).
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.Tests.Jobs
{
    public sealed class PresetLabelTests
    {
        [Test]
        public void GeneratorSetsSuggested()
        {
            var squad = Squad(out var worker);
            var profile = new MemberJobProfile();

            PriorityDefaults.Generate(worker, squad, profile);

            Assert.AreEqual((byte)JobPreset.Suggested, profile.LastPreset);
        }

        [Test]
        public void ApplyPresetSetsThatPreset()
        {
            var squad = Squad(out var worker);
            var presets = new[]
            {
                JobPreset.Builder, JobPreset.Scavenger, JobPreset.Guard,
                JobPreset.Medic, JobPreset.AllRounder, JobPreset.Suggested
            };

            for (var i = 0; i < presets.Length; i++)
            {
                var profile = new MemberJobProfile();
                PriorityDefaults.ApplyPreset(presets[i], worker, squad, profile);
                Assert.AreEqual((byte)presets[i], profile.LastPreset, presets[i].ToString());
            }
        }

        [Test]
        public void PlayerCellEditSetsCustom()
        {
            var board = new JobBoard();
            var worker = new FakeWorker(2L, "mara");
            var profile = JobsTestKit.PlayerPriority(board, worker, JobColumns.GuardIndex, 1);

            Assert.AreEqual((byte)JobPreset.Custom, profile.LastPreset);
        }

        [Test]
        public void ColumnFillSetsEveryTouchedProfileCustom()
        {
            var board = new JobBoard();
            var first = new FakeWorker(2L, "mara");
            var second = new FakeWorker(3L, "tomas");
            JobsTestKit.Profile(board, first);
            JobsTestKit.Profile(board, second);

            board.SetPlayerPriority(first.WorkerId, JobColumns.HaulIndex, 4);
            board.SetPlayerPriority(second.WorkerId, JobColumns.HaulIndex, 4);

            Assert.AreEqual((byte)JobPreset.Custom, JobsTestKit.Profile(board, first).LastPreset);
            Assert.AreEqual((byte)JobPreset.Custom, JobsTestKit.Profile(board, second).LastPreset);
        }

        [Test]
        public void SaveRoundTripKeepsLastPreset()
        {
            var board = new JobBoard();
            var worker = new FakeWorker(2L, "mara");
            var profile = JobsTestKit.Profile(board, worker);
            PriorityDefaults.ApplyPreset(JobPreset.Medic, worker, JobsTestKit.Roster(worker), profile);

            var data = board.Capture();
            Assert.AreEqual(JobPreset.Medic, data.profiles[0].lastPreset);

            var restored = new JobBoard();
            restored.Restore(data);
            Assert.IsTrue(restored.Profiles.TryGetPending("mara", out var restoredProfile));
            Assert.AreEqual((byte)JobPreset.Medic, restoredProfile.LastPreset);
        }

        [Test]
        public void LegacySaveWithoutPresetReadsSuggested()
        {
            var data = new JobBoardSaveData();
            data.profiles.Add(new MemberProfileSaveEntry { saveKey = "legacy" });

            var restored = new JobBoard();
            restored.Restore(data);

            Assert.IsTrue(restored.Profiles.TryGetPending("legacy", out var profile));
            Assert.AreEqual((byte)JobPreset.Suggested, profile.LastPreset);
        }

        [Test]
        public void CycleSkipsCustomAndWrapsToBuilder()
        {
            Assert.AreEqual(JobPreset.Builder, JobPresetCycle.Next(JobPreset.Suggested));
            Assert.AreEqual(JobPreset.Scavenger, JobPresetCycle.Next(JobPreset.Builder));
            Assert.AreEqual(JobPreset.Suggested, JobPresetCycle.Next(JobPreset.AllRounder));
            Assert.AreEqual(JobPreset.Builder, JobPresetCycle.Next(JobPreset.Custom));
            Assert.AreEqual("PRESET: CUSTOM", JobPresetLabels.For(JobPreset.Custom));
            Assert.AreEqual("PRESET: SUGGESTED", JobPresetLabels.For((byte)JobPreset.Suggested));
        }

        private static System.Collections.Generic.List<IJobWorker> Squad(out FakeWorker member)
        {
            var leader = new FakeWorker(1L, "you") { IsPlayerLeader = true }.WithAllSkills(100);
            member = new FakeWorker(2L, "mara").WithAllSkills(20);
            return JobsTestKit.Roster(leader, member);
        }
    }
}
