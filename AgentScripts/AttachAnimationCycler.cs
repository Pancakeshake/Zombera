using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Attaches <c>Zombera.Testing.AnimationCycler</c> to the retopo test character and authors a sequence that
///     walks the whole Zombie_Default state graph, so the rig can be watched playing every clip.
/// </summary>
/// <remarks>
///     <para>
///         The cycler is resolved by NAME through reflection rather than a direct type reference. It lives in
///         <c>Assets/01_Game/00_Framework/Testing/Scripts/</c> with no asmdef, so it is in Assembly-CSharp -
///         reachable from here in principle, but a direct reference would turn any future move into a compile
///         error in this probe. Reflection keeps the probe honest about the thing being probed.
///     </para>
///     <para>
///         Steps are chosen by reading the CONTROLLER rather than being hardcoded: an action is only emitted if
///         the matching parameter or state actually exists. A typo then produces a missing step that is
///         REPORTED, instead of a step that silently does nothing at runtime.
///     </para>
/// </remarks>
public static class AttachAnimationCycler
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/ZombieTest.unity";
    private const string ControllerPath = "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";
    private const string TargetRootName = "Nurse_Retopo";
    private const string CyclerTypeName = "Zombera.Testing.AnimationCycler";

    /// <summary>
    ///     Seconds each step waits before advancing. Public so a verification run can shorten it - 30 steps at
    ///     the shipping 2 s is a 60 s cycle, which does not fit inside the pipeline's 30 s command cap.
    /// </summary>
    public static float DefaultInterval = 2f;

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            return $"[FAIL] active scene is '{scene.path}', expected '{ScenePath}'";

        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
            return $"[FAIL] no controller at {ControllerPath}";

        var root = FindRoot(TargetRootName);
        if (root == null)
            return $"[FAIL] no root '{TargetRootName}' in the active scene";

        var animator = root.GetComponentInChildren<Animator>(true);
        if (animator == null)
            return $"[FAIL] no Animator under '{TargetRootName}'";
        if (animator.runtimeAnimatorController == null)
        {
            sb.AppendLine($"[warn] Animator had no controller; wiring '{controller.name}' first");
            animator.runtimeAnimatorController = controller;
        }

        var cyclerType = FindType(CyclerTypeName);
        if (cyclerType == null)
            return $"[FAIL] type '{CyclerTypeName}' not found in any loaded assembly";

        var states = CollectStateNames(controller);
        var parameters = controller.parameters.ToDictionary(p => p.name, p => p.type);
        sb.AppendLine($"controller '{controller.name}' states=[{string.Join(", ", states)}]");
        sb.AppendLine($"parameters=[{string.Join(", ", parameters.Keys)}]");

        var existing = root.GetComponent(cyclerType);
        var cycler = existing != null ? existing : root.AddComponent(cyclerType);
        sb.AppendLine($"cycler on '{root.name}': {(existing != null ? "already present (reconfiguring)" : "ADDED")} " +
                      $"type={cycler.GetType().FullName}");

        var steps = BuildSteps(cyclerType, states, parameters, sb);
        SetField(cycler, "steps", steps);
        SetField(cycler, "autoCycle", true);
        SetField(cycler, "loop", true);
        SetField(cycler, "defaultInterval", DefaultInterval);
        SetField(cycler, "currentStepIndex", 0);

        // Each step's waitTime is authored at the shipping 2 s cadence; scale it with the interval so a fast
        // verification run actually advances instead of waiting out per-step times that ignore the setting.
        var scale = DefaultInterval / 2f;
        if (Mathf.Abs(scale - 1f) > 0.001f)
            foreach (var step in steps)
                SetField(step, "waitTime", (float)GetField(step, "waitTime") * scale);

        sb.AppendLine($"authored {steps.Count} steps interval={DefaultInterval}s");

        EditorUtility.SetDirty(cycler);
        EditorSceneManager.MarkSceneDirty(scene);
        sb.AppendLine($"scene dirty={EditorSceneManager.GetActiveScene().isDirty} (NOT saved by this script)");

        return sb.ToString();
    }

    /// <summary>
    ///     Builds the step list against what the controller actually exposes.
    /// </summary>
    /// <remarks>
    ///     Triggers are used where the game itself uses them (<c>AttackTrigger</c> -> Attack -> Idle), because
    ///     those demonstrate the real transition graph including its return paths. <c>CrossFade</c> reaches the
    ///     states no trigger drives (CombatIdle, Locomotion, the three deaths), which is the only way to show
    ///     clips that would otherwise need gameplay events to appear.
    /// </remarks>
    private static System.Collections.IList BuildSteps(Type cyclerType, HashSet<string> states,
        Dictionary<string, AnimatorControllerParameterType> parameters, StringBuilder sb)
    {
        var stepType = FindType("Zombera.Testing.AnimationStep");
        if (stepType == null)
        {
            sb.AppendLine("[FAIL] Zombera.Testing.AnimationStep not found");
            return null;
        }

        var listType = typeof(List<>).MakeGenericType(stepType);
        var list = (System.Collections.IList)Activator.CreateInstance(listType);
        var skipped = new List<string>();

        // Trigger-driven steps: the transitions the game itself fires.
        AddTrigger(list, stepType, parameters, skipped, "AttackTrigger", 2.0f);
        AddTrigger(list, stepType, parameters, skipped, "AltAttackTrigger", 2.2f);
        AddTrigger(list, stepType, parameters, skipped, "HitTrigger", 1.4f);
        AddTrigger(list, stepType, parameters, skipped, "SpawnTrigger", 2.8f);

        // Float-driven steps: the locomotion blend tree, one direction at a time. Attacking a blend tree by
        // float rather than by state is deliberate - CrossFade to "Locomotion" would show one corner of it.
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityZ", 1f), ("VelocityX", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityZ", -1f), ("VelocityX", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", -1f), ("VelocityZ", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", 1f), ("VelocityZ", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", -0.7f), ("VelocityZ", 0.7f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", 0.7f), ("VelocityZ", 0.7f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", -0.7f), ("VelocityZ", -0.7f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", 0.7f), ("VelocityZ", -0.7f));
        // Park the blend tree before the state-based steps, or Speed stays high and Locomotion keeps winning.
        AddFloats(list, stepType, parameters, skipped, 1.5f, ("VelocityX", 0f), ("VelocityZ", 0f), ("Speed", 0f));

        // State-driven steps for what no parameter reaches.
        AddBool(list, stepType, parameters, skipped, "IsInCombat", true, 2.5f);
        if (states.Contains("CombatIdle"))
            AddCrossFade(list, stepType, skipped, "CombatIdle", 2.5f);
        AddBool(list, stepType, parameters, skipped, "IsInCombat", false, 1.5f);

        foreach (var death in new[] { "Dead1", "Dead2", "Dead3" })
            if (states.Contains(death))
                AddCrossFade(list, stepType, skipped, death, 2.6f);

        if (states.Contains("Idle"))
            AddCrossFade(list, stepType, skipped, "Idle", 1.6f);

        if (skipped.Count > 0)
            sb.AppendLine($"[note] skipped (absent from controller): {string.Join(", ", skipped)}");

        return list;
    }

    private static void AddTrigger(System.Collections.IList list, Type stepType,
        Dictionary<string, AnimatorControllerParameterType> parameters, List<string> skipped,
        string name, float wait)
    {
        if (!Has(parameters, name, AnimatorControllerParameterType.Trigger))
        {
            skipped.Add($"{name}(trigger)");
            return;
        }

        list.Add(MakeStep(stepType, "Trigger", name, 0f, false, wait));
    }

    private static void AddBool(System.Collections.IList list, Type stepType,
        Dictionary<string, AnimatorControllerParameterType> parameters, List<string> skipped,
        string name, bool value, float wait)
    {
        if (!Has(parameters, name, AnimatorControllerParameterType.Bool))
        {
            skipped.Add($"{name}(bool)");
            return;
        }

        list.Add(MakeStep(stepType, "SetBool", name, 0f, value, wait));
    }

    private static void AddFloats(System.Collections.IList list, Type stepType,
        Dictionary<string, AnimatorControllerParameterType> parameters, List<string> skipped,
        float wait, params (string Name, float Value)[] floats)
    {
        foreach (var (name, value) in floats)
        {
            if (!Has(parameters, name, AnimatorControllerParameterType.Float))
            {
                skipped.Add($"{name}(float)");
                continue;
            }

            list.Add(MakeStep(stepType, "SetFloat", name, value, false, wait));
        }
    }

    private static void AddCrossFade(System.Collections.IList list, Type stepType, List<string> skipped,
        string stateName, float wait)
    {
        if (stateName == null)
        {
            skipped.Add("null state");
            return;
        }

        list.Add(MakeStep(stepType, "CrossFade", stateName, 0f, false, wait));
    }

    private static bool Has(Dictionary<string, AnimatorControllerParameterType> parameters, string name,
        AnimatorControllerParameterType type)
    {
        return parameters.TryGetValue(name, out var actual) && actual == type;
    }

    private static object MakeStep(Type stepType, string actionType, string parameterName, float floatValue,
        bool boolValue, float waitTime)    {
        var step = Activator.CreateInstance(stepType);
        SetField(step, "actionType", Enum.Parse(FindType("Zombera.Testing.AnimationActionType"), actionType));
        SetField(step, "parameterName", parameterName);
        SetField(step, "floatValue", floatValue);
        SetField(step, "boolValue", boolValue);
        SetField(step, "waitTime", waitTime);
        return step;
    }

    private static HashSet<string> CollectStateNames(AnimatorController controller)
    {
        var names = new HashSet<string>();
        foreach (var layer in controller.layers)
            Collect(layer.stateMachine, names);
        return names;
    }

    private static void Collect(AnimatorStateMachine sm, HashSet<string> names)
    {
        if (sm == null)
            return;
        foreach (var s in sm.states)
            names.Add(s.state.name);
        foreach (var sub in sm.stateMachines)
            Collect(sub.stateMachine, names);
    }

    private static Type FindType(string fullName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType(fullName, false);
            if (t != null)
                return t;
        }

        return null;
    }

    private static void SetField(object target, string fieldName, object value)
    {
        if (target == null)
            return;
        var f = target.GetType().GetField(fieldName,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic);
        if (f != null)
            f.SetValue(target, value);
    }

    private static GameObject FindRoot(string name)
    {
        foreach (var go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name == name)
                return go;
        return null;
    }
}
