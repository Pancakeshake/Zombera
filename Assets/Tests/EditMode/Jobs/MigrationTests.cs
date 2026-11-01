// Legacy save migration: the full 0..9 priority table, the six live columns, and unknown values.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class MigrationTests
    {
        [Test]
        public void FullLegacyPriorityTableIsExact()
        {
            Assert.AreEqual(JobPriority.Off, JobSaveMigration.MigrateLegacyPriority(0));
            Assert.AreEqual(JobPriority.P1, JobSaveMigration.MigrateLegacyPriority(1));
            Assert.AreEqual(JobPriority.P1, JobSaveMigration.MigrateLegacyPriority(2));
            Assert.AreEqual(JobPriority.P2, JobSaveMigration.MigrateLegacyPriority(3));
            Assert.AreEqual(JobPriority.P2, JobSaveMigration.MigrateLegacyPriority(4));
            Assert.AreEqual(JobPriority.P3, JobSaveMigration.MigrateLegacyPriority(5));
            Assert.AreEqual(JobPriority.P3, JobSaveMigration.MigrateLegacyPriority(6));
            Assert.AreEqual(JobPriority.P4, JobSaveMigration.MigrateLegacyPriority(7));
            Assert.AreEqual(JobPriority.P4, JobSaveMigration.MigrateLegacyPriority(8));
            Assert.AreEqual(JobPriority.P4, JobSaveMigration.MigrateLegacyPriority(9));
        }

        [Test]
        public void UnknownPriorityValuesBecomeOff()
        {
            Assert.AreEqual(JobPriority.Off, JobSaveMigration.MigrateLegacyPriority(-1));
            Assert.AreEqual(JobPriority.Off, JobSaveMigration.MigrateLegacyPriority(10));
            Assert.AreEqual(JobPriority.Off, JobSaveMigration.MigrateLegacyPriority(int.MinValue));
            Assert.AreEqual(JobPriority.Off, JobSaveMigration.MigrateLegacyPriority(int.MaxValue));
        }

        [Test]
        public void LegacySixColumnProfileMapsToTheGrid()
        {
            var names = new[] { "Looting", "Mining", "Building", "Guarding", "Cooking", "Crafting" };
            var values = new[] { 2, 4, 6, 8, 3, 5 };
            var migration = JobSaveMigration.MigrateLegacyProfile(values, names);

            Assert.AreEqual(JobPriority.P1, (JobPriority)migration.Priorities[JobColumns.ScavengeIndex]);
            Assert.AreEqual(JobPriority.P2, (JobPriority)migration.Priorities[JobColumns.LandscapeIndex]);
            Assert.AreEqual(JobPriority.P3, (JobPriority)migration.Priorities[JobColumns.ConstructIndex]);
            Assert.AreEqual(JobPriority.P4, (JobPriority)migration.Priorities[JobColumns.GuardIndex]);
            Assert.AreEqual(JobPriority.P2, (JobPriority)migration.Priorities[JobColumns.CookIndex]);
            Assert.AreEqual(JobPriority.P3, (JobPriority)migration.Priorities[JobColumns.CraftIndex]);
            Assert.AreEqual(0, migration.Priorities[JobColumns.MedicIndex]);
            Assert.AreEqual(0, migration.Priorities[JobColumns.HaulIndex]);
            Assert.AreEqual(4, migration.Priorities[JobColumns.FarmIndex],
                "the legacy scale predates Farm and gets its new-member default");
            Assert.IsTrue((migration.FilledMask & (1 << JobColumns.FarmIndex)) == 0,
                "Farm is defaulted, not supplied by the legacy save");

            var filled = new[] { JobColumns.ScavengeIndex, JobColumns.LandscapeIndex, JobColumns.ConstructIndex,
                JobColumns.GuardIndex, JobColumns.CookIndex, JobColumns.CraftIndex };
            for (var i = 0; i < filled.Length; i++)
            {
                Assert.IsTrue((migration.FilledMask & (1 << filled[i])) != 0, names[i]);
            }

            Assert.IsTrue((migration.FilledMask & (1 << JobColumns.MedicIndex)) == 0);
            Assert.IsTrue((migration.FilledMask & (1 << JobColumns.HaulIndex)) == 0);
            Assert.AreEqual(6, CountBits(migration.FilledMask));
        }

        [Test]
        public void UnknownColumnNamesAreSkippedAndUnknownValuesFillAsOff()
        {
            var unknownName = JobSaveMigration.MigrateLegacyProfile(
                new[] { 5, 7 }, new[] { "Fishing", "Building" });
            Assert.IsTrue((unknownName.FilledMask & (1 << JobColumns.ConstructIndex)) != 0);
            Assert.AreEqual(JobPriority.P4, (JobPriority)unknownName.Priorities[JobColumns.ConstructIndex]);
            Assert.AreEqual(1, CountBits(unknownName.FilledMask));

            var unknownValue = JobSaveMigration.MigrateLegacyProfile(
                new[] { 42, 0, 0, 0, 0, 0 },
                new[] { "Looting", "Mining", "Building", "Guarding", "Cooking", "Crafting" });
            Assert.AreEqual(JobPriority.Off, (JobPriority)unknownValue.Priorities[JobColumns.ScavengeIndex]);
            Assert.IsTrue((unknownValue.FilledMask & (1 << JobColumns.ScavengeIndex)) != 0);
        }

        [Test]
        public void ApplyToWritesOnlyFilledColumns()
        {
            var names = new[] { "Looting", "Building" };
            var migration = JobSaveMigration.MigrateLegacyProfile(new[] { 2, 3 }, names);
            var profile = new MemberJobProfile();
            profile.SetByPlayer(JobColumns.HaulIndex, 4);

            migration.ApplyTo(profile);

            Assert.AreEqual(1, profile.Priorities[JobColumns.ScavengeIndex]);
            Assert.AreEqual(2, profile.Priorities[JobColumns.ConstructIndex]);
            Assert.AreEqual(4, profile.Priorities[JobColumns.HaulIndex], "untouched column keeps its value");
            Assert.AreEqual(0, profile.Priorities[JobColumns.CraftIndex]);
            Assert.AreEqual(4, profile.Priorities[JobColumns.FarmIndex], "legacy Farm gets the default");
            Assert.IsFalse(profile.IsPlayerSet(JobColumns.FarmIndex));
        }

        private static int CountBits(ushort mask)
        {
            var count = 0;
            while (mask != 0)
            {
                count += mask & 1;
                mask >>= 1;
            }

            return count;
        }
    }
}
