using Zombera.Characters;
using Zombera.Systems;

namespace Zombera.Audio
{
    /// <summary>
    ///     Pure event-to-cue mapping used by <see cref="SfxGameplayBridge" />. Kept free of Unity types so
    ///     every branch is unit-testable.
    /// </summary>
    public static class SfxRouting
    {
        public static SfxCueKind ForWindup(UnitRole attackerRole)
        {
            return attackerRole == UnitRole.Zombie ? SfxCueKind.ZombieAttack : SfxCueKind.MeleeSwing;
        }

        public static SfxCueKind ForTickResolved(bool didHit)
        {
            return didHit ? SfxCueKind.MeleeHitFlesh : SfxCueKind.None;
        }

        /// <summary>A dodge always has a cue; there is no unmapped branch.</summary>
        public static SfxCueKind ForDodge()
        {
            return SfxCueKind.MeleeDodge;
        }

        /// <summary>A landed hit on a blocking defender plays the block, never hit flesh.</summary>
        public static SfxCueKind ForBlockedHit()
        {
            return SfxCueKind.MeleeBlock;
        }

        public static SfxCueKind ForDeath(UnitRole role)
        {
            return role == UnitRole.Zombie ? SfxCueKind.ZombieDeath : SfxCueKind.None;
        }

        public static SfxCueKind ForDoor(bool open)
        {
            return open ? SfxCueKind.DoorOpen : SfxCueKind.DoorClose;
        }

        public static SfxCueKind ForCommand(SquadCommandType commandType)
        {
            switch (commandType)
            {
                case SquadCommandType.Move:
                case SquadCommandType.Attack:
                case SquadCommandType.Defend:
                    return SfxCueKind.UiConfirm;
                default:
                    return SfxCueKind.None;
            }
        }
    }
}
