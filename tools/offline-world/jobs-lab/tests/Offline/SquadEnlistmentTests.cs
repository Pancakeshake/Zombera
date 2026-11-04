// Failing-first proof for the roster rule: an unrecruited Survivor-role unit must not become a squad
// member through the load/spawn path.
//
// The predicate now lives in product code (Assets/01_Game/03_Characters/Squad/SquadEnlistmentPolicy.cs,
// linked into this project by JobsCore.Tests.csproj) and the Unity-bound owner delegates to it. These tests
// pin the rule itself; SquadEnlistmentThroughSpawnTests pins the owner in Unity. SquadSaveCaptureOfflineTests
// pins the save-side gate added for PlayerSaveProvider.OnSave.
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class SquadEnlistmentOfflineTests
    {
        [Test]
        public void UnrecruitedSurvivorIsNotEnlistedByTheLoadOrSpawnPath()
        {
            Assert.IsFalse(
                SquadEnlistmentPolicy.ShouldEnlist(SquadEnlistmentRole.Survivor, false),
                "an unrecruited Survivor-role unit must not become a squad member through load or spawn");
        }

        [Test]
        public void RecruitedSurvivorReadsAsASquadMemberAndIsEnlisted()
        {
            Assert.IsTrue(
                SquadEnlistmentPolicy.ShouldEnlist(SquadEnlistmentRole.SquadMember, false),
                "recruitment promotes the role to SquadMember; that unit must still be enlisted");
        }

        [Test]
        public void PlayerIsEnlisted()
        {
            Assert.IsTrue(SquadEnlistmentPolicy.ShouldEnlist(SquadEnlistmentRole.Player, false));
        }

        [Test]
        public void PoliceOfficerIsNeverEnlisted()
        {
            Assert.IsFalse(SquadEnlistmentPolicy.ShouldEnlist(SquadEnlistmentRole.Player, true));
            Assert.IsFalse(SquadEnlistmentPolicy.ShouldEnlist(SquadEnlistmentRole.SquadMember, true));
            Assert.IsFalse(SquadEnlistmentPolicy.ShouldEnlist(SquadEnlistmentRole.Survivor, true));
        }

        [Test]
        public void ForeignRoleIsNotEnlisted()
        {
            Assert.IsFalse(SquadEnlistmentPolicy.ShouldEnlist(SquadEnlistmentRole.Other, false));
        }
    }

    public sealed class SquadSaveCaptureOfflineTests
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
