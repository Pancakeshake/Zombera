// PerceptionService — the one witness path: who can see the actor right now, the ledger record, and the Alerted
// reaction. StealthActions, combat witnessing and trespass all funnel through ReportWitnessableAct, which walks
// zombies, human observers and (except for Trespass, which has its own scan) identified street civilians.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        [Header("Witnesses")]
        [SerializeField] [Min(1)] private int _maxWitnessLinecasts = 16;

        /// <summary>
        ///     Records one witnessable act for every observer that can see the actor, marks those observers Alerted on
        ///     the actor and returns how many records were written. Observer visibility already in the awareness table
        ///     is reused; a stale one is recomputed with one budgeted ray.
        ///     TimeSeconds is PerceptionService.GameTime (scaled, frozen while paused).
        /// </summary>
        public int ReportWitnessableAct(Unit actor, WitnessKind kind, Vector3 position, long victimKey)
        {
            return ReportWitnessableAct(actor, kind, position, victimKey, 0f);
        }

        /// <summary>
        ///     As <see cref="ReportWitnessableAct(Unit, WitnessKind, Vector3, long)" />, skipping observers that
        ///     already hold a record of this actor at or after <paramref name="dedupeSince" />. A choke takedown
        ///     reports twice (Start and the 2.5 s Resolved) with the same value, so one act is one record per witness.
        /// </summary>
        public int ReportWitnessableAct(Unit actor, WitnessKind kind, Vector3 position, long victimKey, float dedupeSince)
        {
            return ReportWitnessableAct(actor, kind, position, victimKey, dedupeSince, VictimAwareness.Unknown);
        }

        /// <summary>
        ///     As the 5-argument overload, with what the victim already knew when the act happened. A pickpocket
        ///     passes <see cref="VictimAwareness.Unaware" /> on success and <see cref="VictimAwareness.Noticed" /> on
        ///     failure, so an unaware victim never witnesses its own pocket being picked.
        /// </summary>
        public int ReportWitnessableAct(
            Unit actor,
            WitnessKind kind,
            Vector3 position,
            long victimKey,
            float dedupeSince,
            VictimAwareness victimAwareness)
        {
            if (actor == null || Tuning == null || Awareness == null || Witnesses == null) return 0;
            if (!IsWorldState(CurrentGameState())) return 0;

            var act = new WitnessAct(actor, kind, position, victimKey, dedupeSince, victimAwareness);
            var budget = new PerceptionLinecastBudget(_maxWitnessLinecasts);
            var witnesses = RecordZombieWitnesses(in act, ref budget);
            witnesses += RecordHumanWitnesses(in act, ref budget);
            if (CivilianWitnessRules.ScansOnReport(kind)) witnesses += RecordCivilianWitnesses(in act);
            return witnesses;
        }

        private int RecordZombieWitnesses(in WitnessAct act, ref PerceptionLinecastBudget budget)
        {
            var witnesses = 0;
            for (var i = 0; i < _observers.Count; i++)
            {
                var zombie = _observers[i];
                if (zombie == null) continue;

                var observerUnit = zombie.Unit;
                if (observerUnit == null) continue;

                var sense = WitnessSense.Create(
                    ObserverIdOf(zombie),
                    zombie.DetectionRange,
                    ResolvePerceptionMultiplier(observerUnit.Stats));
                if (TryRecordWitness(observerUnit, in sense, in act, ref budget)) witnesses++;
            }

            return witnesses;
        }

        private int RecordHumanWitnesses(in WitnessAct act, ref PerceptionLinecastBudget budget)
        {
            var witnesses = 0;
            for (var i = 0; i < _humanObservers.Count; i++)
            {
                var observerUnit = _humanObservers[i];
                if (observerUnit == null) continue;

                var sense = WitnessSense.Create(
                    ObserverIdOf(observerUnit),
                    _humanObserverSightRange,
                    HumanPerceptionMultiplier(observerUnit.Stats));
                if (TryRecordWitness(observerUnit, in sense, in act, ref budget)) witnesses++;
            }

            return witnesses;
        }

        /// <summary>Forces one observer straight to Alerted on an actor and raises StateChanged once.</summary>
        public void AlertOn(Unit observer, Unit actor, Vector3 position)
        {
            if (observer == null || actor == null || Awareness == null) return;

            var observerId = ObserverIdOf(observer);
            var actorId = TargetIdOf(actor);
            var before = Awareness.StateOf(observerId, actorId);
            Awareness.RaiseTo(observerId, actorId, 1f, ToPVec2(position));
            RaiseIfStateChanged(observerId, actorId, before);
        }

        /// <summary>Largest current sight visibility any observer holds on <paramref name="target" /> (cheap scan).</summary>
        public float MaxVisibilityOf(Unit target)
        {
            if (target == null || Awareness == null) return 0f;

            var targetId = TargetIdOf(target);
            var max = 0f;
            for (var i = 0; i < Awareness.Count; i++)
            {
                ref var pair = ref Awareness.At(i);
                if (pair.TargetId != targetId || pair.LastVisibility <= max) continue;
                max = pair.LastVisibility;
            }

            return max;
        }

        private bool TryRecordWitness(
            Unit observerUnit,
            in WitnessSense sense,
            in WitnessAct act,
            ref PerceptionLinecastBudget budget)
        {
            var observerKey = WitnessKeyMath.ObserverKey(
                PopulationPersonId.Of(observerUnit),
                observerUnit.gameObject.GetInstanceID());
            if (CivilianWitnessRules.IsUnawareVictim(observerKey, act.VictimKey, act.VictimAwareness))
                return false;
            if (act.DedupeSince > 0f && Witnesses.HasWitnessed(observerKey, act.ActorKey, act.DedupeSince))
                return false;

            var visibility = VisibilityOf(sense.Id, act.Actor);
            if (visibility < Tuning.WitnessMinVisibility)
                visibility = FreshVisibility(observerUnit, in sense, act.Actor, ref budget);
            if (visibility < Tuning.WitnessMinVisibility) return false;

            AddWitnessRecord(observerKey, in act);

            // The witness now knows exactly where the actor is: force Alerted instead of waiting for the meter.
            var before = Awareness.StateOf(sense.Id, act.ActorId);
            Awareness.RaiseTo(sense.Id, act.ActorId, 1f, act.ActorPosition);
            RaiseIfStateChanged(sense.Id, act.ActorId, before);
            return true;
        }

        /// <summary>Writes one ledger record for an observer that already qualified; shared by humans and civilians.</summary>
        private void AddWitnessRecord(long observerKey, in WitnessAct act)
        {
            Witnesses.Add(new WitnessRecord
            {
                ObserverKey = observerKey,
                TargetKey = act.ActorKey,
                Kind = act.Kind,
                TimeSeconds = GameTime,
                X = act.Position.x,
                Z = act.Position.z,
                VictimKey = act.VictimKey
            });
        }

        /// <summary>One budgeted sight evaluation that does not mutate the awareness table.</summary>
        private float FreshVisibility(Unit observerUnit, in WitnessSense sense, Unit actor, ref PerceptionLinecastBudget budget)
        {
            if (!budget.TryConsume()) return 0f;

            var observerPosition = observerUnit.transform.position;
            var targetPosition = actor.transform.position;
            var fullSense = new ObserverSense
            {
                Id = sense.Id,
                Position = ToPVec2(observerPosition),
                FacingYawDegrees = YawDegrees(observerUnit.transform.forward),
                SightRange = Mathf.Max(0.1f, WeatherSightRange(sense.SightRange)),
                PerceptionMultiplier = sense.PerceptionMultiplier,
                HearingMultiplier = 1f
            };

            var exposure = BuildExposure(actor);
            if (SightModel.ConeFactor(in fullSense, exposure.Position, 1f, Tuning) <= 0f) return 0f;

            var transmission = SightTransmission(observerPosition, targetPosition, ref budget);
            return ApplyWeatherFog(SightModel.Visibility(in fullSense, in exposure, transmission, Tuning));
        }

        /// <summary>One act to record, resolved once so every observer check shares the same ids and position.</summary>
        private readonly struct WitnessAct
        {
            public readonly Unit Actor;
            public readonly int ActorId;
            public readonly long ActorKey;
            public readonly WitnessKind Kind;
            public readonly Vector3 Position;
            public readonly long VictimKey;
            public readonly float DedupeSince;
            public readonly VictimAwareness VictimAwareness;
            public readonly PVec2 ActorPosition;

            public WitnessAct(
                Unit actor,
                WitnessKind kind,
                Vector3 position,
                long victimKey,
                float dedupeSince,
                VictimAwareness victimAwareness)
            {
                Actor = actor;
                ActorId = TargetIdOf(actor);
                ActorKey = PerceptionKeys.Unit(ActorId);
                Kind = kind;
                Position = position;
                VictimKey = victimKey;
                DedupeSince = dedupeSince;
                VictimAwareness = victimAwareness;
                ActorPosition = ToPVec2(actor.transform.position);
            }
        }

        /// <summary>Observer data a witness check needs, without building the full core sense twice.</summary>
        private readonly struct WitnessSense
        {
            public readonly int Id;
            public readonly float SightRange;
            public readonly float PerceptionMultiplier;

            private WitnessSense(int id, float sightRange, float perceptionMultiplier)
            {
                Id = id;
                SightRange = sightRange;
                PerceptionMultiplier = perceptionMultiplier;
            }

            public static WitnessSense Create(int id, float sightRange, float perceptionMultiplier)
            {
                return new WitnessSense(id, sightRange, perceptionMultiplier);
            }
        }
    }
}
