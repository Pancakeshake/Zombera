// TurningRulesHost.cs — the lab-side host for the real turning layer. Two separate rules are wired here,
// because the live game uses them in two different places:
//
//   * the population host (OutbreakStep.BeginTick) asks IOutbreakSeedingPolicy how many people collapse
//     today and which exposed person in a cell is drawn. The shipped DefaultOutbreakSeedingPolicy is an
//     exact copy of CollapseBudget/CollapsePicker; TurningSeedingPolicy replaces that copy with the real
//     linked types (OutbreakCollapseDirector.Tick calls exactly the same three methods).
//   * DeathTurnService.Tick queues a collapsed body and lets it rise 5-30 s later, under
//     OutbreakGate.AllowsSpawning. TurnHost owns the same TurnScheduler and TurnRules calls. The sandbox
//     cannot call DeathTurnService (a MonoBehaviour), and OutbreakStep's own Collapsed->Turned transition
//     is private, so the queue's due time is written into the product's Store.RiseAt: the real rule
//     decides WHEN, the product state machine performs the rise, including its death-after-turn chance.
//
// Everything here is inert unless --rules turning is passed, so the seed-1 golden is unchanged.

using System.Collections.Generic;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    /// <summary>
    ///     Adapts the linked <see cref="CollapseBudget" /> / <see cref="CollapsePicker" /> to the seam the
    ///     population model already exposes. Every cell candidate is eligible, weight 1 and in list order —
    ///     the same call shape the shipped default policy documents.
    /// </summary>
    internal sealed class TurningSeedingPolicy : IOutbreakSeedingPolicy
    {
        private readonly List<CollapseCandidateData> _candidates = new(64);

        public float FractionForPhase(OutbreakPhase phase, float incipient, float escalating, float saturated)
        {
            return CollapseBudget.FractionForPhase(phase, incipient, escalating, saturated);
        }

        public int Owed(int liveCandidates, float fractionPerDay, float spawnRateMultiplier,
            float elapsedDayFraction, int doneToday)
        {
            return CollapseBudget.Owed(liveCandidates, fractionPerDay, spawnRateMultiplier,
                elapsedDayFraction, doneToday);
        }

        public int PickCellCandidate(int candidateCount, int currentPhase, double roll01)
        {
            if (candidateCount <= 0) return -1;

            _candidates.Clear();
            for (var i = 0; i < candidateCount; i++)
                _candidates.Add(new CollapseCandidateData(i, 1f, 0, false, false, false, false, 0f));

            // The live director passes the real phase and the real player distance; a cell list has neither
            // a player nor a per-person subtree, so the phase gate and 0 m are the honest equivalents.
            return CollapsePicker.Pick(_candidates, currentPhase, false, 0f, roll01);
        }
    }

    /// <summary>
    ///     Per-city turn queue: the linked <see cref="TurnScheduler" /> driven by the linked
    ///     <see cref="TurnRules" /> delay, with the same 5-30 s window DeathTurnService ships.
    /// </summary>
    internal sealed class TurnHost
    {
        public const float MinTurnDelaySeconds = 5f;
        public const float MaxTurnDelaySeconds = 30f;

        private readonly TurnScheduler _scheduler = new(256);
        private readonly List<PendingTurn> _due = new(64);
        private readonly bool[] _alreadyTurned;
        private readonly int _sessionSeed;
        private readonly string _cityId;

        public TurnHost(string cityId, int personCount, int sessionSeed)
        {
            _cityId = cityId;
            _sessionSeed = sessionSeed;
            _alreadyTurned = new bool[personCount];
        }

        public int Pending => _scheduler.Count;

        /// <summary>
        ///     After a world step, queue every record that just entered <see cref="PersonState.Collapsed" />
        ///     and stamp the linked rule's due time onto the record. Returns how many were queued.
        /// </summary>
        public int ObserveCollapses(PopulationStore store, int[] previousState, float nowSeconds)
        {
            var queued = 0;
            for (var person = 0; person < store.PersonCount; person++)
            {
                var state = store.State[person];
                if (state != (int)PersonState.Collapsed)
                {
                    previousState[person] = state;
                    continue;
                }

                if (previousState[person] == (int)PersonState.Collapsed)
                {
                    previousState[person] = state;
                    continue;
                }

                previousState[person] = state;
                if (!TurnRules.RoleTurns(UnitRole.Survivor, false)) continue;
                if (!TurnRules.CanTurn(headDestroyed: false, _alreadyTurned[person])) continue;

                var unitId = _cityId + ":person-" + store.PersonId[person];
                var delay = TurnRules.DelaySeconds(unitId, _sessionSeed, MinTurnDelaySeconds, MaxTurnDelaySeconds);
                var turn = new PendingTurn(unitId, nowSeconds + delay,
                    new Zombera.Sim.SimVec3(store.X[person], 0f, store.Z[person]), 0f, string.Empty,
                    store.PersonId[person]);
                if (!_scheduler.Schedule(turn)) continue;

                // The product state machine rises the record; this is the one writable input it reads.
                store.RiseAt[person] = nowSeconds + delay;
                queued++;
            }

            return queued;
        }

        /// <summary>Collects due turns at the 0.25 s tick, exactly as DeathTurnService.Tick does.</summary>
        public int CollectDue(float nowSeconds, bool gateOpen)
        {
            _due.Clear();
            if (!gateOpen) return 0;
            if (_scheduler.CollectDue(nowSeconds, _due) == 0) return 0;

            for (var i = 0; i < _due.Count; i++)
            {
                var person = _due[i].PersonId;
                if (person >= 0 && person < _alreadyTurned.Length) _alreadyTurned[person] = true;
            }

            return _due.Count;
        }
    }
}
