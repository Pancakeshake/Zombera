// Pure attack-permission policy: hostile attacks are always allowed, crime attacks need explicit player intent.
// No UnityEngine dependency; evaluation is branch-only and allocation-free.
namespace Zombera.Wanted
{
    /// <summary>
    ///     Why an attack was allowed or refused. Ordering mirrors <see cref="AttackPermissionPolicy.Evaluate" />.
    /// </summary>
    public enum AttackVerdict
    {
        AllowedHostile,
        AllowedCrime,
        RefusedSelf,
        RefusedDead,
        RefusedFriendly,
        RefusedNoIntent,
        RefusedNotPlayerControlled
    }

    /// <summary>
    ///     Flattened facts the Unity bridge gathers for one attacker/target pair.
    /// </summary>
    public struct AttackPermissionInput
    {
        public bool SameUnit;
        public bool TargetAlive;
        public bool Hostile;
        public bool AttackerPlayerControlled;
        public bool TargetIsPlayerOrSquad;
        public bool TargetIsZombie;
        public bool HasIntent;
    }

    /// <summary>
    ///     Decides whether one unit may attack another. Friendly-fire protection wins over intent; a non-hostile
    ///     target is only attackable by an explicitly ordered player-controlled unit, and never when it is a zombie.
    /// </summary>
    public static class AttackPermissionPolicy
    {
        public static AttackVerdict Evaluate(in AttackPermissionInput input)
        {
            if (input.SameUnit) return AttackVerdict.RefusedSelf;
            if (!input.TargetAlive) return AttackVerdict.RefusedDead;
            if (input.Hostile) return AttackVerdict.AllowedHostile;
            if (input.TargetIsPlayerOrSquad) return AttackVerdict.RefusedFriendly;
            if (!input.AttackerPlayerControlled) return AttackVerdict.RefusedNotPlayerControlled;
            if (input.TargetIsZombie) return AttackVerdict.RefusedNoIntent;
            if (!input.HasIntent) return AttackVerdict.RefusedNoIntent;
            return AttackVerdict.AllowedCrime;
        }

        public static bool IsAllowed(AttackVerdict verdict)
        {
            return verdict == AttackVerdict.AllowedHostile || verdict == AttackVerdict.AllowedCrime;
        }
    }
}
