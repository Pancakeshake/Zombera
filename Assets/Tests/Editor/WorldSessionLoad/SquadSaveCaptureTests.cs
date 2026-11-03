// EditMode mirror of the save-capture cases in
// tools/offline-world/jobs-lab/tests/Offline/SquadEnlistmentTests.cs.
// The save gate is Unity-free, so these cases run identically here and offline; the mirror keeps the rule
// pinned in the Unity compile while the offline suite proves it first.
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    public sealed class SquadSaveCaptureTests
    {
        [Test]
        public void UnrecruitedSurvivorIsNotCapturedAsASquadRow()
        {
            Assert.IsFalse(
                SquadEnlistmentPolicy.ShouldCaptureOnSave(SquadEnlistmentRole.Survivor, false),
                "a Survivor-role unit must not be written as a squad row");
        }

        [Test]
        public void SquadMemberIsCapturedAsASquadRow()
        {
            Assert.IsTrue(
                SquadEnlistmentPolicy.ShouldCaptureOnSave(SquadEnlistmentRole.SquadMember, false),
                "a real recruit has Role SquadMember and must still be written");
        }

        [Test]
        public void OfficerSquadMemberIsNotCapturedAsASquadRow()
        {
            Assert.IsFalse(
                SquadEnlistmentPolicy.ShouldCaptureOnSave(SquadEnlistmentRole.SquadMember, true),
                "a police officer is never written as a squad row");
        }

        [Test]
        public void PlayerIsNotCapturedByTheSquadPredicate()
        {
            Assert.IsFalse(
                SquadEnlistmentPolicy.ShouldCaptureOnSave(SquadEnlistmentRole.Player, false),
                "Player has its own case in OnSave and is not this predicate's concern");
        }
    }
}
