// MeleeBlockProbe.Rounds.cs - the P6 round driver: 4 scenarios (control / blocked / parried / break),
// forced through CombatEncounterManager.TryRequestSwing at <= DefaultWindupDistance, the real
// UnitDirectDefense block state, and the events that prove each outcome. Kept out of the primary file
// for the 500-line rule.
//
// P6d (2026-11-01): the first live run proved a foreign encounter was swinging the zombie. Every setup now
// (a) holds PlayerInputController._suppressAutoEngageUntilAt for the whole run, (b) ends every open
// encounter for the zombie and the player through the manager's public TryDisengageUnit before each round,
// (c) waits for IsUnitSwinging(zombie) to be false before requesting, (d) refills the zombie's stamina
// through UnitStats.RegenStamina, and (e) records the refusal reason. A tick on a round whose request was
// refused is FOREIGN: it is counted at the top level and never resolves the round. Every in-flight round
// has a deadline = the windup's SwingSeconds + 0.50 s, so a missing tick cannot hang the run.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Combat.Melee;

public static partial class MeleeBlockProbe
{
    private enum BlockScenario { Control, Blocked, Parried, Break }

    // A round that resolves as MISS is not evidence: the roll happens before ResolveBlockedPart, so the
    // block code was never reached. Discard it and retry the same scenario, bounded so a whole run cannot
    // turn into an unbounded loop. 3 resolved (non-miss) rounds per scenario is still the target.
    private const int RoundsPerScenario = 3;
    private const int MaxAttemptsPerScenario = 10;

    // Deadline = the requested swing's own length + this margin. A zombie swing is 1.50 s (Bite) or
    // 1.80 s (Scratch) per CombatSwingCatalog, contact at 0.45 s, so the tick must land well inside
    // swing + 0.50 s. The margin is five tenths: > one 60 Hz frame, > the 0.10 s post-tick settle.
    private const float TimeoutMarginSeconds = RoundGate.TimeoutMarginSeconds;
    private const float InterRoundGapSeconds = 0.40f;
    private const float PostTickSettleSeconds = 0.10f;
    private const float WaitForClearMaxSeconds = RoundGate.WaitForClearMaxSeconds;
    private const float StandaloneSwingFallbackSeconds = 3.0f;
    // 3 stamina: above the 2/s hold-break floor for the 0.45 s to contact (~0.9 drain) and below the
    // 8-stamina light block cost, so the HIT breaks the block, not the hold.
    private const float BreakStamina = 3f;

    private sealed class RoundRecord
    {
        public BlockScenario Scenario;
        public string Expected;
        public string Observed;
        public string AnimatorState;
        public string ZombieWindupState;
        public string RequestRefusal;
        public bool RequestAccepted;
        public bool RequestAttempted;
        public bool RequestInFlight;
        public bool RequestSwingingBefore;
        public bool Raised;
        public bool Finalised;
        public bool Discarded;
        public bool AttemptSpent = true; // a missing-attacker refusal spends no scenario attempt
        public bool TimedOut;
        public bool Graze;
        public int Attempt;
        public float GrazeIncoming;
        public float RaiseAt;
        public float ResolvedAt;
        public float RequestedAt;
        public float Deadline;
        public float SwingSeconds;
        public float HealthBefore, HealthAfter;
        public float StaminaBefore, StaminaAfter;
        public float ZombieStaminaBefore, ZombieStaminaAfter;
        public int Ticks, BlockedEvents, BreakEvents;
        public int WindupEncounterId = int.MinValue; // 0 = the direct TryRequestSwing route; >0 = an encounter
        public bool Broke, OutOfStamina;
        public CombatTickResolvedEvent Tick;
        public UnitBlockedHitEvent Blocked;
        public float At;
    }

    private static readonly List<RoundRecord> _rounds = new List<RoundRecord>(48);
    private static readonly List<string> _disagreements = new List<string>(8);
    private static readonly int[] _attempts = new int[4];
    private static readonly int[] _resolved = new int[4];
    private static readonly int[] _misses = new int[4];
    private static RoundRecord _round;
    private static int _roundIndex; // resolved (non-miss) rounds so far; drives the scenario rotation
    private static float _waitStartedAt;

    private static List<string> Disagreements => _disagreements;

    private static void StartRounds()
    {
        _rounds.Clear();
        _disagreements.Clear();
        Array.Clear(_attempts, 0, _attempts.Length);
        Array.Clear(_resolved, 0, _resolved.Length);
        Array.Clear(_misses, 0, _misses.Length);
        _roundIndex = 0;
        _round = null;
        _waitStartedAt = 0f;
        ResetAttackerTracking();
        _foreignTicks = 0;
        _roundTimeouts = 0;
        _nextRoundAt = Time.time + 0.3f;
    }

    /// <summary>
    ///     Round-robin from <paramref name="offset" /> over scenarios that still need resolved rounds and
    ///     have attempts left. A capped scenario is skipped, which is what makes it inconclusive.
    /// </summary>
    private static bool TryPickScenario(int offset, out BlockScenario scenario)
    {
        for (var i = 0; i < 4; i++)
        {
            var candidate = (BlockScenario)((offset + i) % 4);
            var index = (int)candidate;
            if (_resolved[index] >= RoundsPerScenario || _attempts[index] >= MaxAttemptsPerScenario) continue;
            scenario = candidate;
            return true;
        }
        scenario = BlockScenario.Control;
        return false;
    }

    /// <summary>
    ///     Setup only: reset the per-attempt state, close every encounter the zombie or player is in, and
    ///     place the pair. Nothing is held and nothing is requested here - the request waits for the
    ///     attacker's swing clock to be free, and the BREAK drain happens immediately before it.
    /// </summary>
    private static void BeginRound(BlockScenario scenario)
    {
        var index = (int)scenario;
        _attempts[index]++;
        var record = new RoundRecord
        {
            Scenario = scenario,
            Expected = ExpectedFor(scenario),
            At = Time.time,
            Attempt = _attempts[index]
        };
        _rounds.Add(record);
        _round = record;

        EndOpenEncounters();
        _anchor.Health.ResetHealthToMax();
        _anchor.Stats.RegenStamina(1000f);
        if (_zombie.Stats != null) _zombie.Stats.RegenStamina(1000f); // public pool refill, not reflection
        HealAttacker(); // public UnitHealth.ResetHealthToMax: the attacker must survive the whole run
        _defense.SetBlockHeld(false);
        record.Raised = false;
        record.RaiseAt = 0f;
        PlaceCombatants();
        record.HealthBefore = _anchor.Health != null ? _anchor.Health.CurrentHealth : 0f;
        record.ZombieStaminaBefore = _zombie.Stats != null ? _zombie.Stats.Stamina : -1f;
    }

    /// <summary>End any encounter for both units through the manager's public path.</summary>
    private static void EndOpenEncounters()
    {
        if (_manager == null) return;
        if (_zombie != null) _manager.TryDisengageUnit(_zombie, "p6-probe-round-reset");
        if (_anchor != null) _manager.TryDisengageUnit(_anchor, "p6-probe-round-reset");
    }

    private static string ExpectedFor(BlockScenario scenario)
    {
        switch (scenario)
        {
            case BlockScenario.Blocked: return "BLOCKED";
            case BlockScenario.Parried: return "PARRIED";
            case BlockScenario.Break: return "BREAK";
            default: return "HIT_OR_GRAZE";
        }
    }

    private static void PlaceCombatants()
    {
        var playerPosition = _arena;
        var zombiePosition = _arena + Vector3.forward * ZombieDistance;
        Warp(_anchor, playerPosition);
        Warp(_zombie, zombiePosition);
        _anchor.transform.forward = (zombiePosition - playerPosition).normalized;
        _zombie.transform.forward = (playerPosition - zombiePosition).normalized;
    }

    private static void TickRounds(float now)
    {
        if (_timedOut) return; // past MaxRunSeconds: stop requesting rounds, keep what already resolved
        DetectAttackerDestruction();
        if (_round == null && now >= _nextRoundAt && !EnsureAttackerAvailable(out var attackerReason))
        {
            _stopReason = attackerReason;
            Collect();
            Stop();
            return;
        }
        if (_round == null)
        {
            if (now < _nextRoundAt) return;
            if (!TryPickScenario(_roundIndex % 4, out var scenario))
            {
                // Every scenario resolved or used its attempts: write the report and end the run here, so
                // the run doesn't sit until MaxRunSeconds and report a false timedOut.
                Collect();
                Stop();
                return;
            }

            // The swing under test must be the probe's own. Wait for the attacker's clock to clear; the
            // wait is bounded, and a round that never gets a free clock is a discarded attempt, not a hang.
            if (_manager != null && _zombie != null && !RoundGate.CanRequest(_manager.IsUnitSwinging(_zombie)))
            {
                if (_waitStartedAt <= 0f) _waitStartedAt = now;
                if (now - _waitStartedAt < WaitForClearMaxSeconds)
                {
                    _nextRoundAt = now + 0.05f;
                    return;
                }
                BeginRound(scenario);
                RefuseRound(_round, "attacker swing clock never cleared within " + F(WaitForClearMaxSeconds) + "s");
                return;
            }

            _waitStartedAt = 0f;
            BeginRound(scenario);
            RequestRoundSwing(_round); // the clock is free; request on this same frame
            return;
        }

        if (!_round.RequestAttempted)
        {
            if (_manager == null || _zombie == null) { RefuseRound(_round, "manager-or-zombie-missing"); return; }
            if (!RoundGate.CanRequest(_manager.IsUnitSwinging(_zombie))) return;
            RequestRoundSwing(_round);
            return;
        }

        if (_round.Scenario == BlockScenario.Parried && !_round.Raised && _round.RaiseAt > 0f && now >= _round.RaiseAt)
        {
            _defense.SetBlockHeld(true); // inside the parry window before contact
            _round.Raised = true;
        }

        if (_round.Ticks > 0 && now >= _round.ResolvedAt + PostTickSettleSeconds && !_round.Finalised)
        {
            FinaliseRound();
            if (!_round.Discarded) _roundIndex++; // a discarded miss/refusal retries the same scenario
            _nextRoundAt = now + InterRoundGapSeconds;
            _round = null;
            return;
        }

        if (RoundGate.TimedOut(now, _round.Deadline, _round.RequestAccepted, _round.Finalised)) TimeoutRound(now);
    }

    /// <summary>Raise/drain exactly at the request, then make the one request whose tick is the evidence.</summary>
    private static void RequestRoundSwing(RoundRecord record)
    {
        record.RequestAttempted = true;
        record.RequestedAt = Time.time;
        record.RequestSwingingBefore = _manager != null && _manager.IsUnitSwinging(_zombie);

        if (record.Scenario == BlockScenario.Blocked)
        {
            _defense.SetBlockHeld(true);
            record.Raised = true;
        }
        else if (record.Scenario == BlockScenario.Break)
        {
            // Held and drained immediately before the request: the 2/s hold drain has only the 0.45 s to
            // contact (~0.9) to spend, so 3 cannot reach the floor and the hit is what breaks the block.
            _defense.SetBlockHeld(true);
            record.Raised = true;
            var drain = Mathf.Max(0f, _anchor.Stats.Stamina - BreakStamina);
            _anchor.Stats.DrainStaminaNoRegenDelay(drain);
        }

        record.StaminaBefore = _anchor.Stats != null ? _anchor.Stats.Stamina : 0f;
        record.ZombieStaminaBefore = _zombie.Stats != null ? _zombie.Stats.Stamina : -1f;
        record.HealthBefore = _anchor.Health != null ? _anchor.Health.CurrentHealth : 0f;
        record.RequestInFlight = true; // the windup is published inside TryRequestSwing, before it returns
        record.RequestAccepted = _manager != null && _manager.TryRequestSwing(_zombie, _anchor);
        record.RequestInFlight = false;
        if (!record.RequestAccepted)
        {
            // A refusal caused by a missing attacker is a run problem, not a scenario attempt: it must not
            // spend one of the bounded attempts, and it is not a request failure for the pass rule.
            record.RequestRefusal = RefusalReason(record);
            if (RoundGate.SpendsAttempt(record.RequestRefusal))
            {
                _requestFailures++;
            }
            else
            {
                _attackerRefusalsUncounted++;
                _attempts[(int)record.Scenario]--;
                record.AttemptSpent = false;
            }
            RefuseRound(record, record.RequestRefusal);
            return;
        }

        record.Deadline = record.RequestedAt + StandaloneSwingFallbackSeconds; // replaced by the windup
    }

    /// <summary>
    ///     Names which of TryRequestSwing's gates fired. Permission is testable with the public
    ///     CombatPermission.CanAttack; the swing clock with the public IsUnitSwinging. The swing stamina
    ///     cost is private, so a non-swinging, permitted refusal is recorded as stamina-or-other with the
    ///     pool that was actually there.
    /// </summary>
    private static string RefusalReason(RoundRecord record)
    {
        if (_manager == null) return "no-manager";
        if (_zombie == null || !_zombie.IsAlive) return "attacker-dead";
        if (_anchor == null || !_anchor.IsAlive) return "defender-dead";
        var swinging = record.RequestSwingingBefore || _manager.IsUnitSwinging(_zombie);
        var permitted = CombatPermission.CanAttack(_zombie, _anchor);
        return RoundGate.Refusal(swinging, permitted, record.ZombieStaminaBefore);
    }

    /// <summary>A refused request is not a round: discard it, count the attempt, never read a tick for it.</summary>
    private static void RefuseRound(RoundRecord record, string reason)
    {
        if (record.Finalised) return;
        record.RequestAttempted = true;
        record.Finalised = true;
        record.Discarded = true;
        record.Observed = "REFUSED";
        record.RequestRefusal = reason;
        record.HealthAfter = _anchor.Health != null ? _anchor.Health.CurrentHealth : 0f;
        record.StaminaAfter = _anchor.Stats != null ? _anchor.Stats.Stamina : 0f;
        record.ZombieStaminaAfter = _zombie != null && _zombie.Stats != null ? _zombie.Stats.Stamina : -1f;
        record.AnimatorState = StateLabel(_anchor.GetComponentInChildren<Animator>());
        _defense.SetBlockHeld(false);
        _nextRoundAt = Time.time + InterRoundGapSeconds;
        _round = null;
    }

    /// <summary>SwingSeconds + 0.50 s elapsed with no tick: discard, count the attempt, retry. No hang.</summary>
    private static void TimeoutRound(float now)
    {
        var record = _round;
        if (record == null || record.Finalised) return;
        _roundTimeouts++;
        record.TimedOut = true;
        record.Finalised = true;
        record.Discarded = true;
        record.Observed = "TIMEOUT";
        record.HealthAfter = _anchor.Health != null ? _anchor.Health.CurrentHealth : 0f;
        record.StaminaAfter = _anchor.Stats != null ? _anchor.Stats.Stamina : 0f;
        record.ZombieStaminaAfter = _zombie != null && _zombie.Stats != null ? _zombie.Stats.Stamina : -1f;
        record.AnimatorState = StateLabel(_anchor.GetComponentInChildren<Animator>());
        _disagreements.Add(Describe(record, "timeout after " + F(now - record.RequestedAt) + "s (swing " +
                                             F(record.SwingSeconds) + "s + " + F(TimeoutMarginSeconds) +
                                             "s margin); discarded, attempt counted"));
        _defense.SetBlockHeld(false);
        _nextRoundAt = now + InterRoundGapSeconds;
        _round = null;
    }

    private static void OnWindup(CombatAttackWindupEvent e)
    {
        if (!_recording || _round == null || e.Attacker != _zombie || e.Defender != _anchor) return;
        _round.ZombieWindupState = StateLabel(e.Attacker != null ? e.Attacker.GetComponentInChildren<Animator>() : null);
        // Only the windup published synchronously inside the probe's own TryRequestSwing is ours. A foreign
        // encounter windup on the same pair also lands here, and letting it overwrite the route id would make
        // the ownership check prove nothing (p9 P9SwingGate).
        if (!_round.RequestInFlight) return;
        _round.WindupEncounterId = e.EncounterId;
        _round.SwingSeconds = e.SwingSeconds;
        _round.Deadline = RoundGate.Deadline(_round.RequestedAt, e.SwingSeconds);
        if (_round.Scenario != BlockScenario.Parried) return;
        // Raise 50 ms before contact: inside the 0.10 s window at Melee 1, not at the same frame.
        _round.RaiseAt = Time.time + Mathf.Max(0.02f, e.HitAtSeconds - 0.05f);
    }

    private static void OnResolved(CombatTickResolvedEvent e)
    {
        if (!_recording || e.Attacker != _zombie || e.Defender != _anchor) return;
        // A tick on a refused, timed-out or closed round is not this round's swing. Count it at the top
        // level and never let it resolve the round - that is exactly the first run's failure mode.
        var open = _round != null;
        var accepted = open && _round.RequestAccepted;
        var finalised = open && _round.Finalised;
        if (RoundGate.IsForeignTick(open, accepted, finalised) ||
            RoundGate.IsForeignEncounter(open ? _round.WindupEncounterId : int.MinValue, e.EncounterId))
        {
            _foreignTicks++;
            return;
        }
        if (_round.Ticks == 0) _round.ResolvedAt = Time.time;
        _round.Ticks++;
        _round.Tick = e;
    }

    private static void OnBlockedHit(UnitBlockedHitEvent e)
    {
        if (!_recording || _round == null || e.Attacker != _zombie || e.Defender != _anchor) return;
        if (!_round.RequestAccepted || _round.Finalised) return; // foreign block event
        _round.BlockedEvents++;
        _round.Blocked = e;
    }

    private static void OnBlockBroken(UnitBlockBrokenEvent e)
    {
        if (!_recording || _round == null || e.Unit != _anchor) return;
        if (!_round.RequestAccepted || _round.Finalised) return; // a hold break on a refused round
        _round.BreakEvents++;
        _round.Broke = true;
        _round.OutOfStamina = e.OutOfStamina;
    }

    private static void FinaliseRound()
    {
        if (_round == null || _round.Finalised) return;
        _round.Finalised = true;
        if (_round.Ticks == 0) _round.ResolvedAt = Time.time;
        _round.HealthAfter = _anchor.Health != null ? _anchor.Health.CurrentHealth : 0f;
        _round.StaminaAfter = _anchor.Stats != null ? _anchor.Stats.Stamina : 0f;
        _round.ZombieStaminaAfter = _zombie != null && _zombie.Stats != null ? _zombie.Stats.Stamina : -1f;
        _round.AnimatorState = StateLabel(_anchor.GetComponentInChildren<Animator>());
        _round.Observed = Classify(_round);
        _round.Graze = _round.Ticks > 0 && _round.Tick.IsGraze;

        // A MISS never reached the block code, so it proves nothing about blocking. Discard it, count it
        // per scenario and let the retry reset the state; it is not a disagreement and not a resolved round.
        if (string.Equals(_round.Observed, "MISS", StringComparison.Ordinal))
        {
            _round.Discarded = true;
            _misses[(int)_round.Scenario]++;
            return;
        }

        _resolved[(int)_round.Scenario]++;
        if (!Matches(_round))
            _disagreements.Add(Describe(_round, "outcome " + _round.Observed + " != " + _round.Expected));
        if (_round.Ticks != 1)
            _disagreements.Add(Describe(_round, "ticks=" + _round.Ticks + " (expected 1)"));
        if (!_round.RequestAccepted)
            _disagreements.Add(Describe(_round, "swing request refused"));
        if (_round.BreakEvents > 1)
            _disagreements.Add(Describe(_round, "break events=" + _round.BreakEvents + " (expected <=1)"));
        if (_round.Graze) CheckGraze(_round);
    }

    /// <summary>The control only asks that the same swing not be blocked: a hit or graze both pass.</summary>
    private static bool Matches(RoundRecord record)
    {
        if (record.Scenario == BlockScenario.Control)
            return record.Observed == "HIT" || record.Observed == "GRAZE";
        return string.Equals(record.Observed, record.Expected, StringComparison.Ordinal);
    }

    private static string Classify(RoundRecord record)
    {
        if (record.Broke || record.BreakEvents > 0) return "BREAK";
        if (record.BlockedEvents > 0)
        {
            if (record.BlockedEvents > 1) return "BLOCKED_MULTI";
            return record.Blocked.Parried ? "PARRIED" : "BLOCKED";
        }
        if (record.Ticks == 0) return "NO_RESULT";
        // A graze has DidHit == false (CombatResult: graze dealt damage but is not a clean hit), so
        // IsGraze must be tested first or every graze is recorded as a MISS.
        if (record.Tick.IsGraze) return "GRAZE";
        if (record.Tick.DidHit) return "HIT";
        return "MISS";
    }

    private static string Describe(RoundRecord record, string reason)
    {
        return record.Scenario + "@" + F(record.At) + ": " + reason;
    }
}
#endif
