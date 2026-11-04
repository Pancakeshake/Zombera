// CraftedItemsProbe.Swing.cs - swing ownership, the auto-engage gate and the per-swing timeout (P9e).
//
// p6d-cause.md proved the first P6 live run counted a foreign encounter's swings. p9 run 1 repeated it in
// the measured direction: the player's own automatic combat (SquadAutoEngage / an encounter whose current
// attacker is the player) landed on the same zombie the probe measures, so the zombie's health fell by
// more than the probe's counted tick. This partial closes that hole:
//   (a) PlayerInputController._suppressAutoEngageUntilAt is held for the whole run (one reflected field,
//       captured once, restored on every exit path) AND the player's SquadAutoEngage is disabled for the
//       run, so the player cannot auto-attack the measured zombie;
//   (b) every open encounter for the pair is ended on every tick, and the request waits (bounded) for both
//       IsUnitSwinging(player) and IsUnitSwinging(zombie) to clear;
//   (c) a tick is evidence ONLY while the swing is open, its own TryRequestSwing was accepted, the tick names
//       attacker=player defender=zombie, and its EncounterId equals the accepted windup's (the direct route
//       is 0). Every other tick that touches this pair is counted as `foreignTicks` and never contributes;
//   (d) the health delta is read AT the counted tick, so it is the swing's own damage, not a later poll.
//       If it does not equal the counted tick damage the item is inconclusive with the foreign amount raw.
//   (e) a refusal records its reason, and every accepted swing has a deadline derived from its own
//       CombatAttackWindupEvent.SwingSeconds (+ 0.50 s), so a missing tick cannot hang the run.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Systems;

public static partial class CraftedItemsProbe
{
    private const float TimeoutMarginSeconds = 0.50f;      // p6 row 14: > one frame, > the 0.10 s settle
    private const float WaitForClearMaxSeconds = 2.0f;     // bounded wait for both swing clocks
    private const float StandaloneSwingFallbackSeconds = 3.0f;
    private const float PostTickSettleSeconds = 0.10f;
    private const float MinimumSwingSeconds = 0.05f;
    private const string AutoEngageKey =
        "Zombera.Systems.PlayerInputController._suppressAutoEngageUntilAt";

    private sealed class SwingRecord
    {
        public bool Attempted, Accepted, RequestInFlight, Finalised, Discarded, TimedOut;
        public bool SwingingBefore, ZombieSwingingBefore;
        public string Refusal = "";
        public float RequestedAt, Deadline, SwingSeconds, ResolvedAt;
        public float HealthBefore, ZombieStaminaBefore, HealthAtTick;
        public int Ticks, EncounterId = int.MinValue;
        public string AttackStyle = "";
        public bool WindupSeen, HealthAtTickSet;
        public float TickDamageSum;
        public CombatTickResolvedEvent Tick;
    }

    private static PlayerInputController _input;
    private static FieldInfo _autoEngageField;
    private static bool _autoEngageCaptured, _autoEngageWasCaptured, _autoEngageRestored, _busSubscribed;
    private static float _autoEngageSaved;
    private static SwingRecord _swing;
    private static float _waitStartedAt;
    private static int _foreignTicks, _swingTimeouts, _foreignPlayerTicks, _foreignZombieTicks;
    private static float _foreignDamage;
    private static bool _playerAutoCombatOff, _playerAutoCombatWasOff, _playerAutoCombatRestored, _autoCombatReadBackDone;

    /// <summary>One player component as found before the run; the component reference stays for the read-back.</summary>
    private sealed class AutoCombatRecord
    {
        public SquadAutoEngage Component;
        public string Name = "";
        public int InstanceId;
        public bool EnabledBefore;
        public bool DisabledByProbe;
    }

    /// <summary>Raw report row: the pre-run value and the value read back from the live component.</summary>
    private sealed class AutoCombatReadback
    {
        public string Component = "", EnabledBefore = "missing", EnabledAfter = "missing", State = "missing";
        public int InstanceId;
        public bool DisabledByProbe;
    }

    // Never cleared by the restore: it is the list the report reads back after the restore ran.
    private static readonly List<AutoCombatRecord> PlayerAutoCombat = new List<AutoCombatRecord>(2);
    private static readonly List<AutoCombatReadback> AutoCombatReadbacks = new List<AutoCombatReadback>(2);
    private static readonly List<string> Refusals = new List<string>(8);

    /// <summary>Capture the pre-run suppression value before this probe writes it.</summary>
    private static void CaptureAutoEngage()
    {
        if (_autoEngageCaptured || _autoEngageField == null || _input == null) return;
        _autoEngageSaved = (float)_autoEngageField.GetValue(_input);
        _autoEngageCaptured = true;
        _autoEngageWasCaptured = true;
        _autoEngageRestored = false;
    }

    /// <summary>Hold auto-engage shut for the whole run; asserted again every tick so it cannot lapse.</summary>
    private static void SuppressAutoEngage()
    {
        if (_autoEngageField == null || _input == null) return;
        _autoEngageField.SetValue(_input, Time.time + MaxRunSeconds + 60f);
    }

    /// <summary>Put the captured value back on every exit path (Collect/Stop/finish/timeout/ExitingPlayMode).</summary>
    private static void RestoreAutoEngage()
    {
        if (!_autoEngageCaptured) return;
        if (_autoEngageField != null && _input != null) _autoEngageField.SetValue(_input, _autoEngageSaved);
        _autoEngageCaptured = false;
        _autoEngageRestored = true;
    }

    /// <summary>
    ///     Stop the player's own auto-combat for the run. SquadAutoEngageBootstrap attaches it to the player
    ///     too (SquadAutoEngageBootstrap.cs:24-26,136), and its Engage calls UnitCombat.Attack
    ///     (SquadAutoEngage.cs:307), which reaches TryRequestDirectSwing for the player (UnitCombat.cs:154-168).
    ///     That is a player-owned hit on the same zombie and is invisible to the auto-engage field.
    ///     EVERY component found is recorded with its pre-run `enabled`, not only the ones switched off.
    /// </summary>
    private static void DisablePlayerAutoCombat()
    {
        if (_player == null || _playerAutoCombatOff) return;
        PlayerAutoCombat.Clear();
        var brains = _player.GetComponents<SquadAutoEngage>();
        for (var i = 0; i < brains.Length; i++)
        {
            var brain = brains[i];
            if (brain == null) continue;
            var record = new AutoCombatRecord
            {
                Component = brain,
                Name = brain.GetType().Name,
                InstanceId = brain.GetInstanceID(),
                EnabledBefore = brain.enabled
            };
            PlayerAutoCombat.Add(record);
            if (!brain.enabled) continue;
            brain.enabled = false;
            record.DisabledByProbe = true;
        }
        _playerAutoCombatOff = true;
        _playerAutoCombatWasOff = true;
        _playerAutoCombatRestored = false;
        _autoCombatReadBackDone = false;
    }

    /// <summary>Every exit path: re-enable exactly the player auto-combat components this probe disabled.</summary>
    private static void RestorePlayerAutoCombat()
    {
        for (var i = 0; i < PlayerAutoCombat.Count; i++)
        {
            var record = PlayerAutoCombat[i];
            if (record.DisabledByProbe && record.Component != null) record.Component.enabled = true;
        }
        _playerAutoCombatOff = false;
        _playerAutoCombatRestored = true;
    }

    /// <summary>
    ///     Restore first, then read the LIVE component. A destroyed component (Unity null) reads "destroyed";
    ///     a read with no player left reads "missing" - neither is ever reported as restored.
    /// </summary>
    private static void EnsurePlayerAutoCombatReadBack()
    {
        if (_playerAutoCombatWasOff || _playerAutoCombatOff) RestorePlayerAutoCombat();
        AutoCombatReadbacks.Clear();
        for (var i = 0; i < PlayerAutoCombat.Count; i++)
        {
            var record = PlayerAutoCombat[i];
            var read = new AutoCombatReadback
            {
                Component = record.Name,
                InstanceId = record.InstanceId,
                EnabledBefore = Bool(record.EnabledBefore),
                DisabledByProbe = record.DisabledByProbe
            };
            if (record.Component == null)
            {
                read.EnabledAfter = "destroyed";
                read.State = "destroyed";
            }
            else if (_player == null)
            {
                read.EnabledAfter = "missing";
                read.State = "missing";
            }
            else
            {
                var after = record.Component.enabled;
                read.EnabledAfter = Bool(after);
                read.State = after == record.EnabledBefore ? "restored" : "mismatch";
            }
            AutoCombatReadbacks.Add(read);
        }
        _autoCombatReadBackDone = true;
    }

    /// <summary>Whichever path writes last carries this summary in its own return/report.</summary>
    private static string AutoCombatReadBackSummary()
    {
        var restored = 0;
        var mismatch = 0;
        var destroyed = 0;
        var missing = 0;
        for (var i = 0; i < AutoCombatReadbacks.Count; i++)
        {
            switch (AutoCombatReadbacks[i].State)
            {
                case "restored": restored++; break;
                case "mismatch": mismatch++; break;
                case "destroyed": destroyed++; break;
                default: missing++; break;
            }
        }
        return "found=" + PlayerAutoCombat.Count + " restored=" + restored + " mismatch=" + mismatch +
               " destroyed=" + destroyed + " missing=" + missing +
               " readBack=" + Bool(_autoCombatReadBackDone);
    }

    /// <summary>Called from the primary Preflight after the manifest loop; validates the one reflected field.</summary>
    private static void ResolveAutoEngageField(List<string> missing)
    {
        _autoEngageField = null;
        if (Resolved.TryGetValue(AutoEngageKey, out var resolved) && resolved is FieldInfo field &&
            field.FieldType == typeof(float))
        {
            _autoEngageField = field;
            return;
        }
        if (!missing.Contains(AutoEngageKey)) missing.Add(AutoEngageKey + " (float field)");
    }

    private static void ResetSwingState()
    {
        _swing = null;
        _waitStartedAt = 0f;
        _foreignTicks = 0;
        _swingTimeouts = 0;
        _foreignPlayerTicks = 0;
        _foreignZombieTicks = 0;
        _foreignDamage = 0f;
        Refusals.Clear();
    }

    private static void SubscribeCombat()
    {
        if (_busSubscribed) return;
        var bus = CoreEventBus.Instance;
        if (bus == null) return; // Start refuses before recording; this is belt-and-braces
        bus.Subscribe<CombatAttackWindupEvent>(OnWindup);
        bus.Subscribe<CombatTickResolvedEvent>(OnResolved);
        _busSubscribed = true;
    }

    private static void UnsubscribeCombat()
    {
        if (!_busSubscribed) return;
        var bus = CoreEventBus.Instance;
        if (bus != null)
        {
            bus.Unsubscribe<CombatAttackWindupEvent>(OnWindup);
            bus.Unsubscribe<CombatTickResolvedEvent>(OnResolved);
        }
        _busSubscribed = false;
    }

    /// <summary>The accepted swing's own length and route set the deadline and the tick-ownership key.</summary>
    private static void OnWindup(CombatAttackWindupEvent e)
    {
        if (!_recording || _swing == null || _swing.Finalised) return;
        if (e.Attacker != _player || e.Defender != _zombie) return;
        if (!_swing.RequestInFlight && !_swing.Accepted) return;
        _swing.WindupSeen = true;
        _swing.EncounterId = e.EncounterId; // 0 = direct route (our TryRequestSwing); >0 = encounter
        _swing.AttackStyle = e.AttackStyle.ToString();
        _swing.SwingSeconds = e.SwingSeconds;
        _swing.Deadline = _swing.RequestedAt + Mathf.Max(MinimumSwingSeconds, e.SwingSeconds) + TimeoutMarginSeconds;
    }

    /// <summary>
    ///     Only a tick naming attacker=player, defender=zombie while this swing is open, accepted,
    ///     unfinalised AND on the same route (same EncounterId) is evidence. Every other tick that touches
    ///     this pair is FOREIGN and counted; ticks about units with no part in the measurement are ignored.
    /// </summary>
    private static void OnResolved(CombatTickResolvedEvent e)
    {
        if (!_recording) return;
        var attackerId = e.Attacker != null ? e.Attacker.GetInstanceID() : 0;
        var defenderId = e.Defender != null ? e.Defender.GetInstanceID() : 0;
        var playerId = _player != null ? _player.GetInstanceID() : 0;
        var zombieId = _zombie != null ? _zombie.GetInstanceID() : 0;
        if (_swing != null && _swing.Accepted && _swing.WindupSeen &&
            P9SwingGate.IsOwnTick(true, _swing.Finalised, _swing.EncounterId, e.EncounterId,
                playerId, attackerId, zombieId, defenderId))
        {
            if (_swing.Ticks == 0)
            {
                _swing.ResolvedAt = Time.time;
                // ApplyResolvedDamage ran before this publish (Resolution.cs:353 then :324), so this read is
                // this tick's damage, not a later poll that a foreign swing could pollute.
                _swing.HealthAtTick = _zombie.Health != null ? _zombie.Health.CurrentHealth : 0f;
                _swing.HealthAtTickSet = true;
            }
            _swing.Ticks++;
            _swing.TickDamageSum += e.Damage;
            _swing.Tick = e;
            return;
        }
        if (attackerId == playerId || defenderId == playerId || attackerId == zombieId || defenderId == zombieId)
        {
            _foreignTicks++;
            _foreignDamage += e.Damage;
            if (attackerId == playerId && defenderId == zombieId) _foreignPlayerTicks++;
            else if (attackerId == zombieId) _foreignZombieTicks++;
        }
    }

    /// <summary>End any encounter for both units through the manager's public path (p6d), every tick.</summary>
    private static void EndOpenEncounters()
    {
        if (_manager == null) return;
        if (_zombie != null) _manager.TryDisengageUnit(_zombie, "p9-probe-swing-reset");
        if (_player != null) _manager.TryDisengageUnit(_player, "p9-probe-swing-reset");
    }

    /// <summary>
    ///     True while a bounded wait is still running. A clock that never clears is a probe setup failure:
    ///     it is recorded as a refusal (counted, never evidence) after WaitForClearMaxSeconds.
    /// </summary>
    private static bool SwingClockBusy(float now)
    {
        if (_manager == null) return false;
        var playerSwinging = _manager.IsUnitSwinging(_player);
        var zombieSwinging = _manager.IsUnitSwinging(_zombie);
        if (!playerSwinging && !zombieSwinging) { _waitStartedAt = 0f; return false; }
        if (_waitStartedAt <= 0f) _waitStartedAt = now;
        if (now - _waitStartedAt < WaitForClearMaxSeconds) { _nextActionAt = now + 0.05f; return true; }
        _waitStartedAt = 0f;
        var result = Results[Results.Count - 1];
        result.Requests++;
        _requestFailures++;
        result.RequestRefusal = "swing-clock-never-cleared(player=" + Bool(playerSwinging) +
                               ",zombie=" + Bool(zombieSwinging) + ",waited=" + F(WaitForClearMaxSeconds) + "s)";
        RecordRefusal(result.RequestRefusal);
        _nextActionAt = now + RequestGapSeconds;
        return true;
    }

    private static void RequestSwing(ItemResult result)
    {
        // Keep the swing affordable: the manager refuses when stamina is short, and that is setup, not a result.
        if (_player.Stats != null) _player.Stats.RestoreStamina(_player.Stats.MaxStamina, _player.Stats.MaxStamina);
        var record = new SwingRecord
        {
            Attempted = true,
            RequestedAt = Time.time,
            Deadline = Time.time + StandaloneSwingFallbackSeconds,
            HealthBefore = _zombie.Health != null ? _zombie.Health.CurrentHealth : 0f,
            ZombieStaminaBefore = _zombie.Stats != null ? _zombie.Stats.Stamina : -1f
        };
        _swing = record;
        result.Requests++;
        result.HealthAtRequest = record.HealthBefore;
        result.PlayerInEncounterBefore = _manager.IsUnitInEncounter(_player);
        result.ZombieInEncounterBefore = _manager.IsUnitInEncounter(_zombie);
        record.SwingingBefore = _manager.IsUnitSwinging(_player);
        record.ZombieSwingingBefore = _manager.IsUnitSwinging(_zombie);
        record.RequestInFlight = true;
        record.Accepted = _manager.TryRequestSwing(_player, _zombie);
        record.RequestInFlight = false;
        if (record.Accepted) return;

        _requestFailures++;
        record.Refusal = RefusalReason(record);
        record.Finalised = true;
        record.Discarded = true;
        result.RequestRefusal = record.Refusal;
        RecordRefusal(record.Refusal);
        _nextActionAt = Time.time + RequestGapSeconds;
    }

    /// <summary>Names the refusal gate from the public signals (same shape as p6 row 15).</summary>
    private static string RefusalReason(SwingRecord record)
    {
        if (_manager == null) return "no-manager";
        if (_player == null || !_player.IsAlive) return "attacker-dead";
        if (_zombie == null || !_zombie.IsAlive) return "defender-dead";
        var swinging = record.SwingingBefore || _manager.IsUnitSwinging(_player);
        var permitted = CombatPermission.CanAttack(_player, _zombie);
        if (swinging) return "swing-clock";
        if (!permitted) return "permission";
        var stamina = _player.Stats != null ? _player.Stats.Stamina : -1f;
        return "stamina-or-other(playerStamina=" + F(stamina) + ")";
    }

    /// <summary>
    ///     The counted tick arrived: the health delta is the at-tick read minus the request read, so it is
    ///     the swing's own damage. It must equal the tick damage; a mismatch is reported raw as foreign,
    ///     never turned into an item result.
    /// </summary>
    private static void FinaliseSwing(ItemResult result, float now)
    {
        var record = _swing;
        record.Finalised = true;
        result.Ticks += record.Ticks;
        var healthAtTick = record.HealthAtTickSet ? record.HealthAtTick :
            (_zombie.Health != null ? _zombie.Health.CurrentHealth : 0f);
        var delta = record.HealthBefore - healthAtTick;
        result.HealthAtTick = healthAtTick;
        result.TickDamage = record.TickDamageSum;
        result.HealthDelta = delta;
        result.Damage = delta > 0f ? delta : 0f;
        result.ZombieHealthAfter = healthAtTick;
        result.WindupEncounterId = record.EncounterId;
        result.WindupAttackStyle = record.AttackStyle;
        result.DamageMatchesTick = record.Ticks > 0 && P9SwingGate.HealthMatchesTick(delta, record.TickDamageSum);
        result.ForeignDamage = Mathf.Max(0f, delta - record.TickDamageSum);
        result.Landed = result.DamageMatchesTick && delta > 1e-4f;
        if (!result.DamageMatchesTick)
        {
            result.Status = "inconclusive";
            result.Why = "health delta " + F(delta) + " != counted tick damage " + F(record.TickDamageSum) +
                        " (foreign=" + F(result.ForeignDamage) + ", encounterId=" + record.EncounterId + ")";
            Gaps.Add(result.ItemId + ": " + result.Why);
            AdvanceItem(result);
            return;
        }
        result.Status = "recorded";
        if (result.Landed)
        {
            result.Why = "";
            AdvanceItem(result);
            return;
        }
        result.Why = "own tick did not damage (tickDamage=" + F(record.TickDamageSum) +
                     ", healthDelta=" + F(delta) + ")";
        _nextActionAt = now + RequestGapSeconds;
    }

    private static void TimeoutSwing(float now)
    {
        var record = _swing;
        record.TimedOut = true;
        record.Finalised = true;
        record.Discarded = true;
        _swingTimeouts++;
        Gaps.Add("swing timeout after " + F(now - record.RequestedAt) + "s (swing " + F(record.SwingSeconds) +
                 "s + " + F(TimeoutMarginSeconds) + "s margin); discarded, attempt counted");
        _nextActionAt = now + RequestGapSeconds;
    }

    private static void RecordRefusal(string reason)
    {
        if (Refusals.Count < 8) Refusals.Add(reason);
    }
}
