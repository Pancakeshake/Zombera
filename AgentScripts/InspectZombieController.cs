using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
///     Reports what Zombie_Default.controller actually drives - clips, which of them are Humanoid, and the
///     locomotion blend tree's thresholds - so a test character can be driven by it without guessing.
/// </summary>
public static class InspectZombieController
{
    private const string ControllerPath = "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";
    private const string RetopoFbx = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            sb.AppendLine($"[FAIL] no controller at {ControllerPath}");
            return sb.ToString();
        }

        sb.AppendLine($"controller '{controller.name}' layers={controller.layers.Length}");

        var clips = controller.animationClips.Where(c => c != null).Distinct().ToArray();
        sb.AppendLine($"clips referenced = {clips.Length}");
        foreach (var c in clips)
            sb.AppendLine($"    {c.name,-34} len={c.length,6:F3}s humanMotion={c.humanMotion,-5} " +
                          $"legacy={c.legacy,-5} curves={AnimationUtility.GetCurveBindings(c).Length,5} " +
                          $"path='{AssetDatabase.GetAssetPath(c)}'");

        foreach (var layer in controller.layers)
            DumpStateMachine(sb, layer.stateMachine, "  ");

        DumpParameters(sb, controller);

        DumpRetopoRig(sb);
        return sb.ToString();
    }

    private static void DumpParameters(StringBuilder sb, AnimatorController controller)
    {
        sb.AppendLine();
        sb.AppendLine("parameters:");
        foreach (var p in controller.parameters)
            sb.AppendLine($"    {p.name,-18} {p.type,-8} default={p.defaultFloat}");
    }

    private static void DumpRetopoRig(StringBuilder sb)
    {
        sb.AppendLine();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RetopoFbx);
        if (prefab == null)
        {
            sb.AppendLine($"[FAIL] no model at {RetopoFbx}");
            return;
        }

        var animator = prefab.GetComponentInChildren<Animator>(true);
        var smr = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        sb.AppendLine($"retopo '{prefab.name}'");
        sb.AppendLine($"    animator={(animator == null ? "none" : animator.name)} " +
                      $"avatar={(animator != null && animator.avatar != null ? animator.avatar.name : "none")} " +
                      $"isHuman={(animator != null && animator.avatar != null && animator.avatar.isHuman)} " +
                      $"controller={(animator == null || animator.runtimeAnimatorController == null ? "none" : animator.runtimeAnimatorController.name)}");
        sb.AppendLine($"    applyRootMotion={(animator != null && animator.applyRootMotion)} " +
                      $"cullingMode={(animator == null ? "-" : animator.cullingMode.ToString())} " +
                      $"updateMode={(animator == null ? "-" : animator.updateMode.ToString())}");
        if (animator != null && animator.avatar != null && animator.avatar.isHuman)
        {
            var hb = animator.avatar.humanDescription.human;
            sb.AppendLine($"    human bones mapped = {hb.Length}");
        }

        if (smr != null)
            sb.AppendLine($"    mesh={smr.sharedMesh.name} bones={smr.bones?.Length} " +
                          $"rootBone={smr.rootBone?.name} mat={(smr.sharedMaterial == null ? "none" : smr.sharedMaterial.name)}");
    }

    private static void DumpStateMachine(StringBuilder sb, AnimatorStateMachine sm, string indent)
    {
        if (sm == null)
            return;

        sb.AppendLine($"{indent}state machine '{sm.name}' " +
                      $"default={(sm.defaultState == null ? "NONE" : sm.defaultState.name)}");
        foreach (var s in sm.states)
        {
            var motion = s.state.motion;
            var kind = motion == null ? "none" : motion.GetType().Name;
            sb.AppendLine($"{indent}  state '{s.state.name}' speed={s.state.speed} motion={kind}" +
                          (motion is AnimationClip c ? $" clip='{c.name}'" : ""));

            if (motion is BlendTree bt)
                DumpBlendTree(sb, bt, indent + "      ", 0);
        }

        foreach (var t in sm.anyStateTransitions)
            sb.AppendLine($"{indent}  ANY -> {(t.destinationState == null ? "?" : t.destinationState.name)} " +
                          $"[{Conditions(t)}] exitTime={t.hasExitTime} dur={t.duration}");

        foreach (var cs in sm.states)
        foreach (var t in cs.state.transitions)
            sb.AppendLine($"{indent}  {cs.state.name} -> " +
                          $"{(t.destinationState == null ? (t.isExit ? "EXIT" : "?") : t.destinationState.name)} " +
                          $"[{Conditions(t)}] exitTime={t.hasExitTime} dur={t.duration}");

        foreach (var sub in sm.stateMachines)
            DumpStateMachine(sb, sub.stateMachine, indent + "  ");
    }

    private static void DumpBlendTree(StringBuilder sb, BlendTree bt, string indent, int depth)
    {
        if (depth > 3)
            return;

        var p = bt.blendParameter;
        var py = bt.blendParameterY;
        sb.AppendLine($"{indent}blendTree '{bt.name}' type={bt.blendType} " +
                      $"param='{p}'" + (string.IsNullOrEmpty(py) ? "" : $" paramY='{py}'"));
        foreach (var child in bt.children)
        {
            var m = child.motion;
            if (m is BlendTree nested)
            {
                DumpBlendTree(sb, nested, indent + "  ", depth + 1);
                continue;
            }

            sb.AppendLine($"{indent}  child thresh={child.threshold:F3} " +
                          $"pos=({child.position.x:F2},{child.position.y:F2}) " +
                          $"motion={(m == null ? "none" : m.name)} " +
                          $"timeScale={child.timeScale} mir={child.mirror}");
        }
    }

    private static string Conditions(AnimatorStateTransition t)
    {
        if (t.conditions.Length == 0)
            return "no conditions";
        return string.Join(", ", t.conditions.Select(c => $"{c.parameter} {c.mode} {c.threshold}"));
    }
}
