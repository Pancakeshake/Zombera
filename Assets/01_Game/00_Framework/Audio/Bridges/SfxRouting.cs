using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Audio
{
    /// <summary>Pure outcome of one resolved melee tick: which cue (if any) and at what volume.</summary>
    public readonly struct SfxTickDecision
    {
        public readonly SfxCueKind Kind;
        public readonly float VolumeScale;

        public SfxTickDecision(SfxCueKind kind, float volumeScale)
        {
            Kind = kind;
            VolumeScale = volumeScale;
        }
    }

    /// <summary>
    ///     Pure event-to-cue mapping used by <see cref="SfxGameplayBridge" />. Kept free of Unity types so
    ///     every branch is unit-testable.
    /// </summary>
    public static class SfxRouting
    {
        /// <summary>A graze applied damage without a clean hit, so it reuses the hit cue at half volume.</summary>
        public const float GrazeVolumeScale = 0.5f;

        public static SfxCueKind ForWindup(UnitRole attackerRole)
        {
            return attackerRole == UnitRole.Zombie ? SfxCueKind.ZombieAttack : SfxCueKind.MeleeSwing;
        }

        public static SfxCueKind ForTickResolved(bool didHit)
        {
            return ForTick(didHit, false).Kind;
        }

        /// <summary>
        ///     A clean hit plays hit flesh at full volume; a graze (<c>DidHit</c> is false yet damage was
        ///     applied) plays the same cue at <see cref="GrazeVolumeScale" />; a plain miss is silent.
        /// </summary>
        public static SfxTickDecision ForTick(bool didHit, bool isGraze)
        {
            if (didHit) return new SfxTickDecision(SfxCueKind.MeleeHitFlesh, 1f);
            if (isGraze) return new SfxTickDecision(SfxCueKind.MeleeHitFlesh, GrazeVolumeScale);
            return new SfxTickDecision(SfxCueKind.None, 0f);
        }

        /// <summary>
        ///     Tick resolution straight from the event. <c>IsTakedown</c> is deliberately not consulted: a
        ///     failed takedown's tick is an ordinary hit or graze, and the stealth grunt layers on top of it.
        /// </summary>
        public static SfxTickDecision ForTick(in CombatTickResolvedEvent gameEvent)
        {
            return ForTick(gameEvent.DidHit, gameEvent.IsGraze);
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
