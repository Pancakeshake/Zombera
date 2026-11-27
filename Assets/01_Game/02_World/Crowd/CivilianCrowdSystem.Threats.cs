using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.World.Crowd
{
    public sealed partial class CivilianCrowdSystem
    {
        [Header("Threat reaction")]
        [Tooltip("Civilians this close to a zombie fight take the run gait.")]
        [SerializeField] [Min(0f)] private float _threatRadiusMeters = CrowdThreatPolicy.DefaultRadiusMeters;

        [Tooltip("Seconds a civilian keeps running after the last fight tick it was close to.")]
        [SerializeField] [Min(0f)] private float _threatCalmSeconds = CrowdThreatPolicy.DefaultCalmSeconds;

        private readonly CrowdThreatPolicy _threatPolicy = new();
        private CoreEventBus _threatEventBus;

        private void UnhookThreatEvents()
        {
            if (_threatEventBus != null)
            {
                _threatEventBus.Unsubscribe<CombatEncounterStartedEvent>(OnCombatEncounterStarted);
                _threatEventBus.Unsubscribe<CombatEncounterEndedEvent>(OnCombatEncounterEnded);
                _threatEventBus.Unsubscribe<CombatTickResolvedEvent>(OnCombatTickResolved);
            }

            _threatEventBus = null;
            _threatPolicy.Clear();
        }

        /// <summary>
        ///     Subscribes once. OnEnable may run before the persistent bus exists, so the tick path also
        ///     retries; subscribing twice would apply the same fight twice.
        /// </summary>
        private void TryHookThreatEvents()
        {
            var bus = CoreEventBus.Instance;
            if (bus == null || _threatEventBus == bus) return;

            UnhookThreatEvents();
            bus.Subscribe<CombatEncounterStartedEvent>(OnCombatEncounterStarted);
            bus.Subscribe<CombatEncounterEndedEvent>(OnCombatEncounterEnded);
            bus.Subscribe<CombatTickResolvedEvent>(OnCombatTickResolved);
            _threatEventBus = bus;
        }

        private void OnCombatEncounterStarted(CombatEncounterStartedEvent fight)
        {
            if (!IsZombieFight(fight.Initiator, fight.Defender)) return;

            var point = new Vector2(fight.Position.x, fight.Position.z);
            _threatPolicy.Report(fight.EncounterId, point, Time.time, _threatRadiusMeters);
        }

        private void OnCombatEncounterEnded(CombatEncounterEndedEvent fight)
        {
            _threatPolicy.End(fight.EncounterId);
        }

        private static bool IsZombieFight(Unit a, Unit b)
        {
            return a != null && b != null && (IsZombie(a) || IsZombie(b));
        }

        // Same test CombatEncounterManager uses for a zombie: role OR coarse faction.
        private static bool IsZombie(Unit unit)
        {
            return unit.Role == UnitRole.Zombie || unit.Faction == UnitFaction.Zombie;
        }

        private void OnCombatTickResolved(CombatTickResolvedEvent fight)
        {
            if (!IsZombieFight(fight.Attacker, fight.Defender)) return;

            if (fight.EncounterId != 0)
            {
                // An encounter this host already reported moves with its combatants.
                _threatPolicy.TryRefresh(fight.EncounterId, Midpoint(fight), Time.time, _threatRadiusMeters);
                return;
            }

            // Direct attacks have no end event. A whiff, dodge or blocked swing has no contact; a
            // failed takedown is already Stealth's witness. No crowd yet means no one to react.
            if (_simulation == null || fight.IsTakedown || (!fight.DidHit && !fight.IsGraze)) return;

            _threatPolicy.Pulse(Midpoint(fight), Time.time, _threatRadiusMeters);
        }

        private static Vector2 Midpoint(CombatTickResolvedEvent fight)
        {
            var attacker = fight.Attacker.transform.position;
            var defender = fight.Defender.transform.position;
            return new Vector2((attacker.x + defender.x) * 0.5f, (attacker.z + defender.z) * 0.5f);
        }

        /// <summary>Applies the shared policy after the simulation step and before bindings read gait.</summary>
        private void StepThreats()
        {
            TryHookThreatEvents();
            if (_simulation == null) return;

            _threatPolicy.CalmSeconds = _threatCalmSeconds;
            _threatPolicy.Step(_simulation, Time.time);
        }
    }
}
