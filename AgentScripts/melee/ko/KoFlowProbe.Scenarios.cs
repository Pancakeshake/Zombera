// KoFlowProbe.Scenarios.cs - the P7 scenario sequencer and event counters. Every game-state call is the
// real public API; the p7a/p7c-only members (UnitKnockout.Apply/Wake, UnitRestraint, the kill entry) are
// invoked by reflection through KoFlowProbe.Reflection.cs, which lists and preflights them. New phases:
// zombie (limit 13), panel (14), loot refusal, then the one-fall/one-get-up pose sampling.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;

public static partial class KoFlowProbe
{
    private static void RunScenario(float now)
    {
        if (now < _next) return;
        switch (_phase)
        {
            case "subjects": TickSubjects(); break;
            case "select": BeginKnockout(); break;
            case "out": MeasureOut(); break;
            case "wake": MeasureWake(); break;
            case "tie": BeginTie(); break;
            case "free": MeasureFree(); break;
            case "kill": BeginKill(); break;
            case "zombie_ko": TickZombieKoPhase(); break;
            case "zombie_tie": TickZombieTiePhase(); break;
            case "panel": TickPanel(); break;
            case "pose": TickPose(); break;
            default: Finish(); break;
        }
    }

    /// <summary>The one real KO entry: CombatEncounterManager.TryResolveMeleeTakedown, never a field write.</summary>
    private static bool KnockOutSubject(Unit unit)
    {
        if (unit == null || _manager == null) return false;
        // UnitKnockout is ADDED by the first KO. Read it before the call only to short-circuit an
        // already-out unit; never treat its absence as a refusal.
        var ko = unit.GetComponent<UnitKnockout>();
        if (ko != null && GetBool(ko, "IsOut")) return true;
        var applied = _manager.TryResolveMeleeTakedown(_player, unit, TakedownKind.Knockout, MeleeClass.Blunt, true);
        ko = unit.GetComponent<UnitKnockout>();   // the takedown adds the component on the first KO
        var outNow = applied && ko != null && GetBool(ko, "IsOut");
        if (outNow) LogKoAnimatorState(unit);
        return outNow;
    }

    /// <summary>
    ///     P7y 4(a): record what the body's Animator reports at the KO. The p7e comment claimed
    ///     hasBoundPlayables is false for every controlled Animator, but that was never measured here;
    ///     this log is the measurement, next to the KO bool the push is supposed to write.
    /// </summary>
    private static void LogKoAnimatorState(Unit unit)
    {
        var animator = unit != null ? unit.GetComponentInChildren<Animator>(true) : null;
        var bound = animator != null ? Bool(animator.hasBoundPlayables) : "noAnimator";
        var controller = animator != null && animator.runtimeAnimatorController != null
            ? animator.runtimeAnimatorController.name
            : "<none>";
        var koBool = animator != null ? Bool(animator.GetBool("KnockedOut")) : "noAnimator";
        Events.Add("KO animator " + NameOf(unit) + ": hasBoundPlayables=" + bound +
                   " controller=" + controller + " knockedOut=" + koBool);
    }

    // 1. KO through the real TryResolveMeleeTakedown (Stealth's outcome supplied as success=true).
    private static void BeginKnockout()
    {
        _phase = "out";
        _next = Time.time + 1.0f;
        if (!EnsureScenarioSubject(ref _survivor, "scenario1 KO"))
        {
            Gaps.Add("scenario1 KO: no live world-spawned survivor to knock out (world had none)");
            return;
        }

        var applied = _manager.TryResolveMeleeTakedown(_player, _survivor, TakedownKind.Knockout,
            MeleeClass.Blunt, true);
        _koOut = _survivor.GetComponent<UnitKnockout>();
        Events.Add("takedown applied=" + Bool(applied) + " isOut=" + Bool(_koOut != null && GetBool(_koOut, "IsOut")));
        if (!applied || _koOut == null || !GetBool(_koOut, "IsOut"))
        {
            Gaps.Add("scenario1 KO: TryResolveMeleeTakedown did not put the survivor out");
            return;
        }
        LogKoAnimatorState(_survivor);

        _orderPositionBefore = _survivor.transform.position.magnitude;
    }

    // 1b. While out: the real controller order is refused/gated, the agent is stopped, and the body
    // does not move. MoveTo is void in this tree, so the gate is read from the controller state.
    private static void MeasureOut()
    {
        _phase = "wake";
        _next = Time.time + 0.8f;
        if (_koOut == null) return;

        var before = _survivor.transform.position;
        var destination = before + new Vector3(2f, 0f, 0f);
        _moveToRefused = GetBool(_survivor.Controller, "IsKnockedOut");
        _survivor.Controller?.MoveTo(destination);
        var agent = _survivor.GetComponent<NavMeshAgent>();
        _agentStopped = agent != null && (!agent.enabled || agent.isStopped || !agent.isOnNavMesh);
        _orderPositionAfter = _survivor.transform.position.magnitude;
        _koPosition = Vector3.Distance(before, _survivor.transform.position);
        Events.Add("out: moveToRefused=" + Bool(_moveToRefused) + " agentStopped=" + Bool(_agentStopped) +
                   " drift=" + F(_koPosition));
        if (!_moveToRefused) Gaps.Add("scenario1 out: controller did not report knocked out");
        if (!_agentStopped) Gaps.Add("scenario1 out: NavMeshAgent was not stopped while knocked out");
        if (_koPosition > 0.25f) Gaps.Add("scenario1 out: body moved " + F(_koPosition) + " m while out");
    }

    // 2. Wake: one KnockoutEnded, and acting is held until the 1.8333334 s get-up clip has passed.
    private static void MeasureWake()
    {
        _phase = "tie";
        _next = Time.time + 2.2f;
        if (_koOut == null) return;

        InvokeVoid(_koOut, "Apply", KoSeconds);   // public seconds parameter; the real 60-180 s does not fit a slot
        InvokeVoid(_koOut, "Wake");             // public Wake(), exactly one KnockoutEnded while alive
        _orderAcceptedBeforeHold = !GetBool(_koOut, "IsGettingUp") && !GetBool(_koOut, "IsOut");
        _survivor.Controller?.MoveTo(_survivor.transform.position + Vector3.forward);
        Events.Add("wake: ended=" + _knockoutEnded + " gettingUp=" + Bool(GetBool(_koOut, "IsGettingUp")) +
                   " beforeHoldAccepted=" + Bool(_orderAcceptedBeforeHold));
        if (_orderAcceptedBeforeHold) Gaps.Add("scenario2 wake: an order was accepted before the get-up hold");
    }

    // 3. Tie through the real UnitRestraint component (p7c-only type: reflected on the live component).
    // Limit 5: the tie is on an UNCONSCIOUS person, so the real takedown runs first and Wake comes after.
    private static void BeginTie()
    {
        _phase = "free";
        _next = Time.time + 1.0f;
        _orderAcceptedAfterHold = _koOut != null && !GetBool(_koOut, "IsGettingUp") && !GetBool(_koOut, "IsOut");
        if (!EnsureScenarioSubject(ref _second, "scenario3 tie"))
        {
            Gaps.Add("scenario3 tie: no second world-spawned human available");
            return;
        }

        if (!KnockOutSubject(_second))
        {
            Gaps.Add("scenario3 tie: TryResolveMeleeTakedown did not put the tie subject out");
            return;
        }
        _koTied = _second.GetComponent<UnitKnockout>();
        if (_koTied == null || !GetBool(_koTied, "IsOut"))
        {
            Gaps.Add("scenario3 tie: the subject is not out, so a tie is not a legal action");
            return;
        }

        var restraint = GetRestraint(_second);
        var tiedBefore = _unitTied;
        var tied = InvokeBool(restraint, "TryTie", _player);
        var tiedDelta = _unitTied - tiedBefore;
        Events.Add("tie applied=" + Bool(tied) + " busDelta=" + tiedDelta + " total=" + _unitTied);
        if (!tied)
        {
            Gaps.Add("scenario3 tie: TryTie refused");
            return;
        }
        if (tiedDelta != 1) Gaps.Add("scenario3 tie: UnitTied bus delta=" + tiedDelta + ", expected exactly 1");

        InvokeVoid(_koTied, "Apply", KoSeconds);
        InvokeVoid(_koTied, "Wake");
        var stillTied = GetBool(restraint, "IsTied");
        // The animator bool is the thing limit 5 talks about; IsOut is a different value (false after Wake).
        var tieAnimator = _second != null ? _second.GetComponentInChildren<Animator>() : null;
        Events.Add("tie after wake: isTied=" + Bool(stillTied) + " isOut=" + Bool(GetBool(_koTied, "IsOut")) +
                   " animatorKnockedOut=" + (tieAnimator != null ? Bool(tieAnimator.GetBool("KnockedOut")) : "noAnimator"));
        if (!stillTied) Gaps.Add("scenario3 tie: the tie did not survive Wake");
    }

    private static void MeasureFree()
    {
        _phase = "kill";
        _next = Time.time + 1.0f;
        if (_second == null) return;
        var restraint = GetRestraint(_second);
        var freedBefore = _unitFreed;
        var freed = InvokeBool(restraint, "TryFree", _player);
        var freedDelta = _unitFreed - freedBefore;
        Events.Add("free applied=" + Bool(freed) + " busDelta=" + freedDelta + " total=" + _unitFreed);
        if (!freed) Gaps.Add("scenario3 free: TryFree refused");
        else if (freedDelta != 1) Gaps.Add("scenario3 free: UnitFreed bus delta=" + freedDelta + ", expected exactly 1");
    }

    // 4. Kill through the real TryKillIncapacitated (reflected: p7c-only on the manager).
    private static void BeginKill()
    {
        _phase = "zombie_ko";
        _next = Time.time + 1.2f;
        if (!EnsureScenarioSubject(ref _third, "scenario4 kill"))
        {
            Gaps.Add("scenario4 kill: no third world-spawned human available");
            BeginZombieKoPhase();
            return;
        }

        _koKilled = _third.GetComponent<UnitKnockout>();
        MarkExpectedKill(_third);
        var ko = _manager.TryResolveMeleeTakedown(_player, _third, TakedownKind.Knockout, MeleeClass.Blunt, true);
        var killed = ko && InvokeBool(_manager, "TryKillIncapacitated", _player, _third);
        ClearExpectedKill();
        Events.Add("kill applied=" + Bool(killed) + " deathEvents=" + _unitDeath +
                   " knockedOutEnded=" + _knockoutEnded);
        if (!killed) Gaps.Add("scenario4 kill: TryKillIncapacitated refused");
        BeginZombieKoPhase();
    }

    private static void Finish()
    {
        _phase = "done";
        Collect();
        Stop();
    }

    private static void OnResolved(CombatTickResolvedEvent e) => OnZombieDamage(e);

    private static void OnKnockoutEnded(KnockoutEnded e)
    {
        _knockoutEnded++;
        if (Events.Count < 24) Events.Add("KnockoutEnded " + NameOf(e.Target));
    }

    // Limit 5/6: count ONLY the real bus events. The probe's own direct TryTie/TryFree return values
    // are not evidence that the game published exactly one event.
    private static void OnUnitTied(UnitTied e)
    {
        _unitTied++;
        if (Events.Count < 24) Events.Add("UnitTied " + NameOf(e.Target));
    }

    private static void OnUnitFreed(UnitFreed e)
    {
        _unitFreed++;
        if (Events.Count < 24) Events.Add("UnitFreed " + NameOf(e.Target) + " by " + NameOf(e.Freer));
    }

    private static void OnDeath(UnitDeathEvent e)
    {
        _unitDeath++;
        OnSubjectDeath(e);
    }
}
