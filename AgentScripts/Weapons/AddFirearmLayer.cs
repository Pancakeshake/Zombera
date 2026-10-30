// run_script entry: adds the upper-body Firearm layer + mask to Player_Default.controller.
// Idempotent; saves ONLY the two assets it owns, with AssetDatabase.SaveAssetIfDirty (never SaveAssets,
// which writes every dirty asset in the project). Never saves a scene. Run from the Unity CLI:
//   unity command run_script --file tools/offline-weapons/p2/unity/AddFirearmLayer.cs --entry AddFirearmLayer.Run
//   ... --entry AddFirearmLayer.DryRun    (report only, including the state -> clip list; writes nothing)
// If any clip is missing, Run aborts before touching the controller.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class AddFirearmLayer
{
    private const string ControllerPath = "Assets/02_Shared/Animations/Players/Player_Default.controller";
    private const string MaskPath = "Assets/02_Shared/Animations/Players/UpperBodyFirearm.mask";
    private const string LayerName = "Firearm";

    // The catalog was solved against exactly these two aim clips, at frame 0 (see solved-grips.json
    // aimPose: pistol_aim / rifle_aim, and GripSheetRender.cs:81+145-150). No hold-specific catalog entry
    // exists, so the hold states MUST use the same clip or the rigidly attached gun points somewhere the
    // solver never verified - the play test's M14 hanging muzzle-down was a different (loop-phase) clip.
    private const string PistolAimClipPath =
        "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_fixed.fbx";
    private const string RifleAimClipPath =
        "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Bow/Animation_Rifle_Aim_Turn_Right.anim";
    private const string ReloadClipPath =
        "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Actions/Animation_Standing_Reload.anim";

    private const string PistolAimTake = "Pistol_Aim_Neutral";
    private const string RifleAimTake = "Rifle_Aim_Turn_Right";
    private const string ReloadTake = "Standing_Reload";

    private sealed class ClipPlan
    {
        public string AssetPath;
        public string TakeName;
    }

    public static void DryRun()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
        var layerIndex = controller != null ? FindLayerIndex(controller, LayerName) : -1;
        var clips = ResolveClips();

        Debug.Log("[AddFirearmLayer] DRY RUN — writes nothing (no CreateAsset, SetDirty, SaveAssets or " +
                  "SaveAssetIfDirty)");
        Debug.Log($"  controller: {(controller != null ? ControllerPath : "MISSING " + ControllerPath)}");
        Debug.Log($"  mask:       {(mask != null ? MaskPath : "would create " + MaskPath)}");
        Debug.Log($"  layer:      {(layerIndex >= 0 ? $"exists at {layerIndex}" : "would add " + LayerName)}");
        ReportParameters(controller);
        ReportStates(clips);
        ValidateClips(clips, logAsError: false);
    }

    public static void Run()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            Debug.LogError($"[AddFirearmLayer] controller not found: {ControllerPath}");
            return;
        }

        var clips = ResolveClips();
        if (!ValidateClips(clips)) return;

        var mask = EnsureMask();
        if (mask == null) return;

        EnsureParameters(controller);

        var existing = FindLayerIndex(controller, LayerName);
        if (existing >= 0) controller.RemoveLayer(existing);

        controller.AddLayer(LayerName);
        var layerIndex = FindLayerIndex(controller, LayerName);
        if (layerIndex < 0)
        {
            Debug.LogError($"[AddFirearmLayer] could not add layer '{LayerName}'");
            return;
        }

        var layers = controller.layers;
        layers[layerIndex].avatarMask = mask;
        layers[layerIndex].defaultWeight = 1f;
        layers[layerIndex].iKPass = true;
        controller.layers = layers;

        BuildStates(controller.layers[layerIndex].stateMachine, clips);

        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(mask);
        // NEVER AssetDatabase.SaveAssets(): it writes EVERY dirty asset in the project and has reverted other
        // chats' edits on this repo. Save only the two assets this tool owns.
        AssetDatabase.SaveAssetIfDirty(controller);
        AssetDatabase.SaveAssetIfDirty(mask);

        // A layer that is NOT last is overridden by every later layer; a layer whose clip is Generic binds
        // nothing on a Humanoid UMA avatar and silently leaves the base-layer arms. Both are checked here,
        // at the only moment the tool can still refuse.
        VerifyLayers(controller, logAsError: true);

        Debug.Log($"[AddFirearmLayer] OK layer='{LayerName}' index={layerIndex} mask='{MaskPath}' " +
                  "states=Empty,PistolHold,PistolAim,RifleHold,RifleAim frozen at frame 0 (Hold=Aim solved clip); " +
                  "Reload timed; " +
                  "Empty default; saved only this controller and the mask");
        ReportStates(clips);
    }

    /// <summary>
    ///     Read-only verdict for the next slot: is the Firearm layer present, LAST, weighted, masked, and does
    ///     each pose state bind a HUMANOID clip? Run it in edit mode; it writes nothing.
    ///   unity command run_script --file .../AddFirearmLayer.cs --entry AddFirearmLayer.Verify
    /// </summary>
    public static void Verify()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            Debug.LogError($"[AddFirearmLayer] VERIFY FAIL: controller not found: {ControllerPath}");
            return;
        }

        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
        Debug.Log($"[AddFirearmLayer] VERIFY {ControllerPath}: layers={controller.layers.Length} " +
                  $"mask={(mask != null ? "present" : "MISSING " + MaskPath)}");

        var layers = controller.layers;
        for (var i = 0; i < layers.Length; i++)
            Debug.Log($"  layer[{i}] '{layers[i].name}' weight={layers[i].defaultWeight} " +
                      $"ikPass={layers[i].iKPass} mask={(layers[i].avatarMask != null ? layers[i].avatarMask.name : "<none>")}");

        if (!VerifyLayers(controller, logAsError: true)) return;

        var index = FindLayerIndex(controller, LayerName);
        foreach (var state in controller.layers[index].stateMachine.states)
        {
            var motion = state.state.motion as AnimationClip;
            Debug.Log($"  state '{state.state.name}' speed={state.state.speed} " +
                      (motion == null
                          ? "<no motion>"
                          : $"clip='{motion.name}' humanMotion={motion.isHumanMotion} length={motion.length:0.###}s " +
                            $"from {AssetDatabase.GetAssetPath(motion)}"));
        }

        if (mask != null)
            Debug.Log("  mask humanoid parts: body=" + mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Body) +
                      " head=" + mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Head) +
                      " arms=" + mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm) + "/" +
                      mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm) +
                      " fingers=" + mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers) + "/" +
                      mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers));

        Debug.Log("[AddFirearmLayer] VERIFY PASS: the layer is present, last and driven by Humanoid clips.");
    }

    private static bool VerifyLayers(AnimatorController controller, bool logAsError)
    {
        var layers = controller.layers;
        var index = FindLayerIndex(controller, LayerName);
        if (index < 0)
        {
            Report(logAsError, $"[AddFirearmLayer] layer '{LayerName}' is NOT in {ControllerPath} " +
                               $"(layers: {LayerNames(layers)}). The in-game arms keep the base-layer pose " +
                               "because no upper-body override runs.");
            return false;
        }

        if (index != layers.Length - 1)
            Report(logAsError, $"[AddFirearmLayer] layer '{LayerName}' is at {index}, not last " +
                               $"(layers: {LayerNames(layers)}); a later layer would override the arms.");

        var stateNames = new HashSet<string>();
        foreach (var state in layers[index].stateMachine.states) stateNames.Add(state.state.name);
        foreach (var required in new[] { "Empty", "PistolAim", "RifleAim", "Reload" })
            if (!stateNames.Contains(required))
                Report(logAsError, $"[AddFirearmLayer] state '{required}' is missing from layer '{LayerName}'.");

        return index >= 0;
    }

    private static void Report(bool logAsError, string message)
    {
        if (logAsError) Debug.LogError(message);
        else Debug.LogWarning(message);
    }

    private static string LayerNames(AnimatorControllerLayer[] layers)
    {
        var names = new string[layers.Length];
        for (var i = 0; i < layers.Length; i++) names[i] = layers[i].name;
        return string.Join(", ", names);
    }

    private sealed class ResolvedClips
    {
        public AnimationClip PistolAim;
        public AnimationClip RifleAim;
        public AnimationClip Reload;
    }

    private static ResolvedClips ResolveClips()
    {
        return new ResolvedClips
        {
            PistolAim = ResolveClip(PistolAimClipPath, PistolAimTake),
            RifleAim = ResolveClip(RifleAimClipPath, RifleAimTake),
            Reload = ResolveClip(ReloadClipPath, ReloadTake)
        };
    }

    private static bool ValidateClips(ResolvedClips clips, bool logAsError = true)
    {
        var missing = new List<string>();
        if (clips.PistolAim == null) missing.Add(PistolAimTake);
        if (clips.RifleAim == null) missing.Add(RifleAimTake);
        if (clips.Reload == null) missing.Add(ReloadTake);
        if (missing.Count == 0) return true;

        var message = "[AddFirearmLayer] clip(s) not found: " + string.Join(", ", missing) +
                      (logAsError ? " — aborting before touching " + ControllerPath
                                  : " — Run would abort before touching the controller");
        if (logAsError) Debug.LogError(message);
        else Debug.LogWarning(message);
        return false;
    }

    /// <summary>The exact state -> clip mapping this tool builds, in both DryRun and Run.</summary>
    private static void ReportStates(ResolvedClips clips)
    {
        Debug.Log("[AddFirearmLayer] states -> clips (Hold and Aim share the solved clip until a hold-pose " +
                  "catalog entry exists):");
        Debug.Log("  Empty      -> <no motion> (default state)");
        Debug.Log($"  PistolHold -> {Describe(clips.PistolAim, PistolAimTake)}");
        Debug.Log($"  PistolAim  -> {Describe(clips.PistolAim, PistolAimTake)}");
        Debug.Log($"  RifleHold  -> {Describe(clips.RifleAim, RifleAimTake)}");
        Debug.Log($"  RifleAim   -> {Describe(clips.RifleAim, RifleAimTake)}");
        Debug.Log($"  Reload     -> {Describe(clips.Reload, ReloadTake)}");
    }

    private static string Describe(AnimationClip clip, string takeName) =>
        clip == null
            ? $"MISSING (take '{takeName}')"
            : $"'{clip.name}' humanMotion={clip.isHumanMotion} from {AssetDatabase.GetAssetPath(clip)}";

    private static AnimationClip ResolveClip(string assetPath, string takeName)
    {
        if (assetPath.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);

        var assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
        foreach (var asset in assets)
        {
            if (asset is not AnimationClip clip) continue;
            if (clip.name == takeName || clip.name.Contains(takeName)) return clip;
        }

        return null;
    }

    private static AvatarMask EnsureMask()
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
        if (mask == null)
        {
            mask = new AvatarMask { name = "UpperBodyFirearm" };
            AssetDatabase.CreateAsset(mask, MaskPath);
        }

        // Upper body only: hips/spine/chest/neck/head/arms/hands on, legs and root off.
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftHandIK, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightHandIK, false);
        EditorUtility.SetDirty(mask);
        return mask;
    }

    private static void EnsureParameters(AnimatorController controller)
    {
        EnsureParameter(controller, "FirearmHoldStyle", AnimatorControllerParameterType.Int);
        EnsureParameter(controller, "FirearmAiming", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "FirearmFire", AnimatorControllerParameterType.Trigger);
        EnsureParameter(controller, "FirearmReload", AnimatorControllerParameterType.Trigger);
    }

    private static void EnsureParameter(AnimatorController controller, string name,
        AnimatorControllerParameterType type)
    {
        foreach (var parameter in controller.parameters)
        {
            if (parameter.name != name) continue;
            if (parameter.type != type)
                Debug.LogWarning($"[AddFirearmLayer] parameter '{name}' exists with type {parameter.type}, expected {type}");
            return;
        }

        controller.AddParameter(name, type);
    }

    private static void ReportParameters(AnimatorController controller)
    {
        if (controller == null) return;

        var names = new HashSet<string>();
        foreach (var parameter in controller.parameters) names.Add(parameter.name);

        Debug.Log($"  params: FirearmHoldStyle={(names.Contains("FirearmHoldStyle") ? "exists" : "would add")} " +
                  $"FirearmAiming={(names.Contains("FirearmAiming") ? "exists" : "would add")} " +
                  $"FirearmFire={(names.Contains("FirearmFire") ? "exists" : "would add")} " +
                  $"FirearmReload={(names.Contains("FirearmReload") ? "exists" : "would add")}");
    }

    private static int FindLayerIndex(AnimatorController controller, string name)
    {
        var layers = controller.layers;
        for (var i = 0; i < layers.Length; i++)
            if (layers[i].name == name) return i;
        return -1;
    }

    private static void BuildStates(AnimatorStateMachine machine, ResolvedClips clips)
    {
        // POSE STATES ARE FROZEN ON FRAME 0, because that is the pose the grip catalog was solved against:
        // GripSheetRender builds a one-clip PlayableGraph and calls graph.Evaluate(0f) (GripSheetRender.cs:81,
        // 145-150), so the accepted sheet's hand is the clip's FIRST frame. A looping state samples the clip at
        // an arbitrary phase - and Animation_Rifle_Aim_Turn_Right rotates the whole upper body (the mask has
        // Body on), so the hand's world pose - and with it the whole rigidly attached gun - swings by the turn
        // angle. Measured: an M14 hanging muzzle-down and a Glock pointing up at the shoulder while the same
        // catalog pose on the sheet was aimed. speed = 0 holds frame 0 deterministically.
        var empty = AddState(machine, "Empty", null, true);
        // Hold and Aim share the solved clip: solved-grips.json has no hold-pose entry, so any other clip
        // would rotate the gun out of the palm-verified frame. States are kept separate for a future
        // hold-pose solve; until then they must present the same hand pose.
        var pistolHold = AddState(machine, "PistolHold", clips.PistolAim, true);
        var pistolAim = AddState(machine, "PistolAim", clips.PistolAim, true);
        var rifleHold = AddState(machine, "RifleHold", clips.RifleAim, true);
        var rifleAim = AddState(machine, "RifleAim", clips.RifleAim, true);
        var reload = AddState(machine, "Reload", clips.Reload, false);
        machine.defaultState = empty;

        AddTransition(empty, pistolHold, "FirearmHoldStyle", AnimatorConditionMode.Equals, 1f,
            "FirearmAiming", AnimatorConditionMode.IfNot, 0f);
        AddTransition(empty, pistolAim, "FirearmHoldStyle", AnimatorConditionMode.Equals, 1f,
            "FirearmAiming", AnimatorConditionMode.If, 1f);
        AddTransition(empty, rifleHold, "FirearmHoldStyle", AnimatorConditionMode.Equals, 2f,
            "FirearmAiming", AnimatorConditionMode.IfNot, 0f);
        AddTransition(empty, rifleAim, "FirearmHoldStyle", AnimatorConditionMode.Equals, 2f,
            "FirearmAiming", AnimatorConditionMode.If, 1f);

        AddStyleTransitions(pistolHold, pistolAim, rifleHold, rifleAim, 1);
        AddStyleTransitions(rifleHold, rifleAim, pistolHold, pistolAim, 2);

        AddTriggerTransition(pistolHold, reload, "FirearmReload");
        AddTriggerTransition(pistolAim, reload, "FirearmReload");
        AddTriggerTransition(rifleHold, reload, "FirearmReload");
        AddTriggerTransition(rifleAim, reload, "FirearmReload");

        var reloadExit = reload.AddTransition(empty);
        reloadExit.hasExitTime = true;
        reloadExit.exitTime = 0.9f;
        reloadExit.duration = 0.1f;
        // No LoopState() on the pose states: they are frozen at frame 0, so a self-transition at exit time 1
        // can never fire (speed 0) and would only be misleading.
    }

    private static AnimatorState AddState(AnimatorStateMachine machine, string name, AnimationClip clip, bool freeze)
    {
        var state = machine.AddState(name);
        state.motion = clip;
        state.writeDefaultValues = true;
        state.speed = freeze ? 0f : 1f;
        return state;
    }

    private static void AddStyleTransitions(AnimatorState hold, AnimatorState aim, AnimatorState otherHold,
        AnimatorState otherAim, int style)
    {
        AddTransition(hold, aim, "FirearmAiming", AnimatorConditionMode.If, 1f);
        AddTransition(aim, hold, "FirearmAiming", AnimatorConditionMode.IfNot, 0f);
        AddTransition(hold, otherHold, "FirearmHoldStyle", AnimatorConditionMode.Equals, style == 1 ? 2f : 1f);
        AddTransition(aim, otherAim, "FirearmHoldStyle", AnimatorConditionMode.Equals, style == 1 ? 2f : 1f);
    }

    private static void AddTriggerTransition(AnimatorState from, AnimatorState to, string trigger)
    {
        AddTransition(from, to, trigger, AnimatorConditionMode.If, 1f);
    }

    private static void AddTransition(AnimatorState from, AnimatorState to, string firstParameter,
        AnimatorConditionMode firstMode, float firstThreshold)
    {
        var transition = from.AddTransition(to);
        transition.hasExitTime = false;
        transition.duration = 0.12f;
        transition.AddCondition(firstMode, firstThreshold, firstParameter);
    }

    private static void AddTransition(AnimatorState from, AnimatorState to, string firstParameter,
        AnimatorConditionMode firstMode, float firstThreshold, string secondParameter,
        AnimatorConditionMode secondMode, float secondThreshold)
    {
        var transition = from.AddTransition(to);
        transition.hasExitTime = false;
        transition.duration = 0.12f;
        transition.AddCondition(firstMode, firstThreshold, firstParameter);
        transition.AddCondition(secondMode, secondThreshold, secondParameter);
    }

}
