// Rule-6 defaults and presets. The fixture reproduces the PLAN section 14 six-member grid exactly.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class PriorityDefaultsTests
    {
        // Documented fixture (only the skills the grid depends on are listed; unlisted skills are 0):
        //   You   leader, all skills 100 (rule 6.7 writes Off anyway)
        //   Mara  engineering 40, landscaping 15, crafting 5,  cooking 5,  strength 12, scavenging 5, medical 5
        //   Tomas engineering 5,  landscaping 5,  crafting 5,  cooking 5,  strength 14, scavenging 25, medical 5
        //   Lena  engineering 5,  landscaping 5,  crafting 12, cooking 12, strength 5,  scavenging 5,  medical 30
        //   Jax   engineering 15, landscaping 12, crafting 5,  cooking 5,  strength 11, scavenging 12, medical 5
        //   Ruth  engineering 5,  landscaping 5,  crafting 30, cooking 30, strength 13, scavenging 5,  medical 5
        // Jax's Guard 1 is applied afterwards as a player click, never by the generator.
        [Test]
        public void Plan14SampleGridIsExact()
        {
            var squad = Fixture(out var profiles);

            PriorityDefaults.Generate(squad[0], squad, profiles[0]);
            PriorityDefaults.Generate(squad[1], squad, profiles[1]);
            PriorityDefaults.Generate(squad[2], squad, profiles[2]);
            PriorityDefaults.Generate(squad[3], squad, profiles[3]);
            PriorityDefaults.Generate(squad[4], squad, profiles[4]);
            PriorityDefaults.Generate(squad[5], squad, profiles[5]);
            profiles[4].SetByPlayer(JobColumns.GuardIndex, 1);

            AssertRow(profiles[0], new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            AssertRow(profiles[1], new byte[] { 3, 3, 0, 2, 2, 3, 4, 4, 3, 4, 4 });
            AssertRow(profiles[2], new byte[] { 3, 3, 0, 4, 4, 4, 4, 4, 3, 2, 4 });
            AssertRow(profiles[3], new byte[] { 3, 3, 2, 4, 4, 4, 3, 3, 4, 4, 4 });
            AssertRow(profiles[4], new byte[] { 1, 3, 0, 3, 3, 3, 4, 4, 3, 3, 4 });
            AssertRow(profiles[5], new byte[] { 3, 3, 0, 4, 4, 4, 2, 2, 3, 4, 4 });

            Assert.AreEqual(1, profiles[4].Priorities[JobColumns.GuardIndex]);
            Assert.IsTrue(profiles[4].IsPlayerSet(JobColumns.GuardIndex));
            Assert.AreEqual(profiles[4].Priorities[JobColumns.ConstructIndex],
                profiles[4].Priorities[JobColumns.RepairIndex], "Jax Construct and Repair share Engineering");
        }

        [Test]
        public void SimpleModeReadsAnyNonOffAsThreeAndRestoresNumbers()
        {
            var profile = new MemberJobProfile();
            profile.SetByPlayer(JobColumns.ConstructIndex, 1);
            profile.SetByPlayer(JobColumns.HaulIndex, 4);

            profile.Mode = PriorityMode.Simple;
            Assert.AreEqual(3, profile.Effective(JobColumns.ConstructIndex));
            Assert.AreEqual(3, profile.Effective(JobColumns.HaulIndex));
            Assert.AreEqual(0, profile.Effective(JobColumns.ScavengeIndex));
            Assert.AreEqual(1, profile.Priorities[JobColumns.ConstructIndex]);
            Assert.AreEqual(4, profile.Priorities[JobColumns.HaulIndex]);

            profile.Mode = PriorityMode.Numbers;
            Assert.AreEqual(1, profile.Effective(JobColumns.ConstructIndex));
            Assert.AreEqual(4, profile.Effective(JobColumns.HaulIndex));
            Assert.AreEqual(0, profile.Effective(JobColumns.ScavengeIndex));
        }

        private static List<IJobWorker> Fixture(out MemberJobProfile[] profiles)
        {
            var you = new FakeWorker(1L, "you") { IsPlayerLeader = true }.WithAllSkills(100);
            var mara = new FakeWorker(2L, "mara")
                .WithLevel("engineering", 40).WithLevel("landscaping", 15)
                .WithLevel("crafting", 5).WithLevel("cooking", 5).WithLevel("strength", 12)
                .WithLevel("scavenging", 5).WithLevel("medical", 5);
            var tomas = new FakeWorker(3L, "tomas")
                .WithLevel("engineering", 5).WithLevel("landscaping", 5)
                .WithLevel("crafting", 5).WithLevel("cooking", 5).WithLevel("strength", 14)
                .WithLevel("scavenging", 25).WithLevel("medical", 5);
            var lena = new FakeWorker(4L, "lena")
                .WithLevel("engineering", 5).WithLevel("landscaping", 5)
                .WithLevel("crafting", 12).WithLevel("cooking", 12).WithLevel("strength", 5)
                .WithLevel("scavenging", 5).WithLevel("medical", 30);
            var jax = new FakeWorker(5L, "jax")
                .WithLevel("engineering", 15).WithLevel("landscaping", 12)
                .WithLevel("crafting", 5).WithLevel("cooking", 5).WithLevel("strength", 11)
                .WithLevel("scavenging", 12).WithLevel("medical", 5);
            var ruth = new FakeWorker(6L, "ruth")
                .WithLevel("engineering", 5).WithLevel("landscaping", 5)
                .WithLevel("crafting", 30).WithLevel("cooking", 30).WithLevel("strength", 13)
                .WithLevel("scavenging", 5).WithLevel("medical", 5);

            var board = new JobBoard();
            profiles = new[]
            {
                board.Profiles.GetOrCreate(you.WorkerId, you.SaveKey),
                board.Profiles.GetOrCreate(mara.WorkerId, mara.SaveKey),
                board.Profiles.GetOrCreate(tomas.WorkerId, tomas.SaveKey),
                board.Profiles.GetOrCreate(lena.WorkerId, lena.SaveKey),
                board.Profiles.GetOrCreate(jax.WorkerId, jax.SaveKey),
                board.Profiles.GetOrCreate(ruth.WorkerId, ruth.SaveKey)
            };
            return JobsTestKit.Roster(you, mara, tomas, lena, jax, ruth);
        }

        private static void AssertRow(MemberJobProfile profile, byte[] expected)
        {
            for (var column = 0; column < JobColumns.Count; column++)
            {
                Assert.AreEqual(expected[column], profile.Priorities[column], JobColumns.IdAt(column));
            }
        }
    }
}
