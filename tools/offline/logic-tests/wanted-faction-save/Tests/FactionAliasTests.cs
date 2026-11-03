// The obsolete law.police id is an alias of government: lookups canonicalise it, writes land on the
// government row, and RestoreStandings folds a saved police row into the single government row.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Factions;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class FactionAliasTests
    {
        private FactionManager _manager;

        [SetUp]
        public void SetUp()
        {
            CoreEventBus.ResetForTests();
            _manager = FactionManagerTestKit.NewManager();
        }

        [TearDown]
        public void TearDown()
        {
            FactionManagerTestKit.DestroyManager();
            CoreEventBus.ResetForTests();
        }

        [Test]
        public void GetFaction_LawPolice_ReturnsTheGovernmentDefinition()
        {
            var definition = _manager.GetFaction(FactionIds.LawPolice);

            Assert.IsNotNull(definition);
            Assert.AreEqual(FactionIds.Government, definition.FactionId);
            Assert.AreEqual("Federal Response Command", definition.DisplayName);
            Assert.AreEqual(FactionCategory.Military, definition.Category);
            Assert.AreEqual(FactionDiplomacyState.Neutral, definition.DefaultAttitudeProfile);
            Assert.AreEqual(0, definition.DefaultStandingValue);
            Assert.AreSame(definition, _manager.GetFaction(FactionIds.Government));
        }

        [Test]
        public void Canonical_MapsOnlyTheObsoletePoliceId()
        {
            Assert.AreEqual(FactionIds.Government, FactionIds.Canonical(FactionIds.LawPolice));
            Assert.IsNull(FactionIds.Canonical(null));
            Assert.AreEqual(FactionIds.Government, FactionIds.Canonical(FactionIds.Government));
            Assert.AreEqual(FactionIds.BanditRaiders, FactionIds.Canonical(FactionIds.BanditRaiders));
            Assert.AreEqual("LAW.POLICE", FactionIds.Canonical("LAW.POLICE"));
        }

        [Test]
        public void SetStanding_ThroughLawPolice_WritesOnlyTheGovernmentRow()
        {
            _manager.SetStanding(FactionIds.LawPolice, 25, "checkpoint");

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var government));
            Assert.AreEqual(25, government.standingValue);
            Assert.AreEqual(FactionIds.Government, government.factionId);
            Assert.AreEqual(0, CountRows(FactionIds.LawPolice));
            Assert.AreEqual(1, CountRows(FactionIds.Government));
        }

        [Test]
        public void Restore_OnlyAPoliceRow_FoldsItIntoGovernment()
        {
            _manager.RestoreStandings(One(Row(FactionIds.LawPolice, 30, FactionDiplomacyState.Friendly, true)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var government));
            Assert.AreEqual(30, government.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Friendly, government.diplomacyState);
            Assert.IsTrue(government.discovered);
            Assert.AreEqual(0, CountRows(FactionIds.LawPolice));
            Assert.AreEqual(1, CountRows(FactionIds.Government));
        }

        [Test]
        public void Restore_BothRows_PoliceLowerWins()
        {
            _manager.RestoreStandings(Two(
                Row(FactionIds.LawPolice, -40, FactionDiplomacyState.Hostile, false),
                Row(FactionIds.Government, 20, FactionDiplomacyState.Friendly, true)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var government));
            Assert.AreEqual(-40, government.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, government.diplomacyState);
            Assert.IsTrue(government.discovered, "discovered is kept when either row had it");
            Assert.AreEqual(0, CountRows(FactionIds.LawPolice));
            Assert.AreEqual(1, CountRows(FactionIds.Government));
        }

        [Test]
        public void Restore_BothRows_GovernmentLowerWins()
        {
            _manager.RestoreStandings(Two(
                Row(FactionIds.LawPolice, 40, FactionDiplomacyState.Friendly, true),
                Row(FactionIds.Government, -30, FactionDiplomacyState.Hostile, false)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var government));
            Assert.AreEqual(-30, government.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Hostile, government.diplomacyState);
            Assert.IsTrue(government.discovered);
            Assert.AreEqual(0, CountRows(FactionIds.LawPolice));
            Assert.AreEqual(1, CountRows(FactionIds.Government));
        }

        [Test]
        public void Restore_BothRows_EqualStanding_LeavesOneGovernmentRow()
        {
            _manager.RestoreStandings(Two(
                Row(FactionIds.LawPolice, 10, FactionDiplomacyState.Neutral, true),
                Row(FactionIds.Government, 10, FactionDiplomacyState.Suspicious, false)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var government));
            Assert.AreEqual(10, government.standingValue);
            Assert.IsTrue(government.discovered, "discovered is kept when either row had it");
            Assert.AreEqual(0, CountRows(FactionIds.LawPolice));
            Assert.AreEqual(1, CountRows(FactionIds.Government));
        }

        [Test]
        public void Restore_DiscoveredKeptWhenOnlyTheDroppedRowHadIt()
        {
            _manager.RestoreStandings(Two(
                Row(FactionIds.LawPolice, -40, FactionDiplomacyState.Hostile, false),
                Row(FactionIds.Government, 20, FactionDiplomacyState.Friendly, true)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var first));
            Assert.IsTrue(first.discovered, "the dropped government row had discovered");

            _manager.RestoreStandings(Two(
                Row(FactionIds.LawPolice, 40, FactionDiplomacyState.Friendly, true),
                Row(FactionIds.Government, -30, FactionDiplomacyState.Hostile, false)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var second));
            Assert.IsTrue(second.discovered, "the dropped police row had discovered");
        }

        [Test]
        public void Restore_FoldedPoliceRowStillClampsToTheDocumentedScale()
        {
            _manager.RestoreStandings(One(Row(FactionIds.LawPolice, -150, FactionDiplomacyState.AtWar, true)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var government));
            Assert.AreEqual(-100, government.standingValue);
            Assert.AreEqual(0, CountRows(FactionIds.LawPolice));
        }

        [Test]
        public void Restore_GovernmentOnlyRow_IsUnchangedByTheFold()
        {
            _manager.RestoreStandings(One(
                Row(FactionIds.Government, 42, FactionDiplomacyState.Friendly, true)));

            Assert.IsTrue(_manager.TryGetStanding(FactionIds.Government, out var government));
            Assert.AreEqual(42, government.standingValue);
            Assert.AreEqual(FactionDiplomacyState.Friendly, government.diplomacyState);
            Assert.IsTrue(government.discovered);
            Assert.AreEqual(0, CountRows(FactionIds.LawPolice));
            Assert.AreEqual(1, CountRows(FactionIds.Government));
        }

        [Test]
        public void RestoreStandings_Null_RaisesTheChangeNotification()
        {
            var raised = 0;
            _manager.FactionStateChanged += () => raised++;

            _manager.RestoreStandings(null);

            Assert.AreEqual(1, raised);
        }

        private static FactionStandingState Row(string factionId, int standing,
            FactionDiplomacyState diplomacy, bool discovered)
        {
            return new FactionStandingState
            {
                factionId = factionId,
                standingValue = standing,
                diplomacyState = diplomacy,
                discovered = discovered
            };
        }

        private static List<FactionStandingState> One(FactionStandingState row) =>
            new() { row };

        private static List<FactionStandingState> Two(FactionStandingState first, FactionStandingState second) =>
            new() { first, second };

        private int CountRows(string factionId)
        {
            var rows = _manager.CaptureStandings();
            var count = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i] != null && rows[i].factionId == factionId) count++;
            }

            return count;
        }
    }
}
