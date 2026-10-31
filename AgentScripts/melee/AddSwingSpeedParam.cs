// run_script entry: adds the Float SwingSpeed parameter to Player_Default.controller and points every
// catalog Attack_* state at it. Idempotent; saves ONLY that controller with AssetDatabase.SaveAssetIfDirty,
// never SaveAssets. The controller is gitignored, so this script is how it is rebuilt on a checkout.
//   unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/melee/AddSwingSpeedParam.cs --entry AddSwingSpeedParam.DryRun
//   ... --entry AddSwingSpeedParam.Run
//   ... --entry AddSwingSpeedParam.Verify
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Zombera.Combat;

public static class AddSwingSpeedParam
{
    private const string ControllerPath = "Assets/02_Shared/Animations/Players/Player_Default.controller";
    private const string ParameterName = "SwingSpeed";
    private const string CatalogStatePrefix = "Attack_";
    private const string RequiredStateName = "Attack_Sword_HeavyD";

    private sealed class Plan
    {
        public readonly List<string> CatalogStates = new List<string>();

        public readonly Dictionary<string, AnimatorState> Found =
            new Dictionary<string, AnimatorState>(StringComparer.Ordinal);

        public readonly List<string> Missing = new List<string>();
        public readonly List<AnimatorState> ToWire = new List<AnimatorState>();
        public bool ParameterExists;
        public bool ParameterIsFloat;
        public float ParameterDefault;
    }

    public static void DryRun()
    {
        var controller = LoadController();
        if (controller == null) return;

        var plan = BuildPlan(controller);
        Debug.Log("[AddSwingSpeedParam] DRY RUN - writes nothing");
        Report(plan);
    }

    public static void Run()
    {
        var controller = LoadController();
        if (controller == null) return;

        var plan = BuildPlan(controller);
        if (!Report(plan)) return;

        var changed = Apply(controller, plan);
        if (changed)
        {
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
        }

        Debug.Log($"[AddSwingSpeedParam] OK attackStates={plan.CatalogStates.Count} " +
                  $"parameter={(plan.ParameterExists ? "already present" : "added Float default 1")} " +
                  $"statesWired={plan.ToWire.Count} " +
                  $"save={(changed ? ControllerPath : "not needed (already up to date)")}");
    }

    public static void Verify()
    {
        var controller = LoadController();
        if (controller == null) return;

        var plan = BuildPlan(controller);
        var problems = 0;
        Debug.Log($"[AddSwingSpeedParam] VERIFY {ControllerPath}");

        problems += VerifyParameter(plan);
        for (var i = 0; i < plan.CatalogStates.Count; i++)
            problems += VerifyState(plan, plan.CatalogStates[i]);

        if (problems == 0)
            Debug.Log($"[AddSwingSpeedParam] VERIFY PASS attackStates={plan.CatalogStates.Count} " +
                      $"parameter='{ParameterName}'");
        else
            Debug.LogError($"[AddSwingSpeedParam] VERIFY FAIL problems={problems}");
    }

    private static int VerifyParameter(Plan plan)
    {
        if (!plan.ParameterExists)
        {
            Debug.LogError($"[AddSwingSpeedParam] parameter '{ParameterName}' is MISSING");
            return 1;
        }

        if (!plan.ParameterIsFloat)
        {
            Debug.LogError($"[AddSwingSpeedParam] parameter '{ParameterName}' is not a Float");
            return 1;
        }

        if (plan.ParameterDefault != 1f)
        {
            Debug.LogError($"[AddSwingSpeedParam] parameter '{ParameterName}' default is " +
                           $"{plan.ParameterDefault}, expected 1");
            return 1;
        }

        Debug.Log($"  parameter '{ParameterName}': Float default={plan.ParameterDefault}");
        return 0;
    }

    private static int VerifyState(Plan plan, string stateName)
    {
        if (!plan.Found.TryGetValue(stateName, out var state))
        {
            Debug.LogError($"  state '{stateName}': MISSING");
            return 1;
        }

        Debug.Log($"  state '{stateName}': speed={state.speed} " +
                  $"speedParameterActive={state.speedParameterActive} speedParameter='{state.speedParameter}'");

        if (!NeedsWiring(state)) return 0;

        Debug.LogError($"  state '{stateName}' does not read '{ParameterName}' " +
                       "(speedParameter='" + state.speedParameter + "' active=" + state.speedParameterActive + ")");
        return 1;
    }

    private static Plan BuildPlan(AnimatorController controller)
    {
        var plan = new Plan();
        plan.CatalogStates.AddRange(CollectCatalogAttackStates());

        var layerZero = CollectLayerZeroStates(controller);
        for (var i = 0; i < plan.CatalogStates.Count; i++)
        {
            var stateName = plan.CatalogStates[i];
            if (!layerZero.TryGetValue(stateName, out var state))
            {
                plan.Missing.Add(stateName);
                continue;
            }

            plan.Found[stateName] = state;
            if (NeedsWiring(state)) plan.ToWire.Add(state);
        }

        var parameters = controller.parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name != ParameterName) continue;

            plan.ParameterExists = true;
            plan.ParameterIsFloat = parameters[i].type == AnimatorControllerParameterType.Float;
            plan.ParameterDefault = parameters[i].defaultFloat;
            break;
        }

        return plan;
    }

    private static bool Report(Plan plan)
    {
        ReportParameter(plan);
        for (var i = 0; i < plan.CatalogStates.Count; i++) ReportState(plan, plan.CatalogStates[i]);

        if (plan.Missing.Count > 0)
        {
            Debug.LogError("[AddSwingSpeedParam] MISSING catalog attack state(s) on layer 0: " +
                           string.Join(", ", plan.Missing) + " - refusing to touch the controller.");
            return false;
        }

        if (plan.ParameterExists && !plan.ParameterIsFloat)
        {
            Debug.LogError($"[AddSwingSpeedParam] parameter '{ParameterName}' exists but is not a Float - " +
                           "refusing to touch the controller.");
            return false;
        }

        return true;
    }

    private static void ReportParameter(Plan plan)
    {
        if (!plan.ParameterExists)
            Debug.Log($"  parameter '{ParameterName}': would add Float, default 1");
        else
            Debug.Log($"  parameter '{ParameterName}': exists type=" +
                      $"{(plan.ParameterIsFloat ? "Float" : "NOT Float")} default={plan.ParameterDefault}");
    }

    private static void ReportState(Plan plan, string stateName)
    {
        if (!plan.Found.TryGetValue(stateName, out var state))
        {
            Debug.LogWarning($"  state '{stateName}': MISSING");
            return;
        }

        if (!NeedsWiring(state))
        {
            Debug.Log($"  state '{stateName}': already speedParameter='{state.speedParameter}' " +
                      $"speedParameterActive={state.speedParameterActive} (speed {state.speed})");
            return;
        }

        Debug.Log($"  state '{stateName}': would set speedParameter='{ParameterName}' " +
                  $"speedParameterActive=true (speed stays {state.speed})");
    }

    private static bool Apply(AnimatorController controller, Plan plan)
    {
        var changed = false;

        if (!plan.ParameterExists)
        {
            controller.AddParameter(ParameterName, AnimatorControllerParameterType.Float);
            SetParameterDefault(controller, ParameterName, 1f);
            changed = true;
        }

        for (var i = 0; i < plan.ToWire.Count; i++)
        {
            var state = plan.ToWire[i];
            state.speedParameter = ParameterName;
            state.speedParameterActive = true;
            changed = true;
        }

        return changed;
    }

    private static void SetParameterDefault(AnimatorController controller, string parameterName, float value)
    {
        var parameters = controller.parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name != parameterName) continue;

            parameters[i].defaultFloat = value;
            controller.parameters = parameters;
            return;
        }
    }

    private static bool NeedsWiring(AnimatorState state)
    {
        return !state.speedParameterActive || state.speedParameter != ParameterName;
    }

    /// <summary>The catalog's player attack states. Attack/AttackAlt are zombie-only and deliberately excluded.</summary>
    private static List<string> CollectCatalogAttackStates()
    {
        var names = new List<string>();
        var rows = CombatSwingCatalog.Rows;
        for (var i = 0; i < rows.Length; i++)
        {
            var stateName = rows[i] != null ? rows[i].StateName : null;
            if (string.IsNullOrEmpty(stateName)) continue;
            if (!stateName.StartsWith(CatalogStatePrefix, StringComparison.Ordinal)) continue;
            if (!names.Contains(stateName)) names.Add(stateName);
        }

        if (!names.Contains(RequiredStateName)) names.Add(RequiredStateName);
        return names;
    }

    private static Dictionary<string, AnimatorState> CollectLayerZeroStates(AnimatorController controller)
    {
        var states = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
        if (controller.layers.Length == 0) return states;

        CollectStates(controller.layers[0].stateMachine, states);
        return states;
    }

    private static void CollectStates(AnimatorStateMachine machine, Dictionary<string, AnimatorState> states)
    {
        if (machine == null) return;

        var children = machine.states;
        for (var i = 0; i < children.Length; i++)
        {
            var state = children[i].state;
            if (state != null) states[state.name] = state;
        }

        var machines = machine.stateMachines;
        for (var i = 0; i < machines.Length; i++) CollectStates(machines[i].stateMachine, states);
    }

    private static AnimatorController LoadController()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null) Debug.LogError($"[AddSwingSpeedParam] controller not found: {ControllerPath}");

        return controller;
    }
}
