// The seams Melee / inventory fill in. Stealth owns the rules and the consequences; Melee owns what physically
// happens, and Inventory or Money Trade owns the loot table. Nothing outside this folder is referenced.
using Zombera.Characters;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>
    ///     Implemented by Melee once it is live (see MELEE-ADAPTER.md). Registered with
    ///     <see cref="StealthActions.RegisterExecutor" />; until then <see cref="StealthActions.TryTakedown" />
    ///     resolves and publishes but always returns false.
    /// </summary>
    public interface ITakedownExecutor
    {
        /// <summary>Weapon class for the attacker's equipped melee weapon (Unarmed when none).</summary>
        TakedownWeaponClass WeaponClassFor(Unit attacker);

        /// <summary>Weapon reach in metres, so the rules' reach gate matches the weapon that will swing.</summary>
        float ReachFor(Unit attacker);

        /// <summary>Performs the paired animation / damage / KO duration. Returns false when it refused to act.</summary>
        bool Execute(Unit attacker, Unit target, in TakedownOutcome outcome, TakedownWeaponClass weapon);
    }

    /// <summary>Whether a target is already down, so it cannot be taken down again.</summary>
    public interface ITakedownDownedQuery
    {
        bool IsDowned(Unit target);
    }

    /// <summary>v1 default: a target is down when it is dead (Melee's UnitKnockout replaces this when live).</summary>
    public sealed class HealthDownedQuery : ITakedownDownedQuery
    {
        public static readonly HealthDownedQuery Instance = new HealthDownedQuery();

        public bool IsDowned(Unit target)
        {
            if (target == null) return true;
            return target.Health == null || target.Health.IsDead;
        }
    }
}
