// WantedLaw: the law-faction seam. Its id is duplicated on purpose, it must answer 0 when no faction
// manager exists, and Apply must move the law standing through the manager's clamp.
using NUnit.Framework;
using Zombera.Factions;
using Zombera.Wanted.Host;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class WantedLawTests
    {
        [TearDown]
        public void TearDown() => FactionManagerTestKit.DestroyManager();

        // The file's header says the id is duplicated from FactionIds on purpose, so the two must agree.
        [Test]
        public void FactionId_MatchesTheSharedLawPoliceId()
        {
            Assert.AreEqual(FactionIds.LawPolice, WantedLaw.FactionId);
        }

        [Test]
        public void Apply_WithNoFactionManager_ReturnsZero()
        {
            FactionManagerTestKit.DestroyManager();

            Assert.AreEqual(0, WantedLaw.Apply(-25, "assaulted an officer"));
        }

        [Test]
        public void EnsureStanding_WithNoFactionManager_DoesNotThrow()
        {
            FactionManagerTestKit.DestroyManager();

            Assert.DoesNotThrow(WantedLaw.EnsureStanding);
        }

        [Test]
        public void EnsureStanding_DoesNotResetAnExistingRow()
        {
            var manager = FactionManagerTestKit.NewManager();
            manager.SetStanding(WantedLaw.FactionId, -30, "warning");

            WantedLaw.EnsureStanding();

            Assert.IsTrue(manager.TryGetStanding(WantedLaw.FactionId, out var state));
            Assert.AreEqual(-30, state.standingValue);
            Assert.AreEqual("warning", state.lastInteractionSummary);
        }

        [Test]
        public void Apply_ReturnsTheResultingStandingAndRecordsTheReason()
        {
            var manager = FactionManagerTestKit.NewManager();

            var afterAssault = WantedLaw.Apply(-25, "assaulted an officer");

            Assert.AreEqual(-25, afterAssault);
            Assert.IsTrue(manager.TryGetStanding(WantedLaw.FactionId, out var state));
            Assert.AreEqual("assaulted an officer", state.lastInteractionSummary);
        }

        [Test]
        public void Apply_TwoKillPoliceDeltas_ReachTheAtWarThresholdAndMakeTheLawHostile()
        {
            var manager = FactionManagerTestKit.NewManager();

            Assert.AreEqual(-25, WantedLaw.Apply(-25, "killed an officer"));
            Assert.AreEqual(-50, WantedLaw.Apply(-25, "killed an officer"));

            Assert.IsTrue(manager.IsHostileToPlayer(WantedLaw.FactionId));
        }

        [Test]
        public void Apply_ClampsAtTheBottomOfTheStandingScale()
        {
            var manager = FactionManagerTestKit.NewManager();

            Assert.AreEqual(-100, WantedLaw.Apply(-500, "war"));

            Assert.IsTrue(manager.TryGetStanding(WantedLaw.FactionId, out var state));
            Assert.AreEqual(-100, state.standingValue);
        }
    }
}
