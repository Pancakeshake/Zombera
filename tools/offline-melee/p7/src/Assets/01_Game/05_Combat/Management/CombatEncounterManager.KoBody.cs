// Scope: the kill half of the KO-body interaction. One route only: DamageSystem through
// ApplyLethalTakedown, with the killer as the damage source. Never UnitHealth.Kill(), whose stale
// _lastDamageSource would attribute the death to whoever hit the body last.
using Zombera.Characters;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        /// <summary>
        ///     Kills a downed (KO'd or tied) living non-zombie. Ordinary murder: the death event carries
        ///     <paramref name="killer" /> as its source, so Stealth/Wanted attribute it like any other kill.
        ///     Pays no takedown XP. A no-op when the target is awake, dead, a zombie or the killer itself.
        /// </summary>
        public bool TryKillIncapacitated(Unit killer, Unit target)
        {
            if (!CanKillIncapacitated(killer, target)) return false;

            // Same call the lethal takedown uses; current health is enough because ApplyLethalTakedown
            // divides the target's resistance out of the requirement.
            ApplyLethalTakedown(killer, target, target.Health.CurrentHealth);

            // Death already ends both states through UnitHealth.Died; clear again so a kill that the
            // health path could not complete cannot leave a timer or a tie behind.
            target.GetComponent<UnitKnockout>()?.ClearSilently();
            target.GetComponent<UnitRestraint>()?.ClearSilently();
            return target.Health.IsDead;
        }

        /// <summary>Read-only gate shared by the interaction provider and the kill itself.</summary>
        public static bool CanKillIncapacitated(Unit killer, Unit target)
        {
            if (killer == null || target == null || killer == target) return false;
            if (!killer.IsAlive || UnitIncapacitation.IsDowned(killer)) return false;
            if (!target.IsAlive || target.Health == null) return false;
            if (UnitIncapacitation.IsZombie(target)) return false;
            return UnitIncapacitation.IsDowned(target);
        }
    }
}
