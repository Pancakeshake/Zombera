// PerceptionService — street civilian witnesses. Crowd civilians are pooled bodies with no Unit, so they write
// person-key witness records through the same budgeted sight model as zombies and humans, but they never get an
// Awareness row and never raise Alerted: a body that is not in the awareness table cannot be ticked, so the only
// per-act cost is one filtered, nearest-first scan with its own linecast budget.
//
// Only an identified civilian (PersonId >= 0) can witness; anonymous fillers are filtered out before any distance
// or sight work. Trespass has its own house scan, so ReportWitnessableAct skips the civilian pass for it and
// TickCivilianTrespass runs the crowd scan once per observer-refresh window instead of per frame.
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private const int CivilianCandidateCapacity = 64;

        [Header("Civilian witnesses")]
        [SerializeField] [Min(1)] private int _maxCivilianWitnessLinecasts = 16;
        [SerializeField] [Min(1)] private int _maxCivilianWitnessRecordsPerAct = CivilianWitnessRules.MaxRecordsPerAct;

        // Reused plain stores, so a scan allocates nothing after the service is initialized.
        private readonly List<CivilianProbe> _civilianProbes = new(CivilianCandidateCapacity);
        private readonly CivilianWitnessPick _civilianPick = new(CivilianCandidateCapacity);
        private readonly CivilianTrespassThrottle _civilianTrespassThrottle =
            new(TrespassThrottleRules.WindowSeconds);

        /// <summary>
        ///     Records one act for every identified civilian that can see the actor, nearest first, up to
        ///     <see cref="_maxCivilianWitnessRecordsPerAct" />. Returns how many records were written; an act
        ///     nobody can see writes nothing. Sight is measured to the actor, and the scan radius is the human
        ///     observer sight range, so a civilian's reach matches a survivor's.
        /// </summary>
        private int RecordCivilianWitnesses(in WitnessAct act)
        {
            var adapter = StealthActions.CivilianAdapter;
            if (adapter == null) return 0;

            var origin = act.Actor.transform.position;
            var sightRange = Mathf.Max(0.1f, WeatherSightRange(_humanObserverSightRange));
            CollectCivilianCandidates(adapter, origin, sightRange);
            var count = _civilianPick.Count;
            if (count == 0) return 0;

            _civilianPick.SortNearestFirst();
            var exposure = BuildExposure(act.Actor);
            var budget = new PerceptionLinecastBudget(_maxCivilianWitnessLinecasts);

            var recorded = 0;
            for (var i = 0; i < count && recorded < _maxCivilianWitnessRecordsPerAct; i++)
            {
                var probe = _civilianProbes[_civilianPick.ProbeIndexAt(i)];
                if (TryRecordCivilian(in probe, in act, in exposure, sightRange, ref budget)) recorded++;
            }

            return recorded;
        }

        /// <summary>Fills the pick with the identified civilians in range and their squared distance to the actor.</summary>
        private void CollectCivilianCandidates(ICivilianStealthAdapter adapter, Vector3 origin, float sightRange)
        {
            adapter.FindCiviliansNear(origin, sightRange, _civilianProbes);
            _civilianPick.Clear();
            for (var i = 0; i < _civilianProbes.Count; i++)
            {
                var probe = _civilianProbes[i];
                _civilianPick.Add(i, probe.PersonId, (probe.Position - origin).sqrMagnitude);
            }
        }

        /// <summary>
        ///     One civilian's record, or false when it could not see the act. The victim's own awareness settles it
        ///     first: an unaware victim witnesses nothing, a noticing one witnesses without a sight check.
        /// </summary>
        private bool TryRecordCivilian(
            in CivilianProbe civilian,
            in WitnessAct act,
            in TargetExposure exposure,
            float sightRange,
            ref PerceptionLinecastBudget budget)
        {
            var observerKey = WitnessKeyMath.ObserverKey(civilian.PersonId, 0);
            if (CivilianWitnessRules.IsUnawareVictim(observerKey, act.VictimKey, act.VictimAwareness)) return false;
            if (act.DedupeSince > 0f && Witnesses.HasWitnessed(observerKey, act.ActorKey, act.DedupeSince)) return false;

            if (!CivilianWitnessRules.IsNoticingVictim(observerKey, act.VictimKey, act.VictimAwareness))
            {
                var visibility = CivilianVisibility(in civilian, in act, in exposure, sightRange, ref budget);
                if (visibility < Tuning.WitnessMinVisibility) return false;
            }

            AddWitnessRecord(observerKey, in act);
            return true;
        }

        /// <summary>
        ///     One budgeted sight evaluation for a civilian body: cone first (free), then the ray budget, then the
        ///     person's Perception multiplier and the occlusion/weather factors.
        /// </summary>
        private float CivilianVisibility(
            in CivilianProbe civilian,
            in WitnessAct act,
            in TargetExposure exposure,
            float sightRange,
            ref PerceptionLinecastBudget budget)
        {
            var sense = new ObserverSense
            {
                Id = 0,
                Position = ToPVec2(civilian.Position),
                FacingYawDegrees = civilian.FacingYaw,
                SightRange = sightRange,
                PerceptionMultiplier = 1f,
                HearingMultiplier = 1f
            };

            if (SightModel.ConeFactor(in sense, exposure.Position, 1f, Tuning) <= 0f) return 0f;
            if (!budget.TryConsume()) return 0f;

            sense.PerceptionMultiplier = PerceptionSkillModel.DetectionMultiplier(
                CivilianPerceptionRules.Resolve(civilian.PersonId, civilian.Id, WorldSeed), Tuning);

            var transmission = SightTransmission(civilian.Position, act.Actor.transform.position, ref budget);
            return ApplyWeatherFog(SightModel.Visibility(in sense, in exposure, transmission, Tuning));
        }

        /// <summary>
        ///     Trespass is scanned here rather than on report: any identified civilian that can see the player inside
        ///     a house that is not player-owned writes one record, and the throttle is written only when one did, so
        ///     a house nobody can see stays scannable next window.
        /// </summary>
        private void TickCivilianTrespass(float now)
        {
            if (!_playerInsideHouse || _playerHouseOwnedByPlayer) return;
            if (Tuning == null || Awareness == null || Witnesses == null) return;
            if (!IsWorldState(CurrentGameState())) return;

            var player = ResolvePlayerOrControlled();
            if (player == null || !player.IsAlive) return;

            var playerId = TargetIdOf(player);
            if (!_civilianTrespassThrottle.MayScan(playerId, _playerHouseId, now)) return;

            var position = player.transform.position;
            var act = new WitnessAct(
                player,
                WitnessKind.Trespass,
                position,
                PerceptionKeys.House(_playerHouseId),
                0f,
                VictimAwareness.Unknown);
            if (RecordCivilianWitnesses(in act) <= 0) return;

            _civilianTrespassThrottle.MarkReported(playerId, _playerHouseId, now);
        }
    }
}
