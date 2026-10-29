using NUnit.Framework;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Audio.Tests
{
    public sealed class SfxRoutingTests
    {
        [TestCase(UnitRole.Player, SfxCueKind.MeleeSwing)]
        [TestCase(UnitRole.SquadMember, SfxCueKind.MeleeSwing)]
        [TestCase(UnitRole.Survivor, SfxCueKind.MeleeSwing)]
        [TestCase(UnitRole.Enemy, SfxCueKind.MeleeSwing)]
        [TestCase(UnitRole.Bandit, SfxCueKind.MeleeSwing)]
        [TestCase(UnitRole.Zombie, SfxCueKind.ZombieAttack)]
        public void ForWindup_MapsEveryRole(UnitRole role, SfxCueKind expected)
        {
            Assert.That(SfxRouting.ForWindup(role), Is.EqualTo(expected));
        }

        [TestCase(true, SfxCueKind.MeleeHitFlesh)]
        [TestCase(false, SfxCueKind.None)]
        public void ForTickResolved_MapsHit(bool didHit, SfxCueKind expected)
        {
            Assert.That(SfxRouting.ForTickResolved(didHit), Is.EqualTo(expected));
        }

        [TestCase(false, false, SfxCueKind.None, 0f, TestName = "ForTick_Miss_IsSilent")]
        [TestCase(false, true, SfxCueKind.MeleeHitFlesh, 0.5f, TestName = "ForTick_Graze_PlaysHitAtHalfVolume")]
        [TestCase(true, false, SfxCueKind.MeleeHitFlesh, 1f, TestName = "ForTick_Hit_PlaysHitAtFullVolume")]
        public void ForTick_MapsTickOutcome(bool didHit, bool isGraze, SfxCueKind expectedKind, float expectedScale)
        {
            var decision = SfxRouting.ForTick(didHit, isGraze);

            Assert.That(decision.Kind, Is.EqualTo(expectedKind));
            Assert.That(decision.VolumeScale, Is.EqualTo(expectedScale));
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void ForTick_IgnoresIsTakedown(bool didHit, bool isGraze)
        {
            var plain = new CombatTickResolvedEvent { DidHit = didHit, IsGraze = isGraze };
            var takedown = new CombatTickResolvedEvent { DidHit = didHit, IsGraze = isGraze, IsTakedown = true };

            var plainDecision = SfxRouting.ForTick(plain);
            var takedownDecision = SfxRouting.ForTick(takedown);

            Assert.That(takedownDecision.Kind, Is.EqualTo(plainDecision.Kind));
            Assert.That(takedownDecision.VolumeScale, Is.EqualTo(plainDecision.VolumeScale));
            Assert.That(takedownDecision.Kind, Is.EqualTo(SfxRouting.ForTick(didHit, isGraze).Kind));
        }

        [Test]
        public void ForDodge_MapsMeleeDodge()
        {
            Assert.That(SfxRouting.ForDodge(), Is.EqualTo(SfxCueKind.MeleeDodge));
        }

        [Test]
        public void ForBlockedHit_MapsMeleeBlock()
        {
            Assert.That(SfxRouting.ForBlockedHit(), Is.EqualTo(SfxCueKind.MeleeBlock));
        }

        [TestCase(UnitRole.Zombie, SfxCueKind.ZombieDeath)]
        [TestCase(UnitRole.Player, SfxCueKind.None)]
        [TestCase(UnitRole.SquadMember, SfxCueKind.None)]
        [TestCase(UnitRole.Survivor, SfxCueKind.None)]
        [TestCase(UnitRole.Enemy, SfxCueKind.None)]
        [TestCase(UnitRole.Bandit, SfxCueKind.None)]
        public void ForDeath_MapsEveryRole(UnitRole role, SfxCueKind expected)
        {
            Assert.That(SfxRouting.ForDeath(role), Is.EqualTo(expected));
        }

        [TestCase(true, SfxCueKind.DoorOpen)]
        [TestCase(false, SfxCueKind.DoorClose)]
        public void ForDoor_MapsState(bool open, SfxCueKind expected)
        {
            Assert.That(SfxRouting.ForDoor(open), Is.EqualTo(expected));
        }

        [TestCase(SquadCommandType.Move, SfxCueKind.UiConfirm)]
        [TestCase(SquadCommandType.Attack, SfxCueKind.UiConfirm)]
        [TestCase(SquadCommandType.Defend, SfxCueKind.UiConfirm)]
        [TestCase(SquadCommandType.HoldPosition, SfxCueKind.None)]
        [TestCase(SquadCommandType.Follow, SfxCueKind.None)]
        public void ForCommand_MapsEveryType(SquadCommandType command, SfxCueKind expected)
        {
            Assert.That(SfxRouting.ForCommand(command), Is.EqualTo(expected));
        }
    }
}
