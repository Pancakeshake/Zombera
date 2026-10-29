// MeleeTakedownExecutor — Stealth's ITakedownExecutor filled in by Melee (MELEE-ADAPTER.md §1). Stealth owns
// the rules and rolls the outcome; this class only translates the classes/modes and hands the resolved
// outcome to CombatEncounterManager.TryResolveMeleeTakedown, which applies it and never rolls again.
//
// Registration is a RuntimeInitializeOnLoad hook rather than a scene component: every scene then has the
// adapter without a prefab edit, and the executor + downed query are registered exactly once per play
// session (the _installed guard, reset at SubsystemRegistration). Melee's manager is reached through its
// static Instance and cached here — never a scene lookup.
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Plain class (not a MonoBehaviour); the one registration point is <see cref="Install" />.</summary>
    public sealed class MeleeTakedownExecutor : ITakedownExecutor
    {
        private static bool _installed;
        private static MeleeDownedQuery _downedQuery;

        private CombatEncounterManager _manager;

        /// <summary>
        ///     Registers the Melee executor and the Melee-aware downed query once. AfterSceneLoad is the same
        ///     point CombatEncounterManager.EnsureRuntimeManager creates its host, so neither order matters.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (_installed) return;
            _installed = true;

            _downedQuery = new MeleeDownedQuery();
            StealthActions.RegisterExecutor(new MeleeTakedownExecutor(_downedQuery));
            StealthActions.RegisterDownedQuery(_downedQuery);
            Debug.Log("[MeleeTakedownExecutor] registered Stealth's Melee takedown adapter (executor + downed query).");
        }

        /// <summary>Statics are wiped on a normal domain reload; this covers a play-mode restart without one.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _installed = false;
            _downedQuery?.Detach();
            _downedQuery = null;
        }

        private MeleeTakedownExecutor(MeleeDownedQuery downedQuery)
        {
            _downedQuery = downedQuery;
        }

        /// <summary>Always called before the roll, so NoWeaponForMode gates on the weapon that will swing.</summary>
        public TakedownWeaponClass WeaponClassFor(Unit attacker)
        {
            var manager = ResolveManager();
            return manager != null
                ? MeleeTakedownMapping.ToTakedownWeapon(manager.GetMeleeClass(attacker))
                : TakedownWeaponClass.Unarmed;
        }

        /// <summary>No per-weapon reach API exists in Melee p2; the legacy fallback is the agreed value (1.5 m).</summary>
        public float ReachFor(Unit attacker)
        {
            return CombatEncounterManager.LegacyMeleeReachMeters;
        }

        public bool Execute(Unit attacker, Unit target, in TakedownOutcome outcome, TakedownWeaponClass weapon)
        {
            var manager = ResolveManager();
            if (manager == null || attacker == null || target == null) return false;

            var applied = manager.TryResolveMeleeTakedown(
                attacker,
                target,
                MeleeTakedownMapping.ToMeleeKind(outcome.Mode),
                MeleeTakedownMapping.ToMeleeClass(weapon),
                outcome.Success);

            return applied;
        }

        private CombatEncounterManager ResolveManager()
        {
            if (_manager != null) return _manager;
            _manager = CombatEncounterManager.Instance;
            return _manager;
        }
    }
}
