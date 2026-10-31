// StealthActions — what an act does to the world: noise, alarm, victim alert, XP, witnesses and faction standing.
// One place so a takedown and a pickpocket cannot drift apart in their consequences.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    public static partial class StealthActions
    {
        private static void ApplyTakedownOutcome(
            Unit attacker,
            Unit target,
            in TakedownOutcome outcome,
            Vector3 targetPosition,
            long victimKey,
            float startedAt)
        {
            var witnessKind = outcome.Mode == TakedownMode.Assassinate
                ? WitnessKind.Assassination
                : WitnessKind.Knockout;

            if (outcome.NoiseRadius > 0f) PublishNoise(targetPosition, outcome.NoiseRadius, attacker, NoiseType.Generic);

            if (!outcome.Success)
            {
                AlertVictim(target, attacker);
                if (outcome.ShoutRadius > 0f) PublishAlarm(target, attacker, targetPosition, outcome.ShoutRadius);
            }

            attacker.Stats?.RecordTakedownAttempt(outcome.Success);

            var perception = PerceptionService.Instance;
            if (perception != null)
                perception.ReportWitnessableAct(attacker, witnessKind, targetPosition, victimKey, startedAt);

            ApplyStanding(target, outcome.StandingDelta);
        }

        private static void ApplyPickpocketOutcome(
            Unit thief,
            Unit victim,
            CivilianProbe? civilian,
            int civilianId,
            int personId,
            in TheftOutcome outcome,
            Vector3 position)
        {
            var witnessKind = WitnessKind.Pickpocket;
            var thiefLevel = SkillLevel(thief, UnitSkillType.Thieving);

            if (outcome.NoiseRadius > 0f) PublishNoise(position, outcome.NoiseRadius, thief, NoiseType.Generic);

            thief.Stats?.RecordThievingAttempt(outcome.Success);

            if (outcome.Success)
            {
                GrantPickpocketLoot(thief, victim, civilianId, personId, thiefLevel, position);
            }
            else
            {
                if (victim != null) AlertVictim(victim, thief);
                if (outcome.ShoutRadius > 0f) PublishAlarm(victim, thief, position, outcome.ShoutRadius);
                FleeCivilian(civilian, civilianId);
            }

            var victimKey = ResolvePickpocketVictimKey(victim, personId);
            var perception = PerceptionService.Instance;
            if (perception != null)
                perception.ReportWitnessableAct(
                    thief,
                    witnessKind,
                    position,
                    victimKey,
                    0f,
                    outcome.Success ? VictimAwareness.Unaware : VictimAwareness.Noticed);

            PublishResolved(thief, victim, civilian?.Id ?? civilianId, personId, StealthActionKind.Pickpocket,
                outcome.Success, position);
        }

        private static long ResolvePickpocketVictimKey(Unit victim, int personId)
        {
            if (victim != null) return ResolveVictimKey(victim);
            return personId >= 0 ? PerceptionKeys.Person(personId) : 0L;
        }

        /// <summary>The victim knows exactly who did it: forced Alerted (and it fires StateChanged once).</summary>
        private static void AlertVictim(Unit victim, Unit actor)
        {
            if (victim == null || actor == null) return;

            var perception = PerceptionService.Instance;
            if (perception != null) perception.AlertOn(victim, actor, actor.transform.position);
        }

        /// <summary>
        ///     The victim's faction takes the standing hit once per act. Applying it per witness would multiply the
        ///     same penalty by the number of people watching, which is not what D5 asked for.
        /// </summary>
        private static void ApplyStanding(Unit victim, int delta)
        {
            if (victim == null || delta == 0) return;

            var factions = FactionManager.Instance;
            if (factions == null) return;

            var factionId = factions.ResolveFactionId(victim);
            if (string.IsNullOrEmpty(factionId)) return;

            factions.AdjustStanding(factionId, delta, "stealth takedown");
        }

        private static void PublishNoise(Vector3 position, float radius, Unit source, NoiseType noiseType)
        {
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = position,
                Radius = radius,
                NoiseType = noiseType,
                Source = source != null ? source.gameObject : null
            });
        }

        /// <summary>AlarmShout event plus the voice noise that carries it to zombies and NPCs.</summary>
        private static void PublishAlarm(Unit shouter, Unit actor, Vector3 position, float radius)
        {
            Publish(new StealthActionEvent
            {
                Actor = shouter,
                Target = actor,
                CivilianId = -1,
                PersonId = -1,
                Kind = StealthActionKind.AlarmShout,
                Phase = StealthActionPhase.Resolved,
                Success = true,
                Position = position
            });
            PublishNoise(position, radius, shouter, NoiseType.Voice);
        }

        private static void FleeCivilian(CivilianProbe? civilian, int civilianId)
        {
            var adapter = _civilianAdapter;
            if (adapter == null) return;

            var id = civilian?.Id ?? civilianId;
            adapter.SetFleeing(id, true);
        }
    }
}
