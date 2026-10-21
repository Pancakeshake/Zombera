using System;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Injects the shared 30-step <c>AnimationCycler</c> sequence into any Animator in the active scene, and
///     reports every step it writes.
/// </summary>
/// <remarks>
///     <para>
///         Generic over the target because the point of the exercise is that BOTH the original zombie and the
///         retopo replacement run the SAME sequence - a demo whose two halves differ is not a comparison. The
///         sequence is rebuilt from the controller rather than copied between objects, so each target's steps
///         are validated against what its own Animator actually exposes.
///     </para>
///     <para>
///         The cycler type is resolved by name via reflection. It sits in Assembly-CSharp (no asmdef), so a
///         direct reference would compile today but turn any future move of that file into a compile error in
///         a throwaway probe.
///     </para>
/// </remarks>
public static class WireZombieDemoCycler
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/ZombieTest.unity";
    private const string ControllerPath = "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";
    private const string CyclerTypeName = "Zombera.Testing.AnimationCycler";
    private const string StepTypeName = "Zombera.Testing.AnimationStep";
    private const string EnumTypeName = "Zombera.Testing.AnimationActionType";

    /// <summary>Root objects to wire. Keep in sync with what the scene actually contains.</summary>
    public static string[] Targets = { "Nurse_Retopo" };

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            return $"[FAIL] active scene is '{scene.path}', expected '{ScenePath}'";

        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
            return $"[FAIL] no controller at {ControllerPath}";

        var cyclerType = FindType(CyclerTypeName);
        var stepType = FindType(StepTypeName);
        if (cyclerType == null || stepType == null)
            return $"[FAIL] cycler={cyclerType != null} step={stepType != null}";

        var states = CollectStateNames(controller);
        var parameters = controller.parameters.ToDictionary(p => p.name, p => p.type);

        foreach (var targetName in Targets)
        {
            var root = FindRoot(targetName);
            sb.AppendLine();
            sb.AppendLine($"=== '{targetName}' ===");
            if (root == null)
            {
                sb.AppendLine("  [SKIP] not a root object in the active scene");
                continue;
            }

            var animator = root.GetComponentInChildren<Animator>(true);
            if (animator == null)
            {
                sb.AppendLine("  [SKIP] no Animator under this object - nothing to drive");
                continue;
            }

            sb.AppendLine($"  animator on '{animator.gameObject.name}' " +
                          $"avatar={(animator.avatar == null ? "none" : animator.avatar.name)} " +
                          $"isHuman={(animator.avatar != null && animator.avatar.isHuman)} " +
                          $"controller={(animator.runtimeAnimatorController == null ? "none" : animator.runtimeAnimatorController.name)}");

            if (animator.avatar == null || !animator.avatar.isHuman)
            {
                sb.AppendLine("  [SKIP] avatar is not Humanoid - clips would not retarget");
                continue;
            }

            var host = animator.gameObject;
            var cycler = host.GetComponent(cyclerType) ?? host.AddComponent(cyclerType);
            var steps = BuildSteps(stepType, states, parameters, sb);
            SetField(cycler, "steps", steps);
            SetField(cycler, "autoCycle", true);
            SetField(cycler, "loop", true);
            SetField(cycler, "defaultInterval", 2f);
            SetField(cycler, "currentStepIndex", 0);

            EditorUtility.SetDirty(cycler);
            sb.AppendLine($"  cycler on '{host.name}' steps={steps.Count}");

            var i = 0;
            foreach (var step in steps)
                sb.AppendLine($"    [{i++,2}] {GetField(step, "actionType"),-10} " +
                              $"'{GetField(step, "parameterName")}' " +
                              $"float={GetField(step, "floatValue")} " +
                              $"bool={GetField(step, "boolValue")} " +
                              $"wait={GetField(step, "waitTime")}");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        sb.AppendLine();
        sb.AppendLine($"scene dirty={EditorSceneManager.GetActiveScene().isDirty} (NOT saved by this script)");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Builds the step list against what the controller exposes, skipping anything absent and saying so.
    /// </summary>
    /// <remarks>
    ///     Triggers are used where the game itself uses them (<c>AttackTrigger</c> -&gt; Attack -&gt; Idle), so
    ///     the demo exercises real transitions including their return paths. <c>CrossFade</c> reaches the states
    ///     no parameter drives (CombatIdle, the three deaths), which would otherwise need gameplay events.
    /// </remarks>
    private static System.Collections.IList BuildSteps(Type stepType, System.Collections.Generic.HashSet<string> states,
        System.Collections.Generic.Dictionary<string, AnimatorControllerParameterType> parameters, StringBuilder sb)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(
            typeof(System.Collections.Generic.List<>).MakeGenericType(stepType));
        var skipped = new System.Collections.Generic.List<string>();

        AddTrigger(list, stepType, parameters, skipped, "AttackTrigger", 2.0f);
        AddTrigger(list, stepType, parameters, skipped, "AltAttackTrigger", 2.2f);
        AddTrigger(list, stepType, parameters, skipped, "HitTrigger", 1.4f);
        AddTrigger(list, stepType, parameters, skipped, "SpawnTrigger", 2.8f);

        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityZ", 1f), ("VelocityX", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityZ", -1f), ("VelocityX", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", -1f), ("VelocityZ", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", 1f), ("VelocityZ", 0f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", -0.7f), ("VelocityZ", 0.7f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", 0.7f), ("VelocityZ", 0.7f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", -0.7f), ("VelocityZ", -0.7f));
        AddFloats(list, stepType, parameters, skipped, 2.0f, ("VelocityX", 0.7f), ("VelocityZ", -0.7f));
        // Park the blend tree last, or Speed stays high and Locomotion keeps winning over the states below.
        AddFloats(list, stepType, parameters, skipped, 1.5f, ("VelocityX", 0f), ("VelocityZ", 0f), ("Speed", 0f));

        AddBool(list, stepType, parameters, skipped, "IsInCombat", true, 2.5f);
        if (states.Contains("CombatIdle")) AddCrossFade(list, stepType, skipped, "CombatIdle", 2.5f);
        AddBool(list, stepType, parameters, skipped, "IsInCombat", false, 1.5f);

        foreach (var death in new[] { "Dead1", "Dead2", "Dead3" })
            if (states.Contains(death))
                AddCrossFade(list, stepType, skipped, death, 2.6f);

        if (states.Contains("Idle")) AddCrossFade(list, stepType, skipped, "Idle", 1.6f);

        if (skipped.Count > 0)
            sb.AppendLine($"[note] skipped (absent): {string.Join(", ", skipped)}");

        return list;
    }

    private static void AddTrigger(System.Collections.IList list, Type stepType,
        System.Collections.Generic.Dictionary<string, AnimatorControllerParameterType> parameters,
        System.Collections.Generic.List<string> skipped, string name, float wait)
    {
        if (!Has(parameters, name, AnimatorControllerParameterType.Trigger)) { skipped.Add(name + "(trigger)"); return; }
        list.Add(MakeStep(stepType, "Trigger", name, 0f, false, wait));
    }

    private static void AddBool(System.Collections.IList list, Type stepType,
        System.Collections.Generic.Dictionary<string, AnimatorControllerParameterType> parameters,
        System.Collections.Generic.List<string> skipped, string name, bool value, float wait)
    {
        if (!Has(parameters, name, AnimatorControllerParameterType.Bool)) { skipped.Add(name + "(bool)"); return; }
        list.Add(MakeStep(stepType, "SetBool", name, 0f, value, wait));
    }

    private static void AddFloats(System.Collections.IList list, Type stepType,
        System.Collections.Generic.Dictionary<string, AnimatorControllerParameterType> parameters,
        System.Collections.Generic.List<string> skipped, float wait, params (string Name, float Value)[] floats)
    {
        foreach (var (name, value) in floats)
        {
            if (!Has(parameters, name, AnimatorControllerParameterType.Float)) { skipped.Add(name + "(float)"); continue; }
            list.Add(MakeStep(stepType, "SetFloat", name, value, false, wait));
        }
    }

    private static void AddCrossFade(System.Collections.IList list, Type stepType,
        System.Collections.Generic.List<string> skipped, string stateName, float wait)
    {
        list.Add(MakeStep(stepType, "CrossFade", stateName, 0f, false, wait));
    }

    private static bool Has(System.Collections.Generic.Dictionary<string, AnimatorControllerParameterType> p,
        string name, AnimatorControllerParameterType type)
    {
        return p.TryGetValue(name, out var actual) && actual == type;
    }

    private static object MakeStep(Type stepType, string actionType, string parameterName, float floatValue,
        bool boolValue, float waitTime)
    {
        var step = Activator.CreateInstance(stepType);
        SetField(step, "actionType", Enum.Parse(FindType(EnumTypeName), actionType));
        SetField(step, "parameterName", parameterName);
        SetField(step, "floatValue", floatValue);
        SetField(step, "boolValue", boolValue);
        SetField(step, "waitTime", waitTime);
        return step;
    }

    private static System.Collections.Generic.HashSet<string> CollectStateNames(AnimatorController controller)
    {
        var names = new System.Collections.Generic.HashSet<string>();
        foreach (var layer in controller.layers)
            Collect(layer.stateMachine, names);
        return names;
    }

    private static void Collect(AnimatorStateMachine sm, System.Collections.Generic.HashSet<string> names)
    {
        if (sm == null) return;
        foreach (var s in sm.states) names.Add(s.state.name);
        foreach (var sub in sm.stateMachines) Collect(sub.stateMachine, names);
    }

    private static Type FindType(string fullName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType(fullName, false);
            if (t != null) return t;
        }

        return null;
    }

    private static object GetField(object target, string fieldName)
    {
        if (target == null) return null;
        var f = target.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic);
        return f?.GetValue(target);
    }

    private static void SetField(object target, string fieldName, object value)
    {
        if (target == null) return;
        var f = target.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic);
        f?.SetValue(target, value);
    }

    private static GameObject FindRoot(string name)
    {
        foreach (var go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name == name)
                return go;
        return null;
    }
}
