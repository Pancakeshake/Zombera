// The Jobs tab's pure icon-name table: every column has an entry, and the §13.6 GAPS stay blank
// rather than borrowing another column's art. UNITY_EDITOR-gated because the offline JobsCore test
// project links this folder without the UI assembly; the assertion runs in the Unity EditMode suite.
#if UNITY_EDITOR
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;
using Zombera.UI.SquadManagement;

namespace Zombera.Tests.EditMode.Jobs
{
    public sealed class JobsTabIconNameTests
    {
        [Test]
        public void EveryColumnHasAnEntry()
        {
            Assert.AreEqual(JobColumns.Count, JobsTabIconNames.ColumnCount);

            for (var column = 0; column < JobColumns.Count; column++)
            {
                Assert.IsNotNull(JobColumns.IdAt(column), "no job-column id at " + column);
                Assert.IsNotNull(JobsTabIconNames.ColumnAt(column), "no sprite-name entry at " + column);
            }
        }

        [Test]
        public void ColumnStandInsMatchThePlan()
        {
            Assert.AreEqual("IconBtn_Shield", JobsTabIconNames.ColumnAt(JobColumns.GuardIndex));
            Assert.AreEqual(string.Empty, JobsTabIconNames.ColumnAt(JobColumns.PatrolIndex));
            Assert.AreEqual("Action_Medic", JobsTabIconNames.ColumnAt(JobColumns.MedicIndex));
            Assert.AreEqual("Glyph_Crafting", JobsTabIconNames.ColumnAt(JobColumns.ConstructIndex));
            Assert.AreEqual("IconBtn_Settings", JobsTabIconNames.ColumnAt(JobColumns.RepairIndex));
            Assert.AreEqual(string.Empty, JobsTabIconNames.ColumnAt(JobColumns.LandscapeIndex));
            Assert.AreEqual("Glyph_Crafting", JobsTabIconNames.ColumnAt(JobColumns.CraftIndex));
            Assert.AreEqual(string.Empty, JobsTabIconNames.ColumnAt(JobColumns.CookIndex));
            Assert.AreEqual("Glyph_Inventory", JobsTabIconNames.ColumnAt(JobColumns.HaulIndex));
            Assert.AreEqual("IconBtn_Search", JobsTabIconNames.ColumnAt(JobColumns.ScavengeIndex));
            Assert.AreEqual(string.Empty, JobsTabIconNames.ColumnAt(JobColumns.FarmIndex));
        }

        [Test]
        public void PostureAndBadgesUseOnlyNamedStandIns()
        {
            Assert.AreEqual("IconBtn_Warning", JobsTabIconNames.Posture(ThreatPosture.Alert));
            Assert.AreEqual("IconBtn_Eye", JobsTabIconNames.Posture(ThreatPosture.Wary));
            Assert.AreEqual(string.Empty, JobsTabIconNames.Posture(ThreatPosture.Calm));

            Assert.AreEqual("IconBtn_Bell", JobsTabIconNames.Badge(MemberStatusKind.OnOrders));
            Assert.AreEqual("IconBtn_Lock", JobsTabIconNames.Badge(MemberStatusKind.Blocked));
            Assert.AreEqual(string.Empty, JobsTabIconNames.Badge(MemberStatusKind.Asleep));
            Assert.AreEqual(string.Empty, JobsTabIconNames.Badge(MemberStatusKind.DirectControl));
        }

        [Test]
        public void OutOfRangeColumnIsBlank()
        {
            Assert.AreEqual(string.Empty, JobsTabIconNames.ColumnAt(-1));
            Assert.AreEqual(string.Empty, JobsTabIconNames.ColumnAt(JobColumns.Count));
        }
    }
}
#endif

