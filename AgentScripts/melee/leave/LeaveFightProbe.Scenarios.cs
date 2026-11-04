// LeaveFightProbe.Scenarios.cs - the scenario driver. Three independent player repetitions (zombie opens
// at ~1 m, the click's leave, 2.5 s at 0.2 s), one declared no-click negative control with the same setup,
// then three squad repetitions through the selection path. Each repetition records only the raw values
// unity-only.md lists; limits.md is the rule. No pass boolean is produced here or in the report.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Environment;
using Zombera.Systems;

public static partial class LeaveFightProbe
{
    private const int Repetitions = 3;
    private const float SampleSeconds = 2.5f, SampleStep = 0.2f;
    private const float ZombieDistance = 1.0f, MoveDistance = 4f;
    private const float OpenWaitSeconds = 12f, ClickWaitSeconds = 1.0f;
    private const float ArenaMargin = 3f;
    private const int AnchorBearings = 12, SpawnOffsets = 8;
    private static readonly float[] AnchorRings = { 8f, 12f, 16f, 24f, 32f };

    private sealed class Sample
    {
        public float T, Distance, SubjectDisplacement, PlayerDisplacement, ZombieDisplacement, LookWeight;
        public Vector3 SubjectPosition, ZombiePosition, PlayerPosition;
        public bool ZombieInEncounter, PlayerInEncounter, SubjectHasMoveTarget, PlayerHasMoveTarget;
        public string Stance = "notAvailable";
    }

    private sealed class DeathRecord
    {
        public string Unit = "", Source = "";
        public float At;
    }

    /// <summary>
    ///     P8f: every real combat windup/tick that touches the measured subject, raw. The measured route
    ///     (the zombie-opened fight) is deliberately left ON; this records which side acted (attacker,
    ///     defender) and the manager's EncounterId, so an auto-route is named rather than suppressed.
    /// </summary>
    private sealed class RouteRecord
    {
        public float At;
        public string Phase = "";
        public string Attacker = "";
        public string Defender = "";
        public string Route = "";
        public int EncounterId;
        public float Damage;
    }

    private static readonly List<RouteRecord> Routes = new List<RouteRecord>(64);
    private static int _routeEvents, _encounterRouteEvents, _directRouteEvents;

    private sealed class RepRecord
    {
        public int Index;
        public string Subject = "player", Status = "inconclusive", Why = "", Via = "(none)", SpawnApi = "";
        public bool Control, RealClick, ClickAttempted, OpenSeen, Reopened, MoveTargetDropped, FinalHasMoveTarget, MoveTargetAtReopen;
        public string EncounterTarget = "(none)";
        public bool EncounterOnSubject;
        public float OpenAt, ClickAt, DropAt, SubjectDisplacement, PlayerDisplacement, ZombieDisplacement;
        public Vector3 Destination;
        public readonly List<Sample> Samples = new List<Sample>(16);
    }

    private static Unit _subject;
    private static int _playerRep, _controlRep, _squadRep, _subjectHeals;
    private static string _stage = "player", _phase = "idle";
    private static float _phaseAt, _nextSampleAt;
    private static Vector3 _arena, _destination, _clickSubject, _clickPlayer, _clickZombie;
    private static bool _control, _wasInEncounter;
    private static Vector2 _pointer;
    private static RepRecord _current;
    private static readonly List<RepRecord> _reps = new List<RepRecord>(8);

    /// <summary>The single tick the probe runs from; all phases are time-bounded.</summary>
    private static void TickScenario(float now)
    {
        if (string.Equals(_phase, "between", StringComparison.Ordinal))
        {
            if (now < _phaseAt) return;
            if (string.Equals(_stage, "player", StringComparison.Ordinal)) BeginPlayerRepetition();
            else if (string.Equals(_stage, "control", StringComparison.Ordinal)) BeginControlRepetition();
            else BeginSquadRepetition();
            return;
        }
        if (string.Equals(_phase, "wait-open", StringComparison.Ordinal)) { TickWaitOpen(now); return; }
        if (string.Equals(_phase, "click-release", StringComparison.Ordinal))
        {
            if (now < _phaseAt) return;
            QueueMouse(0);
            _phase = "wait-move";
            _phaseAt = now + ClickWaitSeconds;
            return;
        }
        if (string.Equals(_phase, "wait-move", StringComparison.Ordinal))
        {
            if (HasMove(_subject)) { FinishRealClick(now); return; }
            if (now >= _phaseAt) FallbackClick("queued left click did not reach PlayerInputController: HasMoveTarget stayed false for " + F(ClickWaitSeconds) + " s", now);
            return;
        }
        if (string.Equals(_phase, "sample", StringComparison.Ordinal)) TickSample(now);
    }
    private static void BeginPlayerRepetition()
    {
        if (_playerRep >= Repetitions) { _stage = "control"; BeginControlRepetition(); return; }
        _control = false;
        _subject = _player;
        BeginSubjectSetup("player", _player);
    }
    private static void BeginControlRepetition()
    {
        if (_controlRep >= 1) { _stage = "squad"; BeginSquadRepetition(); return; }
        _control = true;
        _subject = _player;
        BeginSubjectSetup("control-no-click", _player);
    }
    private static void BeginSquadRepetition()
    {
        if (_squadRep >= Repetitions) { FinishRun(); return; }
        if (_member == null || !_member.IsAlive)
        {
            // Outside every measured window: the previous squad subject died, so replace it before the
            // next repetition rather than losing the remaining scenarios. The player subject cannot be
            // replaced; its death is recorded and makes the repetition inconclusive.
            if (_ownedSquad != null)
            {
                var old = _ownedSquad.GetComponent<SquadMember>();
                if (old != null && _squad != null) _squad.UnregisterMember(old);
                UnityEngine.Object.DestroyImmediate(_ownedSquad);
                _ownedSquad = null;
            }
            _member = FindSquadMember(UnitManager.Instance) ?? CreateProbeSquadMember(out _squadGap);
            if (_member != null) _subjectReplacements++;
        }
        if (_member == null)
        {
            for (var i = 0; i < Repetitions; i++)
                _reps.Add(new RepRecord
                {
                    Index = _reps.Count, Subject = "squad", Status = "notExercised",
                    Why = "no live non-player unit with a SquadMember component in UnitManager.GetAllActiveUnits"
                });
            _squadRep = Repetitions;
            FinishRun();
            return;
        }
        _control = false;
        _subject = _member;
        BeginSubjectSetup("squad", _member);
    }

    /// <summary>Warp the subject, heal, spawn ONE real zombie ~1 m away, then wait for the zombie's open.</summary>
    private static void BeginSubjectSetup(string subjectName, Unit unit)
    {
        if (unit == null) { AddNotExercised(subjectName, "subject unit missing"); AdvanceRepetition(Time.time); return; }

        var origin = unit.transform.position;
        if (!TryFindArena(origin, out _arena))
        {
            AddNotExercised(subjectName, "no outdoor NavMesh point within 32 m of the subject");
            AdvanceRepetition(Time.time);
            return;
        }

        var record = new RepRecord { Index = _reps.Count, Subject = subjectName, Control = _control, Status = "inconclusive", Why = "setup" };
        _reps.Add(record);
        _current = record;

        if (unit == _player)
        {
            _squad.ClearSelection();
            Warp(_player, _arena);
        }
        else
        {
            Warp(unit, _arena);
            Warp(_player, _arena + new Vector3(2.5f, 0f, 2.5f));
            var member = unit.GetComponent<SquadMember>();
            if (member != null) _squad.SetSelectedMembers(new List<SquadMember> { member });
        }

        // A previous repetition's move target survives Warp; only 0.5 s separates repetitions, so the
        // stale order would make wait-move read HasMove true before any click reached the controller.
        // Every setup (player, control, squad) starts from no move target.
        StopMoveTargets();

        HealPlayerAtSetup();
        if (!SpawnZombie(unit, out var why))
        {
            record.Status = "notExercised";
            record.Why = why;
            FailFastSpawn(why);
            return;
        }

        record.Status = "waiting-open";
        record.Why = "";
        record.SpawnApi = _spawnApi;
        _phase = "wait-open";
        _phaseAt = Time.time;
    }
    private static void TickWaitOpen(float now)
    {
        if (_zombie != null && _manager.IsUnitInEncounter(_zombie))
        {
            _current.OpenSeen = true;
            _current.OpenAt = now;
            // IsUnitInEncounter(zombie) proves the zombie is in SOME fight, not that it opened on the
            // subject. In a squad repetition the player stands ~3.5 m away, so read the encounter's
            // other side and refuse to call it a subject fight unless it is the subject.
            Unit opponent = null;
            try
            {
                opponent = EncounterOpponent(_zombie);
            }
            catch (Exception error)
            {
                _current.Status = "inconclusive";
                _current.Why = "could not read the encounter target: " + error.Message;
                Errors.Add("encounter target: " + error);
                AdvanceRepetition(now);
                return;
            }
            _current.EncounterTarget = NameOf(opponent);
            _current.EncounterOnSubject = opponent == _subject;
            if (!_current.EncounterOnSubject)
            {
                _current.Status = "inconclusive";
                _current.Why = "zombie opened an encounter on '" + NameOf(opponent) + "', not the subject '" +
                               NameOf(_subject) + "'";
                Gaps.Add(_current.Subject + ": " + _current.Why);
                AdvanceRepetition(now);
                return;
            }
            if (_control)
            {
                _destination = ResolveDestination(_subject, _zombie);
                _subject.Controller.MoveTo(_destination);
                _current.Via = "UnitController.MoveTo (no click)";
                BeginSampling(now);
                return;
            }
            if (string.Equals(_current.Subject, "squad", StringComparison.Ordinal)) { BeginSquadOrder(now); return; }
            BeginRealClick(now);
            return;
        }

        if (now - _phaseAt < OpenWaitSeconds) return;
        _current.Status = "notExercised";
        _current.Why = "no zombie-opened encounter (IsUnitInEncounter(zombie) false) within " + F(OpenWaitSeconds) + " s";
        AdvanceRepetition(now);
    }

    /// <summary>The selection path a click reaches: select the member, issue the order, then the p8 helper.</summary>
    private static void BeginSquadOrder(float now)
    {
        _destination = ResolveDestination(_subject, _zombie);
        var member = _subject.GetComponent<SquadMember>();
        var selected = member != null && _squad.SelectedMembers.Count > 0;
        var issued = selected && _squad.TryIssueOrderToSelection(SquadCommandType.Move, _destination);
        if (!issued)
        {
            _current.Status = "notExercised";
            _current.Why = selected
                ? "SquadManager.TryIssueOrderToSelection(Move) returned false"
                : "the squad subject could not be selected through SquadManager.SetSelectedMembers";
            AdvanceRepetition(now);
            return;
        }

        try
        {
            InvokeSelectionDisengage();
        }
        catch (Exception error)
        {
            _current.Status = "inconclusive";
            _current.Why = "reflected selection helper threw: " + error.Message;
            Errors.Add("squad selection helper: " + error);
            AdvanceRepetition(now);
            return;
        }

        _current.Via = "SquadManager.TryIssueOrderToSelection -> PlayerInputController.TryDisengageSelectedMembersForMovement (reflected)";
        _current.RealClick = false;
        BeginSampling(now);
    }

    /// <summary>Attempt the real click: queue the pointer at the destination, then a press and a release.</summary>
    private static void BeginRealClick(float now)
    {
        // The proof is a false -> true transition after the press. A move target left by a previous
        // repetition would make wait-move pass without any click reaching the controller.
        if (HasMove(_subject))
        {
            _current.Status = "inconclusive";
            _current.Why = "subject already had a move target before the press; a real click cannot be proven";
            Gaps.Add(_current.Subject + ": " + _current.Why);
            AdvanceRepetition(now);
            return;
        }
        _destination = ResolveDestination(_subject, _zombie);
        // Attempted is recorded whether or not a click can be queued; a fallback is still an attempt,
        // but it is never reported as a click that reached the controller.
        _current.ClickAttempted = true;
        _clickAttempts++;
        if (!TryQueuePointer(_destination))
        {
            FallbackClick("real click unreachable: no camera/pointer or InputSystem queue unavailable", now);
            return;
        }
        if (!QueueMouse(1))
        {
            FallbackClick("real click unreachable: InputSystem.QueueStateEvent press failed", now);
            return;
        }
        _phase = "click-release";
        _phaseAt = now + 0.12f;
    }
    private static void FinishRealClick(float now)
    {
        _current.RealClick = true;
        _realClicks++;
        _current.Via = "InputSystem.QueueStateEvent (press+release) -> PlayerInputController";
        BeginSampling(now);
    }

    /// <summary>The click's internal disengage entry, by reflection, then MoveTo in the controller's own order.</summary>
    private static void FallbackClick(string why, float now)
    {
        QueueMouse(0);
        _current.RealClick = false;
        Gaps.Add(why);
        _current.Via = "PlayerInputController.HandleDiscreteClickMoveStart (reflected) + UnitController.MoveTo";
        try
        {
            InvokeClickEntry(_destination);
        }
        catch (Exception error)
        {
            _current.Status = "inconclusive";
            _current.Why = "reflected click entry threw: " + error.Message;
            Errors.Add("click entry: " + error);
            AdvanceRepetition(now);
            return;
        }
        _subject.Controller.MoveTo(_destination);
        BeginSampling(now);
    }
    /// <summary>
    ///     The first spawn failure ends the run instead of burning the slot through the remaining
    ///     repetitions: the fault is a setup refusal, not a scenario result. The failed record is already
    ///     in _reps; every remaining planned repetition is padded as notExercised with the same reason.
    /// </summary>
    private static void FailFastSpawn(string why)
    {
        _spawnFault = why;
        Gaps.Add("stopped early after first spawn failure: " + why);
        while (_reps.Count < Repetitions * 2 + 1)
        {
            var subject = _reps.Count < Repetitions ? "player"
                : _reps.Count < Repetitions + 1 ? "control-no-click" : "squad";
            _reps.Add(new RepRecord
            {
                Index = _reps.Count, Subject = subject, Control = subject == "control-no-click",
                Status = "notExercised", Why = "stopped early: first spawn failed (" + why + ")"
            });
        }
        FinishRun();
    }

    /// <summary>True when the subject or the attacker died during this repetition's window.</summary>
    private static bool RecordedDeath()
    {
        for (var i = Deaths.Count - 1; i >= 0; i--)
            if (Deaths[i].At >= _current.ClickAt) return true;
        return false;
    }

    private static void BeginSampling(float now)
    {
        _current.ClickAt = now;
        _current.Destination = _destination;
        _current.Status = "recording";
        _current.Why = "";
        _clickSubject = _subject.transform.position;
        _clickPlayer = _player != null ? _player.transform.position : _clickSubject;
        _clickZombie = _zombie.transform.position;
        _wasInEncounter = false;
        _phase = "sample";
        _phaseAt = now;
        _nextSampleAt = now + SampleStep;
        AddSample(0f, now);
    }
    private static void TickSample(float now)
    {
        while (_current.Samples.Count < 13 && now + 1e-4f >= _nextSampleAt)
        {
            AddSample(_nextSampleAt - _current.ClickAt, now);
            _nextSampleAt += SampleStep;
        }
        if (now - _current.ClickAt >= SampleSeconds)
        {
            AddSample(now - _current.ClickAt, now);
            FinaliseRepetition(now);
        }
    }
    private static void AddSample(float t, float now)
    {
        if (_current == null || _subject == null || _zombie == null) return;
        var sample = new Sample
        {
            T = t,
            SubjectPosition = _subject.transform.position,
            ZombiePosition = _zombie.transform.position,
            PlayerPosition = _player != null ? _player.transform.position : _subject.transform.position
        };
        sample.Distance = Vector3.Distance(sample.SubjectPosition, sample.ZombiePosition);
        sample.SubjectDisplacement = Vector3.Distance(sample.SubjectPosition, _clickSubject);
        sample.PlayerDisplacement = Vector3.Distance(sample.PlayerPosition, _clickPlayer);
        sample.ZombieDisplacement = Vector3.Distance(sample.ZombiePosition, _clickZombie);
        sample.ZombieInEncounter = _manager != null && _manager.IsUnitInEncounter(_zombie);
        sample.PlayerInEncounter = _manager != null && _manager.IsUnitInEncounter(_player);
        sample.SubjectHasMoveTarget = HasMove(_subject);
        sample.PlayerHasMoveTarget = HasMove(_player);
        sample.Stance = StanceOf(_subject);
        sample.LookWeight = LookWeightOf(_subject);
        _current.Samples.Add(sample);

        if (_current.Samples.Count > 1 && sample.ZombieInEncounter && !_wasInEncounter)
        {
            _current.Reopened = true;
            _current.MoveTargetAtReopen = sample.SubjectHasMoveTarget;
        }
        _wasInEncounter = sample.ZombieInEncounter;
        if (!sample.SubjectHasMoveTarget && !_current.MoveTargetDropped)
        {
            _current.MoveTargetDropped = true;
            _current.DropAt = t;
        }
    }
    private static void FinaliseRepetition(float now)
    {
        var last = _current.Samples[_current.Samples.Count - 1];
        _current.SubjectDisplacement = last.SubjectDisplacement;
        _current.PlayerDisplacement = last.PlayerDisplacement;
        _current.ZombieDisplacement = last.ZombieDisplacement;
        _current.FinalHasMoveTarget = last.SubjectHasMoveTarget;
        if (RecordedDeath())
        {
            _current.Status = "inconclusive";
            _current.Why = "a subject or attacker died during the window; the run is not a clean reading";
        }
        else
        {
            _current.Status = "recorded";
            _current.Why = "";
        }
        AdvanceRepetition(now);
    }
    private static void AdvanceRepetition(float now)
    {
        if (_zombieController != null)
        {
            DestroyZombie(_zombieController);
            OwnedZombies.Remove(_zombieController);
        }
        _zombieController = null;
        _zombie = null;
        _current = null;
        if (string.Equals(_stage, "player", StringComparison.Ordinal)) _playerRep++;
        else if (string.Equals(_stage, "control", StringComparison.Ordinal)) _controlRep++;
        else _squadRep++;
        _phase = "between";
        _phaseAt = now + 0.5f;
    }
    private static void AddNotExercised(string subject, string why)
    {
        _reps.Add(new RepRecord { Index = _reps.Count, Subject = subject, Status = "notExercised", Why = why });
        Gaps.Add(subject + ": " + why);
    }
    private static void FinishRun()
    {
        if (_finished) return;
        _finished = true;
        _phase = "idle";
        Collect();
        Stop();
    }
    private static bool HasMove(Unit unit)
    {
        return unit != null && unit.Controller != null && unit.Controller.HasMoveTarget;
    }

    /// <summary>Stop is the controller's authoritative HasMoveTarget=false clear (UnitController.MoveCommands.cs:254).</summary>
    private static void StopMoveTargets()
    {
        if (_subject != null && _subject.Controller != null) _subject.Controller.Stop();
        if (_player != null && _player != _subject && _player.Controller != null) _player.Controller.Stop();
    }
    private static Vector3 ResolveDestination(Unit subject, Unit zombie)
    {
        var direction = subject.transform.position - zombie.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.01f) direction = subject.transform.forward;
        direction.Normalize();
        var raw = subject.transform.position + direction * MoveDistance;
        if (NavMesh.SamplePosition(raw, out var hit, 2f, NavMesh.AllAreas)) return hit.position;
        return raw;
    }

    private static void HealPlayerAtSetup()
    {
        if (_player == null || _player.Health == null || _player.Health.IsDead) return;
        _player.Health.ResetHealthToMax();
    }
    private static bool TryQueuePointer(Vector3 world)
    {
        var camera = Camera.main;
        if (camera == null) return false;
        var screen = camera.WorldToScreenPoint(world);
        if (screen.z <= 0f) return false;
        _pointer = new Vector2(screen.x, screen.y);
        return QueueMouse(0);
    }

    /// <summary>Queue a MouseState event and pump it. 0 = up, 1 = left button down.</summary>
    private static bool QueueMouse(int buttons)
    {
        var mouse = Mouse.current;
        if (mouse == null) return false;
        try
        {
            var state = new MouseState { position = _pointer, buttons = (ushort)Mathf.Clamp(buttons, 0, 1) };
            InputSystem.QueueStateEvent(mouse, state);
            InputSystem.Update();
            return true;
        }
        catch (Exception error)
        {
            Gaps.Add("InputSystem queue/update failed: " + error.Message);
            return false;
        }
    }

    /// <summary>
    ///     Arms a windup the manager actually published. The measured fight is NOT ended or disabled here:
    ///     the click's leave is what has to end it. This only names the route that acted.
    /// </summary>
    private static void OnRouteWindup(CombatAttackWindupEvent e)
    {
        if (!_recording) return;
        RecordRoute("windup", e.Attacker, e.Defender, e.EncounterId, 0f);
    }

    /// <summary>One resolved hit; the EncounterId and both names are raw, whether or not it is the subject's.</summary>
    private static void OnRouteTick(CombatTickResolvedEvent e)
    {
        if (!_recording) return;
        RecordRoute("tick", e.Attacker, e.Defender, e.EncounterId, e.Damage);
    }

    private static void RecordRoute(string kind, Unit attacker, Unit defender, int encounterId, float damage)
    {
        if (_subject == null) return;
        if (attacker != _subject && defender != _subject && attacker != _zombie && defender != _zombie) return;
        _routeEvents++;
        if (encounterId > 0) _encounterRouteEvents++;
        else _directRouteEvents++;
        if (Routes.Count >= 64) return;
        Routes.Add(new RouteRecord
        {
            At = Time.time,
            Phase = _phase + "/" + kind,
            Attacker = NameOf(attacker),
            Defender = NameOf(defender),
            Route = encounterId > 0 ? "encounter" : "direct",
            EncounterId = encounterId,
            Damage = damage
        });
    }

    private static void AppendRoutes(StringBuilder json)
    {
        json.AppendLine("  \"routes\": [{ \"events\": " + _routeEvents + ", \"encounter\": " + _encounterRouteEvents +
                        ", \"direct\": " + _directRouteEvents + ", \"measuredRouteKept\": true, \"list\": [");
        for (var i = 0; i < Routes.Count; i++)
        {
            var r = Routes[i];
            json.AppendLine("    { \"at\": " + F(r.At) + ", \"phase\": \"" + Escape(r.Phase) +
                            "\", \"attacker\": \"" + Escape(r.Attacker) + "\", \"defender\": \"" + Escape(r.Defender) +
                            "\", \"route\": \"" + r.Route + "\", \"encounterId\": " + r.EncounterId +
                            ", \"damage\": " + F(r.Damage) + " }" + (i < Routes.Count - 1 ? "," : ""));
        }
        json.AppendLine("  ] }],");
    }
}
