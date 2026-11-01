// Farm is the eleventh Jobs column; old ten-number rows keep their values and get Farm's default.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class FarmColumnTests
    {
        private static readonly string[] _ids =
        {
            "guard", "patrol", "medic", "construct", "repair",
            "landscape", "craft", "cook", "haul", "scavenge"
        };

        [Test]
        public void FarmIsTheEleventhColumnAndRoundTripsById()
        {
            Assert.AreEqual(11, JobColumns.Count);
            Assert.AreEqual(10, JobColumns.FarmIndex);
            Assert.AreEqual("farm", JobColumns.IdAt(JobColumns.FarmIndex));
            Assert.AreEqual(JobColumns.FarmIndex, JobColumns.IndexOf(JobColumns.Farm));
            Assert.AreEqual("farming", JobColumns.SkillKeyAt(JobColumns.FarmIndex));
            Assert.AreEqual("farming", JobColumns.SkillKeyOf(JobColumns.Farm));
        }

        [Test]
        public void ExistingColumnsKeepTheirIndices()
        {
            for (var column = 0; column < _ids.Length; column++)
            {
                Assert.AreEqual(_ids[column], JobColumns.IdAt(column), "id at " + column);
                Assert.AreEqual(column, JobColumns.IndexOf(_ids[column]), "index of " + _ids[column]);
            }
        }

        [Test]
        public void CookUsesCooking()
        {
            Assert.AreEqual("cooking", JobColumns.SkillKeyAt(JobColumns.CookIndex));
            Assert.AreEqual("cooking", JobColumns.SkillKeyOf(JobColumns.Cook));
            Assert.AreEqual(JobColumns.Cook, JobColumns.ColumnOfType("cook"));
        }

        [Test]
        public void NewTypeIdsMapToTheirColumns()
        {
            Assert.AreEqual(JobColumns.Farm, JobColumns.ColumnOfType("plant"));
            Assert.AreEqual(JobColumns.Farm, JobColumns.ColumnOfType("water"));
            Assert.AreEqual(JobColumns.Farm, JobColumns.ColumnOfType("harvest"));
            Assert.AreEqual(JobColumns.Cook, JobColumns.ColumnOfType("butcher"));
            Assert.AreEqual(JobColumns.Haul, JobColumns.ColumnOfType("fetch_water"));

            // The pre-existing mappings stay put.
            Assert.AreEqual(JobColumns.Construct, JobColumns.ColumnOfType("build"));
            Assert.AreEqual(JobColumns.Craft, JobColumns.ColumnOfType("craft"));
            Assert.AreEqual(JobColumns.Scavenge, JobColumns.ColumnOfType("search"));
        }

        [Test]
        public void OldSaveDefaultMatchesAGeneratedNoSkillRow()
        {
            var worker = new FakeWorker(1L, "fresh");
            var profile = new MemberJobProfile();
            PriorityDefaults.Generate(worker, JobsTestKit.Roster(worker), profile);

            for (var column = 0; column < JobColumns.Count; column++)
            {
                Assert.AreEqual(profile.Priorities[column], PriorityDefaults.DefaultForUnskilled(column),
                    "column " + column);
            }
        }

        [Test]
        public void TenNumberRowRestoresWithFarmDefaultAndIsNotPlayerSet()
        {
            var entry = new MemberProfileSaveEntry
            {
                saveKey = "ten",
                priorities = new[] { 3, 3, 0, 2, 2, 3, 4, 4, 3, 2 }
            };
            var data = new JobBoardSaveData();
            data.profiles.Add(entry);

            var profile = RestoreSingle(data, "ten");

            for (var column = 0; column < entry.priorities.Length; column++)
            {
                Assert.AreEqual(entry.priorities[column], profile.Priorities[column], "column " + column);
            }

            Assert.AreEqual(4, profile.Priorities[JobColumns.FarmIndex], "Farm's new-member default");
            Assert.IsFalse(profile.IsPlayerSet(JobColumns.FarmIndex));
        }

        [Test]
        public void NineNumberRowRestoresWithFarmDefaultAndIsNotPlayerSet()
        {
            var entry = new MemberProfileSaveEntry
            {
                saveKey = "nine",
                priorities = new[] { 3, 3, 0, 2, 2, 3, 4, 4, 3 }
            };
            var data = new JobBoardSaveData();
            data.profiles.Add(entry);

            var profile = RestoreSingle(data, "nine");

            for (var column = 0; column < entry.priorities.Length; column++)
            {
                Assert.AreEqual(entry.priorities[column], profile.Priorities[column], "column " + column);
            }

            Assert.AreEqual(4, profile.Priorities[JobColumns.FarmIndex], "Farm's new-member default");
            Assert.AreEqual(4, profile.Priorities[JobColumns.ScavengeIndex], "the other missing column too");
            Assert.IsFalse(profile.IsPlayerSet(JobColumns.FarmIndex));
        }

        [Test]
        public void FullElevenNumberRowRoundTrips()
        {
            var board = new JobBoard();
            var profile = board.Profiles.GetOrCreate(7L, "mara");
            var values = new byte[] { 3, 3, 0, 2, 2, 3, 4, 4, 3, 2, 3 };
            for (var column = 0; column < values.Length; column++)
            {
                profile.SetGenerated(column, values[column]);
            }

            profile.SetByPlayer(JobColumns.FarmIndex, 3);
            var restored = new JobBoard();
            restored.Restore(board.Capture());

            Assert.IsTrue(restored.Profiles.TryGetPending("mara", out var fromSave));
            for (var column = 0; column < values.Length; column++)
            {
                Assert.AreEqual(values[column], fromSave.Priorities[column], "column " + column);
            }

            Assert.IsTrue(fromSave.IsPlayerSet(JobColumns.FarmIndex));
        }

        [Test]
        public void PlayerSetMaskHandlesColumnTen()
        {
            var profile = new MemberJobProfile();
            profile.SetByPlayer(JobColumns.FarmIndex, 2);

            Assert.IsTrue(profile.IsPlayerSet(JobColumns.FarmIndex));
            Assert.AreEqual(1 << JobColumns.FarmIndex, profile.PlayerSetMask);

            profile.SetGenerated(JobColumns.FarmIndex, 4);
            Assert.IsFalse(profile.IsPlayerSet(JobColumns.FarmIndex));
        }

        private static MemberJobProfile RestoreSingle(JobBoardSaveData data, string saveKey)
        {
            var board = new JobBoard();
            board.Restore(data);
            Assert.IsTrue(board.Profiles.TryGetPending(saveKey, out var profile), "profile did not restore");
            return profile;
        }
    }
}
