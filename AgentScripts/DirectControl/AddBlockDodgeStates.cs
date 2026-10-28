// Editor-only, idempotent Player_Default.controller authoring: adds Block (looping sword block) and DodgeBack
// (mirrors DodgeLeft) plus their parameters, after a byte-copy backup under artifacts/direct-control/backup/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
///     Adds what direct control needs to the player animator: Bool <c>IsBlocking</c> + state <c>Block</c> (a looping
///     copy of <c>UAL_Converted/Sword_Block</c>), and Trigger <c>DodgeBackTrigger</c> + state <c>DodgeBack</c> whose
///     transitions are copied off the existing <c>DodgeLeft</c> state at runtime. A second run is a no-op: all items
///     are planned before the backup is written and an empty plan short-circuits. Nothing existing is renamed,
///     deleted or retimed; the only saves are <c>AssetDatabase.SaveAssetIfDirty</c> on the controller and the clip.
/// </summary>
public static class AddBlockDodgeStates
{
    private const string ControllerPath = "Assets/02_Shared/Animations/Players/Player_Default.controller";
    private const string LoopClipPath = "Assets/02_Shared/Animations/Players/Combat/Armature_Sword_Block_Loop.anim";
    private const string LoopClipSourcePath = "Assets/02_Shared/Animations/UAL_Converted/Sword_Block.anim";
    private const string LoopClipFolder = "Assets/02_Shared/Animations/Players/Combat";
    private const string DodgeClipPath = "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Actions/Animation_Step_Back.anim";
    private const string ReportRelative = "artifacts/direct-control/add-block-dodge-states.txt";
    private const string BlockStateName = "Block";
    private const string DodgeStateName = "DodgeBack";
    private const string DodgeSourceStateName = "DodgeLeft";
    private const string LocomotionStateName = "Locomotion";
    private const string IdleStateName = "Idle";
    private const string BlockBool = "IsBlocking";
    private const string DodgeTrigger = "DodgeBackTrigger";
    private const string DodgeSourceTrigger = "DodgeLeftTrigger";
    private const string DeadBool = "IsDead";
    private const string SpeedFloat = "Speed";

    private sealed class Plan
    {
        public AnimationClip LoopClip, DodgeClip;
        public string DodgeClipPath = AddBlockDodgeStates.DodgeClipPath;
        public AnimatorState BlockState, LocomotionState, IdleState, DodgeState;
        public AnimatorStateTransition DodgeEntrySource;
        public readonly List<AnimatorStateTransition> DodgeExits = new();
        public bool CreateLoopClip, EnableLoop, AddIsBlocking, AddDodgeTrigger;
        public bool AddBlockState, AddBlockEntry, AddBlockExitToLocomotion, AddBlockExitToIdle;
        public bool AddDodgeState, AddDodgeEntry;

        public bool AnyChange => CreateLoopClip || EnableLoop || AddIsBlocking || AddDodgeTrigger || AddBlockState ||
                                 AddBlockEntry || AddBlockExitToLocomotion || AddBlockExitToIdle || AddDodgeState ||
                                 AddDodgeEntry || DodgeExits.Count > 0;
    }

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        try { Execute(sb); }
        catch (Exception exception) { sb.AppendLine("[FAIL] unhandled exception, controller NOT saved: " + exception); }
        WriteReport(sb);
        return sb.ToString().TrimEnd();
    }

    private static void Execute(StringBuilder sb)
    {
        if (EditorApplication.isPlaying)
        {
            sb.AppendLine("[FAIL] the editor is in play mode; exit play mode before editing assets (nothing changed)");
            return;
        }

        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null) { sb.AppendLine($"[FAIL] no AnimatorController at {ControllerPath} (nothing changed)"); return; }
        if (controller.layers.Length == 0 || controller.layers[0].stateMachine == null)
        {
            sb.AppendLine("[FAIL] controller layer 0 has no state machine (nothing changed)");
            return;
        }

        var layer = controller.layers[0];
        var stateMachine = layer.stateMachine;
        var parametersBefore = controller.parameters.Length;
        var statesBefore = CountStates(stateMachine);
        var transitionsBefore = CountTransitions(stateMachine);
        sb.AppendLine($"[ok] controller '{controller.name}' layer='{layer.name}' params={parametersBefore} states={statesBefore} transitions={transitionsBefore}");

        var plan = BuildPlan(controller, stateMachine, sb);
        if (plan == null) return;
        if (!plan.AnyChange)
        {
            sb.AppendLine("[skip] already present: clip, IsBlocking, DodgeBackTrigger, Block, DodgeBack and their transitions - nothing changed");
            sb.AppendLine($"[ok] params={parametersBefore} states={statesBefore} transitions={transitionsBefore}; no backup written");
            return;
        }

        var backup = BackupController(sb);
        if (backup == null) return;
        if (!ApplyLoopClip(plan, sb))
        {
            sb.AppendLine("[FAIL] clip step failed; controller NOT modified, backup kept: " + backup);
            return;
        }

        ApplyParameters(controller, plan, sb);
        ApplyBlock(stateMachine, plan, sb);
        ApplyDodgeBack(stateMachine, plan, sb);
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssetIfDirty(controller);
        sb.AppendLine("[ok] saved controller (SaveAssetIfDirty only; no SaveAssets, no scene)");
        sb.AppendLine($"[ok] params {parametersBefore} -> {controller.parameters.Length}; states {statesBefore} -> {CountStates(stateMachine)}; transitions {transitionsBefore} -> {CountTransitions(stateMachine)}");
        sb.AppendLine($"[ok] backup: {backup}");
    }

    // ------------------------------------------------------------------ plan

    private static Plan BuildPlan(AnimatorController controller, AnimatorStateMachine stateMachine, StringBuilder sb)
    {
        var plan = new Plan();
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(LoopClipPath);
        if (clip == null)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(LoopClipSourcePath) == null)
            {
                sb.AppendLine($"[FAIL] source clip missing: {LoopClipSourcePath} (nothing changed)");
                return null;
            }

            plan.CreateLoopClip = true;
        }
        else
        {
            plan.LoopClip = clip;
            plan.EnableLoop = !AnimationUtility.GetAnimationClipSettings(clip).loopTime;
        }

        if (!PlanParameter(controller, BlockBool, AnimatorControllerParameterType.Bool, sb, ref plan.AddIsBlocking) ||
            !PlanParameter(controller, DodgeTrigger, AnimatorControllerParameterType.Trigger, sb, ref plan.AddDodgeTrigger))
            return null;
        return PlanBlock(stateMachine, plan, sb) && PlanDodgeBack(stateMachine, plan, sb) ? plan : null;
    }

    private static bool PlanParameter(AnimatorController controller, string name, AnimatorControllerParameterType type,
        StringBuilder sb, ref bool needsAdding)
    {
        if (HasParameter(controller, name, type)) return true;
        if (HasParameter(controller, name, null))
        {
            sb.AppendLine($"[FAIL] parameter '{name}' exists with a different type - refusing to touch it (nothing changed)");
            return false;
        }

        needsAdding = true;
        return true;
    }

    private static bool PlanBlock(AnimatorStateMachine stateMachine, Plan plan, StringBuilder sb)
    {
        var block = FindState(stateMachine, BlockStateName);
        var locomotion = FindState(stateMachine, LocomotionStateName);
        var idle = FindState(stateMachine, IdleStateName);
        if (locomotion == null || idle == null)
        {
            sb.AppendLine("[FAIL] controller is missing 'Locomotion' and/or 'Idle' - Block has nowhere to exit (nothing changed)");
            return false;
        }

        plan.BlockState = block;
        plan.LocomotionState = locomotion;
        plan.IdleState = idle;
        plan.AddBlockState = block == null;
        plan.AddBlockEntry = block == null || FindTransition(stateMachine.anyStateTransitions, block) == null;
        plan.AddBlockExitToLocomotion = block == null || FindTransition(block.transitions, locomotion) == null;
        plan.AddBlockExitToIdle = block == null || FindTransition(block.transitions, idle) == null;
        return true;
    }

    private static bool PlanDodgeBack(AnimatorStateMachine stateMachine, Plan plan, StringBuilder sb)
    {
        var source = FindState(stateMachine, DodgeSourceStateName);
        if (source == null)
        {
            sb.AppendLine($"[FAIL] source state '{DodgeSourceStateName}' not found - cannot mirror it (nothing changed)");
            return false;
        }

        var clipPath = ResolveClipPath(DodgeClipPath, "Animation_Step_Back", sb);
        plan.DodgeClip = clipPath != null ? AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath) : null;
        if (plan.DodgeClip == null)
        {
            sb.AppendLine("[FAIL] dodge-back clip not found (or not an AnimationClip) under Assets (nothing changed)");
            return false;
        }

        plan.DodgeClipPath = clipPath;
        var dodge = FindState(stateMachine, DodgeStateName);
        plan.DodgeState = dodge;
        plan.AddDodgeState = dodge == null;
        plan.DodgeEntrySource = FindTransition(stateMachine.anyStateTransitions, source);
        if (plan.DodgeEntrySource == null)
        {
            sb.AppendLine($"[FAIL] '{DodgeSourceStateName}' has no AnyState transition to mirror (nothing changed)");
            return false;
        }

        plan.AddDodgeEntry = dodge == null || FindTransition(stateMachine.anyStateTransitions, dodge) == null;
        CollectMissingDodgeExits(dodge, source, plan.DodgeExits);
        if (source.transitions.Length == 0)
            sb.AppendLine($"[warn] '{DodgeSourceStateName}' has no outgoing transitions; '{DodgeStateName}' will not exit on its own");
        return true;
    }

    private static void CollectMissingDodgeExits(AnimatorState dodge, AnimatorState source, List<AnimatorStateTransition> missing)
    {
        missing.Clear();
        foreach (var transition in source.transitions)
        {
            if (transition.destinationState == null) continue;
            if (dodge != null && FindTransition(dodge.transitions, transition.destinationState) != null) continue;
            missing.Add(transition);
        }
    }

    // ----------------------------------------------------------------- apply

    private static bool ApplyLoopClip(Plan plan, StringBuilder sb)
    {
        if (plan.CreateLoopClip)
        {
            EnsureFolder(LoopClipFolder);
            if (!AssetDatabase.CopyAsset(LoopClipSourcePath, LoopClipPath))
            {
                sb.AppendLine($"[FAIL] AssetDatabase.CopyAsset failed: {LoopClipSourcePath} -> {LoopClipPath}");
                return false;
            }

            plan.LoopClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(LoopClipPath);
            if (plan.LoopClip == null)
            {
                sb.AppendLine($"[FAIL] copied clip did not import at {LoopClipPath}");
                return false;
            }

            sb.AppendLine($"[add] clip {LoopClipPath} (copy of {LoopClipSourcePath})");
            plan.EnableLoop = true;
        }

        if (!plan.EnableLoop)
        {
            sb.AppendLine($"[skip] clip {LoopClipPath} already exists with loopTime=true");
            return true;
        }

        var settings = AnimationUtility.GetAnimationClipSettings(plan.LoopClip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(plan.LoopClip, settings);
        EditorUtility.SetDirty(plan.LoopClip);
        AssetDatabase.SaveAssetIfDirty(plan.LoopClip);
        sb.AppendLine($"[add] loopTime=true on {LoopClipPath}");
        return true;
    }

    private static void ApplyParameters(AnimatorController controller, Plan plan, StringBuilder sb)
    {
        ApplyParameter(controller, plan.AddIsBlocking, BlockBool, AnimatorControllerParameterType.Bool, sb);
        ApplyParameter(controller, plan.AddDodgeTrigger, DodgeTrigger, AnimatorControllerParameterType.Trigger, sb);
    }

    private static void ApplyParameter(AnimatorController controller, bool needed, string name,
        AnimatorControllerParameterType type, StringBuilder sb)
    {
        if (!needed) { sb.AppendLine($"[skip] parameter {type} {name} already present"); return; }
        controller.AddParameter(name, type);
        sb.AppendLine($"[add] parameter {type} {name}");
    }

    private static void ApplyBlock(AnimatorStateMachine stateMachine, Plan plan, StringBuilder sb)
    {
        if (plan.AddBlockState)
        {
            plan.BlockState = stateMachine.AddState(BlockStateName, new Vector3(900f, 320f, 0f));
            plan.BlockState.motion = plan.LoopClip;
            sb.AppendLine($"[add] state {BlockStateName} (motion={plan.LoopClip.name})");
        }
        else sb.AppendLine($"[skip] state {BlockStateName} already present");

        if (plan.AddBlockEntry)
        {
            var entry = stateMachine.AddAnyStateTransition(plan.BlockState);
            entry.hasExitTime = false; entry.duration = 0.1f; entry.hasFixedDuration = true; entry.canTransitionToSelf = false;
            entry.AddCondition(AnimatorConditionMode.If, 0f, BlockBool);
            entry.AddCondition(AnimatorConditionMode.IfNot, 0f, DeadBool);
            sb.AppendLine($"[add] transition AnyState -> {BlockStateName} (IsBlocking If, IsDead IfNot, 0.1s, no exit time)");
        }
        else sb.AppendLine($"[skip] transition AnyState -> {BlockStateName} already present");

        ApplyBlockExit(plan, plan.LocomotionState, AnimatorConditionMode.Greater, plan.AddBlockExitToLocomotion, sb);
        ApplyBlockExit(plan, plan.IdleState, AnimatorConditionMode.Less, plan.AddBlockExitToIdle, sb);
    }

    private static void ApplyBlockExit(Plan plan, AnimatorState destination,
        AnimatorConditionMode speedMode, bool needed, StringBuilder sb)
    {
        if (!needed) { sb.AppendLine($"[skip] transition {BlockStateName} -> {destination.name} already present"); return; }
        var transition = plan.BlockState.AddTransition(destination);
        transition.hasExitTime = false; transition.duration = 0.15f; transition.hasFixedDuration = true; transition.canTransitionToSelf = false;
        transition.AddCondition(AnimatorConditionMode.IfNot, 0f, BlockBool);
        transition.AddCondition(speedMode, 0.1f, SpeedFloat);
        var comparison = speedMode == AnimatorConditionMode.Greater ? "Greater" : "Less";
        sb.AppendLine($"[add] transition {BlockStateName} -> {destination.name} (IsBlocking IfNot, Speed {comparison} 0.1, 0.15s)");
    }

    private static void ApplyDodgeBack(AnimatorStateMachine stateMachine, Plan plan, StringBuilder sb)
    {
        if (plan.AddDodgeState)
        {
            plan.DodgeState = stateMachine.AddState(DodgeStateName, new Vector3(900f, 20f, 0f));
            plan.DodgeState.motion = plan.DodgeClip;
            sb.AppendLine($"[add] state {DodgeStateName} (motion={plan.DodgeClip.name})");
        }
        else sb.AppendLine($"[skip] state {DodgeStateName} already present");

        if (plan.DodgeClipPath != DodgeClipPath)
            sb.AppendLine($"[warn] dodge motion resolved at '{plan.DodgeClipPath}' instead of '{DodgeClipPath}'");

        if (plan.AddDodgeEntry)
        {
            var entry = stateMachine.AddAnyStateTransition(plan.DodgeState);
            var swapped = CopyTransition(plan.DodgeEntrySource, entry, DodgeSourceTrigger, DodgeTrigger);
            if (!swapped) entry.AddCondition(AnimatorConditionMode.If, 0f, DodgeTrigger);
            sb.AppendLine($"[add] transition AnyState -> {DodgeStateName} (mirrored from {DodgeSourceStateName}, {DodgeSourceTrigger} -> {DodgeTrigger})");
        }
        else sb.AppendLine($"[skip] transition AnyState -> {DodgeStateName} already present");

        if (plan.DodgeExits.Count == 0)
        {
            sb.AppendLine($"[skip] outgoing transitions of {DodgeStateName} already mirror {DodgeSourceStateName}");
            return;
        }

        foreach (var source in plan.DodgeExits)
        {
            var destination = source.destinationState;
            if (destination == null)
            {
                sb.AppendLine($"[warn] a {DodgeSourceStateName} transition targets an exit/state machine; not mirrored");
                continue;
            }

            CopyTransition(source, plan.DodgeState.AddTransition(destination), null, null);
            sb.AppendLine($"[add] transition {DodgeStateName} -> {destination.name} (mirrored from {DodgeSourceStateName})");
        }
    }

    private static bool CopyTransition(AnimatorStateTransition source, AnimatorStateTransition target, string renameFrom, string renameTo)
    {
        target.hasExitTime = source.hasExitTime; target.exitTime = source.exitTime; target.duration = source.duration;
        target.hasFixedDuration = source.hasFixedDuration; target.offset = source.offset;
        target.interruptionSource = source.interruptionSource; target.orderedInterruption = source.orderedInterruption;
        target.canTransitionToSelf = source.canTransitionToSelf; target.mute = source.mute;

        var renamed = false;
        foreach (var condition in source.conditions)
        {
            var parameter = condition.parameter;
            if (renameFrom != null && parameter == renameFrom) { parameter = renameTo; renamed = true; }
            target.AddCondition(condition.mode, condition.threshold, parameter);
        }

        return renamed;
    }

    // ---------------------------------------------------------------- helpers

    private static string BackupController(StringBuilder sb)
    {
        var root = ProjectRoot();
        var source = Path.Combine(root, ControllerPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(source)) { sb.AppendLine($"[FAIL] controller file not found on disk: {source} (nothing changed)"); return null; }

        var directory = Path.Combine(root, "artifacts", "direct-control", "backup");
        Directory.CreateDirectory(directory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, "Player_Default.controller." + stamp + ".bak");
        for (var suffix = 1; File.Exists(path); suffix++)
            path = Path.Combine(directory, "Player_Default.controller." + stamp + "." + suffix + ".bak");

        File.Copy(source, path, false);
        var relative = "artifacts/direct-control/backup/" + Path.GetFileName(path);
        sb.AppendLine($"[ok] backup: {relative} ({new FileInfo(path).Length} bytes)");
        return relative;
    }

    private static string ResolveClipPath(string preferred, string clipName, StringBuilder sb)
    {
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(preferred) != null) return preferred;
        sb.AppendLine($"[warn] clip path missing: {preferred}; searching by name '{clipName}'");

        string fallback = null;
        foreach (var guid in AssetDatabase.FindAssets(clipName + " t:AnimationClip"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) == null) continue;
            if (Path.GetFileNameWithoutExtension(path) == clipName) { sb.AppendLine($"[ok] found '{path}'"); return path; }
            fallback ??= path;
        }

        if (fallback != null) sb.AppendLine($"[warn] no exact '{clipName}.anim'; using '{fallback}'");
        return fallback;
    }

    private static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
        var leaf = Path.GetFileName(folder);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(leaf)) return;
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    private static string ProjectRoot() => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

    private static void WriteReport(StringBuilder sb)
    {
        try
        {
            var path = Path.Combine(ProjectRoot(), ReportRelative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sb.ToString());
        }
        catch (Exception exception) { sb.AppendLine("[warn] could not write details file: " + exception.Message); }
    }

    private static bool HasParameter(AnimatorController controller, string name, AnimatorControllerParameterType? type)
    {
        foreach (var parameter in controller.parameters)
            if (parameter.name == name && (type == null || parameter.type == type)) return true;
        return false;
    }

    private static AnimatorState FindState(AnimatorStateMachine stateMachine, string name)
    {
        foreach (var child in stateMachine.states)
            if (child.state != null && child.state.name == name) return child.state;
        foreach (var sub in stateMachine.stateMachines)
        {
            var found = FindState(sub.stateMachine, name);
            if (found != null) return found;
        }

        return null;
    }

    private static AnimatorStateTransition FindTransition(IEnumerable<AnimatorStateTransition> transitions, AnimatorState destination)
    {
        foreach (var transition in transitions)
            if (transition.destinationState == destination) return transition;
        return null;
    }

    private static int CountStates(AnimatorStateMachine stateMachine)
    {
        var count = stateMachine.states.Length;
        foreach (var sub in stateMachine.stateMachines) count += CountStates(sub.stateMachine);
        return count;
    }

    private static int CountTransitions(AnimatorStateMachine stateMachine)
    {
        var count = stateMachine.anyStateTransitions.Length;
        foreach (var child in stateMachine.states) count += child.state.transitions.Length;
        foreach (var sub in stateMachine.stateMachines) count += CountTransitions(sub.stateMachine);
        return count;
    }
}
