using NUnit.Framework;
using Zombera.Characters;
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
