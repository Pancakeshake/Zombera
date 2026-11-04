// run_script entry: rebuilds the knocked-out pose (KnockedOut / GetUp states and their transitions) in
// Player_Default.controller. That controller is GITIGNORED, so this script - not the asset - is the
// rebuild path for the removed p7d controller hunk.
// Idempotent: every parameter/state/transition is found by identity first, so a second Run changes
// nothing. Saves ONLY that controller with AssetDatabase.SaveAssetIfDirty; never SaveAssets/Refresh.
//   unity command run_script --project-path A:/Zombera --file <path> --entry AddKnockoutPose.DryRun
//   ... --entry AddKnockoutPose.Run
//   ... --entry AddKnockoutPose.Verify
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class AddKnockoutPose
{
    private const string ControllerPath = "Assets/02_Shared/Animations/Players/Player_Default.controller";
    private const string ParameterName = "KnockedOut";
    private const string KnockedOutStateName = "KnockedOut";
    private const string GetUpStateName = "GetUp";
    private const string IsDeadParameter = "IsDead";
    private const string DeathClipGuid = "10351343f42176449bb2664b97ef30db";
    private const string DeathClipName = "Armature|Death01";
    private const string GetUpClipGuid = "6ee1856209acbee41b3518251caa98cc";
    private const string GetUpClipName = "Animation_Arise";
    private const long LocomotionFileId = -4507403297990657931L;

    private static readonly Vector3 KnockedOutPosition = new Vector3(1390f, 2340f, 0f);
    private static readonly Vector3 GetUpPosition = new Vector3(1390f, 2470f, 0f);
    private static readonly TransitionSpec AnyStateToKnockedOutSpec = new TransitionSpec(0.1f, false, 0.75f, false, new[] { ParameterName }, new[] { IsDeadParameter });
    private static readonly TransitionSpec KnockedOutToGetUpSpec = new TransitionSpec(0.15f, false, 0.75f, false, Array.Empty<string>(), new[] { ParameterName });
    private static readonly TransitionSpec KnockedOutToDeathSpec = new TransitionSpec(0.1f, false, 0.75f, false, new[] { IsDeadParameter }, Array.Empty<string>());
    private static readonly TransitionSpec GetUpToLocomotionSpec = new TransitionSpec(0.1f, true, 1f, false, Array.Empty<string>(), Array.Empty<string>());
    private static readonly TransitionSpec GetUpToDeathSpec = new TransitionSpec(0.1f, false, 0.75f, false, new[] { IsDeadParameter }, Array.Empty<string>());

    private sealed class Plan
    {
        public AnimatorController Controller;
        public AnimatorStateMachine Machine;
        public AnimationClip DeathClip, GetUpClip;
        public AnimatorState DeathState, LocomotionState, KnockedOut, GetUp;
        public readonly List<Edge> Edges = new List<Edge>();
        public bool ParameterExists, ParameterIsBool, ParameterDefaultFalse;
        public string LocomotionHow = string.Empty;
        public string Refusal;
    }

    private sealed class Edge
    {
        public string Label;
        public Func<Plan, AnimatorState> Source;
        public Func<Plan, AnimatorState> Destination;
        public TransitionSpec Spec;
        public AnimatorStateTransition Transition;
    }

    private sealed class TransitionSpec
    {
        public readonly float Duration;
        public readonly bool HasExitTime;
        public readonly float ExitTime;
        public readonly bool CanTransitionToSelf;
        public readonly string[] IfTrue;
        public readonly string[] IfFalse;

        public TransitionSpec(float duration, bool hasExitTime, float exitTime, bool canTransitionToSelf, string[] ifTrue, string[] ifFalse)
        {
            Duration = duration;
            HasExitTime = hasExitTime;
            ExitTime = exitTime;
            CanTransitionToSelf = canTransitionToSelf;
            IfTrue = ifTrue;
            IfFalse = ifFalse;
        }
    }

    public static void DryRun()
    {
        var controller = LoadController();
        if (controller == null) return;
        Debug.Log("[AddKnockoutPose] DRY RUN - writes nothing");
        Report(BuildPlan(controller));
    }

    public static void Run()
    {
        var controller = LoadController();
        if (controller == null) return;
        var plan = BuildPlan(controller);
        if (!Report(plan)) return;
        var changed = Apply(plan);
        if (changed)
        {
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
        }
        Debug.Log($"[AddKnockoutPose] OK changed={changed} save={(changed ? ControllerPath : "not needed (already up to date)")}");
    }

    public static void Verify()
    {
        var controller = LoadController();
        if (controller == null) return;
        var plan = BuildPlan(controller);
        Debug.Log($"[AddKnockoutPose] VERIFY {ControllerPath}");
        if (plan.Refusal != null) { Debug.LogError($"[AddKnockoutPose] VERIFY FAIL {plan.Refusal}"); return; }
        var problems = VerifyParameter(plan) + VerifyState(KnockedOutStateName, plan.KnockedOut, plan.DeathClip)
            + VerifyState(GetUpStateName, plan.GetUp, plan.GetUpClip) + VerifyAnyState(plan);
        for (var i = 0; i < plan.Edges.Count; i++) problems += VerifyEdge(plan, plan.Edges[i]);
        problems += VerifySets(plan);
        if (problems == 0)
            Debug.Log($"[AddKnockoutPose] VERIFY PASS parameter='{ParameterName}' states=2 transitions=5 locomotion='{plan.LocomotionState.name}' ({plan.LocomotionHow})");
        else
            Debug.LogError($"[AddKnockoutPose] VERIFY FAIL problems={problems}");
    }

    private static Plan BuildPlan(AnimatorController controller)
    {
        var plan = new Plan { Controller = controller };
        if (controller.layers.Length == 0) { plan.Refusal = "the controller has no layers"; return plan; }
        plan.Machine = controller.layers[0].stateMachine;
        if (plan.Machine == null) { plan.Refusal = "layer 0 has no state machine"; return plan; }

        var parameters = controller.parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name != ParameterName) continue;
            plan.ParameterExists = true;
            plan.ParameterIsBool = parameters[i].type == AnimatorControllerParameterType.Bool;
            plan.ParameterDefaultFalse = !parameters[i].defaultBool;
            if (!plan.ParameterIsBool) { plan.Refusal = $"parameter '{ParameterName}' exists as {parameters[i].type}, not Bool"; return plan; }
        }

        plan.DeathClip = LoadClip(DeathClipGuid, DeathClipName, "death");
        plan.GetUpClip = LoadClip(GetUpClipGuid, GetUpClipName, "get-up");
        if (plan.DeathClip == null || plan.GetUpClip == null) { plan.Refusal = "a required AnimationClip could not be loaded"; return plan; }

        plan.DeathState = ResolveDeathState(plan);
        if (plan.DeathState == null) return plan;

        var states = new List<AnimatorState>();
        CollectStates(plan.Machine, states);
        plan.KnockedOut = FindOrValidateState(plan, states, KnockedOutStateName, plan.DeathClip);
        plan.GetUp = FindOrValidateState(plan, states, GetUpStateName, plan.GetUpClip);
        if (plan.Refusal != null) return plan;

        plan.LocomotionState = ResolveLocomotionState(plan, states);
        if (plan.LocomotionState == null) return plan;

        plan.Edges.Add(NewEdge(plan, "AnyState -> KnockedOut", null, p => p.KnockedOut, AnyStateToKnockedOutSpec, plan.Machine.anyStateTransitions));
        plan.Edges.Add(NewEdge(plan, "KnockedOut -> GetUp", p => p.KnockedOut, p => p.GetUp, KnockedOutToGetUpSpec, null));
        plan.Edges.Add(NewEdge(plan, "KnockedOut -> Death", p => p.KnockedOut, p => p.DeathState, KnockedOutToDeathSpec, null));
        plan.Edges.Add(NewEdge(plan, "GetUp -> Locomotion", p => p.GetUp, p => p.LocomotionState, GetUpToLocomotionSpec, null));
        plan.Edges.Add(NewEdge(plan, "GetUp -> Death", p => p.GetUp, p => p.DeathState, GetUpToDeathSpec, null));
        return plan;
    }

    private static AnimatorState ResolveDeathState(Plan plan)
    {
        var transitions = plan.Machine.anyStateTransitions;
        if (transitions.Length == 0 || !HasCondition(transitions[0], IsDeadParameter, AnimatorConditionMode.If) || transitions[0].destinationState == null)
        {
            plan.Refusal = "the first AnyState transition is not IsDead == true with a death destination";
            return null;
        }
        return transitions[0].destinationState;
    }

    private static AnimatorState FindOrValidateState(Plan plan, List<AnimatorState> states, string stateName, AnimationClip expectedMotion)
    {
        AnimatorState match = null;
        for (var i = 0; i < states.Count; i++)
        {
            if (states[i].name != stateName) continue;
            if (match != null) { plan.Refusal = $"more than one layer-0 state is named '{stateName}'"; return null; }
            match = states[i];
        }
        if (match == null) return null;
        if (match.motion == expectedMotion) return match;
        plan.Refusal = $"state '{stateName}' exists with motion '{NameOf(match.motion)}', expected '{expectedMotion.name}'";
        return null;
    }

    private static AnimatorState ResolveLocomotionState(Plan plan, List<AnimatorState> states)
    {
        var controllerGuid = AssetDatabase.AssetPathToGUID(ControllerPath);
        var matches = new List<AnimatorState>();
        for (var i = 0; i < states.Count; i++)
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(states[i], out var guid, out long localId)) continue;
            if (guid == controllerGuid && localId == LocomotionFileId) matches.Add(states[i]);
        }
        if (matches.Count > 1) { plan.Refusal = $"more than one state has local fileID {LocomotionFileId}"; return null; }
        if (matches.Count == 1) { plan.LocomotionHow = $"local fileID {LocomotionFileId}"; return matches[0]; }
        if (plan.Machine.defaultState != null) { plan.LocomotionHow = "layer 0 default state"; return plan.Machine.defaultState; }
        plan.Refusal = "cannot resolve the locomotion state";
        return null;
    }

    private static void CollectStates(AnimatorStateMachine machine, List<AnimatorState> states)
    {
        if (machine == null) return;
        var children = machine.states;
        for (var i = 0; i < children.Length; i++) if (children[i].state != null) states.Add(children[i].state);
        var machines = machine.stateMachines;
        for (var i = 0; i < machines.Length; i++) CollectStates(machines[i].stateMachine, states);
    }

    private static Edge NewEdge(Plan plan, string label, Func<Plan, AnimatorState> source, Func<Plan, AnimatorState> destination, TransitionSpec spec, AnimatorStateTransition[] anyState)
    {
        var edge = new Edge { Label = label, Source = source, Destination = destination, Spec = spec };
        var sourceState = source != null ? source(plan) : null;
        var transitions = source == null ? anyState : sourceState != null ? sourceState.transitions : null;
        edge.Transition = transitions != null ? FirstTo(transitions, destination(plan)) : null;
        return edge;
    }

    private static AnimatorStateTransition FirstTo(AnimatorStateTransition[] transitions, AnimatorState destination)
    {
        if (destination == null) return null;
        for (var i = 0; i < transitions.Length; i++) if (transitions[i].destinationState == destination) return transitions[i];
        return null;
    }

    private static bool HasCondition(AnimatorStateTransition transition, string parameter, AnimatorConditionMode mode)
    {
        var conditions = transition.conditions;
        for (var i = 0; i < conditions.Length; i++) if (conditions[i].parameter == parameter && conditions[i].mode == mode) return true;
        return false;
    }

    private static AnimationClip LoadClip(string guid, string clipName, string label)
    {
        var path = AssetDatabase.GUIDToAssetPath(guid);
        if (string.IsNullOrEmpty(path)) { Debug.LogError($"[AddKnockoutPose] {label} clip guid not found: {guid}"); return null; }
        var assets = AssetDatabase.LoadAllAssetsAtPath(path);
        AnimationClip found = null;
        for (var i = 0; i < assets.Length; i++)
        {
            if (assets[i] is not AnimationClip clip || clip.name != clipName) continue;
            if (found != null) { Debug.LogError($"[AddKnockoutPose] {label} clip '{clipName}' is ambiguous in {path}"); return null; }
            found = clip;
        }
        if (found == null) Debug.LogError($"[AddKnockoutPose] {label} clip '{clipName}' not found in {path} (guid {guid})");
        return found;
    }

    private static bool Apply(Plan plan)
    {
        var changed = false;
        if (!plan.ParameterExists)
        {
            plan.Controller.AddParameter(ParameterName, AnimatorControllerParameterType.Bool);
            Debug.Log($"  added parameter '{ParameterName}' Bool default false");
            changed = true;
        }
        else if (!plan.ParameterDefaultFalse && ResetParameterDefault(plan)) changed = true;

        if (plan.KnockedOut == null)
        {
            plan.KnockedOut = plan.Machine.AddState(KnockedOutStateName, KnockedOutPosition);
            plan.KnockedOut.motion = plan.DeathClip;
            Debug.Log($"  added state '{KnockedOutStateName}' motion='{plan.DeathClip.name}'");
            changed = true;
        }
        if (plan.GetUp == null)
        {
            plan.GetUp = plan.Machine.AddState(GetUpStateName, GetUpPosition);
            plan.GetUp.motion = plan.GetUpClip;
            Debug.Log($"  added state '{GetUpStateName}' motion='{plan.GetUpClip.name}'");
            changed = true;
        }

        for (var i = 0; i < plan.Edges.Count; i++)
        {
            var edge = plan.Edges[i];
            if (edge.Transition == null)
            {
                edge.Transition = AddEdge(plan, edge);
                Debug.Log($"  added {edge.Label}");
                changed = true;
            }
            if (Configure(edge.Transition, edge.Spec)) changed = true;
        }
        return changed;
    }

    private static bool ResetParameterDefault(Plan plan)
    {
        var parameters = plan.Controller.parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name != ParameterName) continue;
            parameters[i].defaultBool = false;
            plan.Controller.parameters = parameters;
            return true;
        }
        return false;
    }

    private static AnimatorStateTransition AddEdge(Plan plan, Edge edge)
    {
        var source = edge.Source != null ? edge.Source(plan) : null;
        var destination = edge.Destination(plan);
        var transition = source == null ? plan.Machine.AddAnyStateTransition(destination) : source.AddTransition(destination);
        if (source == null) InsertAfterFirst(plan.Machine, transition);
        return transition;
    }

    private static void InsertAfterFirst(AnimatorStateMachine machine, AnimatorStateTransition transition)
    {
        var current = machine.anyStateTransitions;
        var ordered = new List<AnimatorStateTransition>(current.Length + 1);
        for (var i = 0; i < current.Length; i++) if (current[i] != transition) ordered.Add(current[i]);
        ordered.Insert(ordered.Count > 0 ? 1 : 0, transition);
        machine.anyStateTransitions = ordered.ToArray();
    }

    private static bool Configure(AnimatorStateTransition transition, TransitionSpec spec)
    {
        var changed = false;
        if (Mathf.Abs(transition.duration - spec.Duration) > 1e-5f) { transition.duration = spec.Duration; changed = true; }
        if (transition.hasExitTime != spec.HasExitTime) { transition.hasExitTime = spec.HasExitTime; changed = true; }
        if (spec.HasExitTime && Mathf.Abs(transition.exitTime - spec.ExitTime) > 1e-5f) { transition.exitTime = spec.ExitTime; changed = true; }
        if (transition.canTransitionToSelf != spec.CanTransitionToSelf) { transition.canTransitionToSelf = spec.CanTransitionToSelf; changed = true; }
        if (ConditionsMatch(transition.conditions, spec)) return changed;
        var existing = transition.conditions;
        for (var i = existing.Length - 1; i >= 0; i--) transition.RemoveCondition(existing[i]);
        for (var i = 0; i < spec.IfTrue.Length; i++) transition.AddCondition(AnimatorConditionMode.If, 0f, spec.IfTrue[i]);
        for (var i = 0; i < spec.IfFalse.Length; i++) transition.AddCondition(AnimatorConditionMode.IfNot, 0f, spec.IfFalse[i]);
        return true;
    }

    private static bool ConditionsMatch(AnimatorCondition[] conditions, TransitionSpec spec)
    {
        return ConditionSignature(conditions) == ConditionSignature(spec);
    }

    private static string ConditionSignature(TransitionSpec spec)
    {
        var parts = new List<string>();
        for (var i = 0; i < spec.IfTrue.Length; i++) parts.Add("If " + spec.IfTrue[i]);
        for (var i = 0; i < spec.IfFalse.Length; i++) parts.Add("IfNot " + spec.IfFalse[i]);
        return string.Join(", ", parts);
    }

    private static string ConditionSignature(AnimatorCondition[] conditions)
    {
        var parts = new List<string>(conditions.Length);
        for (var i = 0; i < conditions.Length; i++) parts.Add(conditions[i].mode + " " + conditions[i].parameter);
        return string.Join(", ", parts);
    }

    private static bool Report(Plan plan)
    {
        if (plan.Refusal != null) { Debug.LogError($"[AddKnockoutPose] REFUSING to touch the controller: {plan.Refusal}"); return false; }
        Debug.Log(plan.ParameterExists
            ? $"  parameter '{ParameterName}': exists Bool={plan.ParameterIsBool} default={(!plan.ParameterDefaultFalse).ToString().ToLowerInvariant()}"
            : $"  parameter '{ParameterName}': would add Bool default false");
        Debug.Log($"  death state: '{plan.DeathState.name}' (first AnyState IsDead transition)");
        Debug.Log($"  locomotion state: '{plan.LocomotionState.name}' ({plan.LocomotionHow})");
        for (var i = 0; i < plan.Edges.Count; i++) ReportEdge(plan.Edges[i]);
        return true;
    }

    private static void ReportEdge(Edge edge)
    {
        Debug.Log(edge.Transition == null
            ? $"  transition '{edge.Label}': would add {Describe(edge.Spec)}"
            : $"  transition '{edge.Label}': already present {Describe(edge.Transition)}");
    }

    private static string Describe(TransitionSpec spec)
    {
        return $"conditions=[{ConditionSignature(spec)}] duration={spec.Duration} hasExitTime={spec.HasExitTime} exitTime={spec.ExitTime} self={spec.CanTransitionToSelf}";
    }

    private static string Describe(AnimatorStateTransition transition)
    {
        return $"destination='{NameOf(transition.destinationState)}' conditions=[{ConditionSignature(transition.conditions)}] duration={transition.duration} hasExitTime={transition.hasExitTime} exitTime={transition.exitTime} self={transition.canTransitionToSelf}";
    }

    private static int VerifyParameter(Plan plan)
    {
        if (!plan.ParameterExists) { Debug.LogError($"  parameter '{ParameterName}': MISSING"); return 1; }
        Debug.Log($"  parameter '{ParameterName}': Bool={plan.ParameterIsBool} default={(!plan.ParameterDefaultFalse).ToString().ToLowerInvariant()}");
        var problems = 0;
        if (!plan.ParameterIsBool) { Debug.LogError($"  parameter '{ParameterName}': not a Bool"); problems++; }
        if (!plan.ParameterDefaultFalse) { Debug.LogError($"  parameter '{ParameterName}': default is true, expected false"); problems++; }
        return problems;
    }

    private static int VerifyState(string stateName, AnimatorState state, AnimationClip expectedMotion)
    {
        if (state == null) { Debug.LogError($"  state '{stateName}': MISSING"); return 1; }
        Debug.Log($"  state '{stateName}': motion='{NameOf(state.motion)}'");
        if (state.motion == expectedMotion) return 0;
        Debug.LogError($"  state '{stateName}': motion is '{NameOf(state.motion)}', expected '{expectedMotion.name}'");
        return 1;
    }

    private static int VerifyAnyState(Plan plan)
    {
        var transitions = plan.Machine.anyStateTransitions;
        var problems = 0;
        if (transitions.Length == 0 || !HasCondition(transitions[0], IsDeadParameter, AnimatorConditionMode.If) || transitions[0].destinationState != plan.DeathState)
        { Debug.LogError("  AnyState[0]: expected IsDead -> the death state; IsDead must stay first"); problems++; }
        else Debug.Log($"  AnyState[0]: IsDead -> '{plan.DeathState.name}' (real death stays first)");

        AnimatorStateTransition anyTransition = null;
        for (var i = 0; i < plan.Edges.Count; i++) if (plan.Edges[i].Source == null) anyTransition = plan.Edges[i].Transition;
        if (anyTransition == null) return problems;
        var index = -1;
        for (var i = 0; i < transitions.Length; i++) if (transitions[i] == anyTransition) index = i;
        if (index == 1) return problems;
        Debug.LogError($"  AnyState: KnockedOut transition is at index {index}, expected 1 (immediately after IsDead)");
        return problems + 1;
    }

    private static int VerifyEdge(Plan plan, Edge edge)
    {
        var transition = edge.Transition;
        if (transition == null) { Debug.LogError($"  transition '{edge.Label}': MISSING"); return 1; }
        var destination = edge.Destination(plan);
        Debug.Log($"  transition '{edge.Label}': {Describe(transition)}");
        var problems = 0;
        if (transition.destinationState != destination) { Debug.LogError($"  transition '{edge.Label}': destination '{NameOf(transition.destinationState)}', expected '{NameOf(destination)}'"); problems++; }
        if (Mathf.Abs(transition.duration - edge.Spec.Duration) > 1e-5f) { Debug.LogError($"  transition '{edge.Label}': duration {transition.duration}, expected {edge.Spec.Duration}"); problems++; }
        if (transition.hasExitTime != edge.Spec.HasExitTime) { Debug.LogError($"  transition '{edge.Label}': hasExitTime {transition.hasExitTime}, expected {edge.Spec.HasExitTime}"); problems++; }
        if (edge.Spec.HasExitTime && Mathf.Abs(transition.exitTime - edge.Spec.ExitTime) > 1e-5f) { Debug.LogError($"  transition '{edge.Label}': exitTime {transition.exitTime}, expected {edge.Spec.ExitTime}"); problems++; }
        if (transition.canTransitionToSelf != edge.Spec.CanTransitionToSelf) { Debug.LogError($"  transition '{edge.Label}': self {transition.canTransitionToSelf}, expected {edge.Spec.CanTransitionToSelf}"); problems++; }
        if (ConditionsMatch(transition.conditions, edge.Spec)) return problems;
        Debug.LogError($"  transition '{edge.Label}': conditions [{ConditionSignature(transition.conditions)}], expected [{ConditionSignature(edge.Spec)}]");
        return problems + 1;
    }

    private static int VerifySets(Plan plan)
    {
        var problems = VerifySet(plan, plan.KnockedOut, KnockedOutStateName, 2);
        problems += VerifySet(plan, plan.GetUp, GetUpStateName, 2);
        if (plan.KnockedOut == null) return problems;
        var count = CountTo(plan.Machine.anyStateTransitions, plan.KnockedOut);
        if (count == 1) return problems;
        Debug.LogError($"  AnyState: {count} transitions target 'KnockedOut', expected exactly 1");
        return problems + 1;
    }

    private static int VerifySet(Plan plan, AnimatorState state, string stateName, int expected)
    {
        if (state == null) return 0;
        var problems = 0;
        if (state.transitions.Length != expected) { Debug.LogError($"  state '{stateName}': {state.transitions.Length} outgoing transitions, expected {expected}"); problems++; }
        for (var i = 0; i < plan.Edges.Count; i++)
        {
            var edge = plan.Edges[i];
            var source = edge.Source != null ? edge.Source(plan) : null;
            var destination = edge.Destination(plan);
            if (source != state || destination == null) continue;
            var count = CountTo(state.transitions, destination);
            if (count == 1) continue;
            Debug.LogError($"  state '{stateName}': {count} transitions to '{destination.name}', expected exactly 1");
            problems++;
        }
        return problems;
    }

    private static int CountTo(AnimatorStateTransition[] transitions, AnimatorState destination)
    {
        var count = 0;
        for (var i = 0; i < transitions.Length; i++) if (transitions[i].destinationState == destination) count++;
        return count;
    }

    private static string NameOf(UnityEngine.Object value) => value != null ? value.name : "(none)";

    private static AnimatorController LoadController()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null) Debug.LogError($"[AddKnockoutPose] controller not found: {ControllerPath}");
        return controller;
    }
}
