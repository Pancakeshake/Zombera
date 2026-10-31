// Attack / swing recorder. Two taps:
//   * the direct route is observed at UnitHealth.TakeDamage (the unarmed fallback always applies damage,
//     so every accepted direct attack produces exactly one record);
//   * the encounter route is observed at CombatTickResolvedEvent, which is raised once per resolved
//     exchange whether it hits or misses.
// Every windup (CombatAttackWindupEvent) is a swing start for its attacker.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;

namespace Zombera.OfflineCombat
{
    public enum AttackRoute
    {
        Direct,
        Encounter
    }

    public readonly struct RecordedAttack
    {
        public readonly int Frame;
        public readonly float Time;
        public readonly float ScaledDelta;
        public readonly Unit Attacker;
        public readonly Unit Defender;
        public readonly AttackRoute Route;
        public readonly int EncounterId;

        public RecordedAttack(int frame, float time, float scaledDelta, Unit attacker, Unit defender,
            AttackRoute route, int encounterId)
        {
            Frame = frame;
            Time = time;
            ScaledDelta = scaledDelta;
            Attacker = attacker;
            Defender = defender;
            Route = route;
            EncounterId = encounterId;
        }
    }

    public readonly struct RecordedSwing
    {
        public readonly int Frame;
        public readonly float Time;
        public readonly Unit Attacker;
        public readonly int EncounterId;
        public readonly float SwingSeconds;
        public readonly float HitAtSeconds;
        public readonly CombatAttackStyle AttackStyle;

        public RecordedSwing(int frame, float time, Unit attacker, int encounterId, float swingSeconds,
            float hitAtSeconds, CombatAttackStyle attackStyle)
        {
            Frame = frame;
            Time = time;
            Attacker = attacker;
            EncounterId = encounterId;
            SwingSeconds = swingSeconds;
            HitAtSeconds = hitAtSeconds;
            AttackStyle = attackStyle;
        }
    }

    public static class CombatRecorder
    {
        private static readonly Dictionary<GameObject, Unit> UnitsByObject = new();
        private static readonly Dictionary<Unit, UnitKind> Kinds = new();

        public static readonly List<RecordedAttack> Attacks = new();
        public static readonly List<RecordedSwing> Swings = new();
        public static readonly List<int> StartedEncounters = new();
        public static readonly List<int> EndedEncounters = new();

        /// <summary>Ambient route of the call the driver is making right now.</summary>
        public static AttackRoute Route = AttackRoute.Direct;

        public static void Begin(IEnumerable<Unit> units)
        {
            Attacks.Clear();
            Swings.Clear();
            StartedEncounters.Clear();
            EndedEncounters.Clear();
            UnitsByObject.Clear();
            Route = AttackRoute.Direct;

            foreach (var unit in units)
            {
                UnitsByObject[unit.gameObject] = unit;
                unit.Health.Owner = unit;
            }
        }

        public static void RegisterKind(Unit unit, UnitKind kind)
        {
            Kinds[unit] = kind;
        }

        public static UnitKind KindOf(Unit unit)
        {
            return Kinds.TryGetValue(unit, out var kind) ? kind : UnitKind.Survivor;
        }

        public static Unit UnitOf(GameObject source)
        {
            if (source == null) return null;
            return UnitsByObject.TryGetValue(source, out var unit) ? unit : null;
        }

        public static void OnDamage(UnitHealth health, GameObject source)
        {
            if (Route != AttackRoute.Direct) return;

            var attacker = UnitOf(source);
            var clock = SimClockHost.Current;
            Attacks.Add(new RecordedAttack(clock.FrameCount, clock.Time, clock.DeltaTime, attacker, health?.Owner,
                AttackRoute.Direct, 0));
        }

        public static void OnTickResolved(CombatTickResolvedEvent resolved)
        {
            // Encounter 0 is the manager's direct-route swing (UnitCombat asked for it, the manager resolved it).
            // The ambient recorder route cannot be used here: direct swings resolve inside manager.Update.
            var route = resolved.EncounterId == 0 ? AttackRoute.Direct : AttackRoute.Encounter;
            var clock = SimClockHost.Current;
            Attacks.Add(new RecordedAttack(clock.FrameCount, clock.Time, clock.DeltaTime, resolved.Attacker,
                resolved.Defender, route, resolved.EncounterId));
        }

        public static void OnWindup(CombatAttackWindupEvent windup)
        {
            var clock = SimClockHost.Current;
            Swings.Add(new RecordedSwing(clock.FrameCount, clock.Time, windup.Attacker, windup.EncounterId,
                windup.SwingSeconds, windup.HitAtSeconds, windup.AttackStyle));
        }

        public static void OnEncounterStarted(CombatEncounterStartedEvent started)
        {
            StartedEncounters.Add(started.EncounterId);
        }

        public static void OnEncounterEnded(CombatEncounterEndedEvent ended)
        {
            EndedEncounters.Add(ended.EncounterId);
        }

        public static int AttackCount(Unit unit)
        {
            var count = 0;
            for (var i = 0; i < Attacks.Count; i++)
                if (ReferenceEquals(Attacks[i].Attacker, unit))
                    count++;

            return count;
        }
    }
}
