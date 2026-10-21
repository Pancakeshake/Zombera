using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Wires the Zombie_Default controller onto the retopo test character in ZombieTest.unity and proves the
///     rig actually deforms under those clips.
/// </summary>
/// <remarks>
///     <para>
///         The object this targets is <b>not saved in the scene file</b> - ZombieTest.unity has three roots
///         (Player, Directional Light, Nurse_Zombie) and the retopo character exists only as an unsaved live
///         object. So this runs against the OPEN scene and reports "not found" rather than trying to edit the
///         asset. It marks the scene dirty so the change is visible in the Hierarchy, and deliberately does
///         NOT save: ZombieTest has a history as a ~1.7 GB scene and is regenerated work.
///     </para>
///     <para>
///         The deform check is the point of the exercise. Assigning a controller and reading
///         <c>runtimeAnimatorController != null</c> only proves a reference was set - it is exactly the
///         evidence that was hollow for <c>Zombie_Nurse.prefab</c>, which reports maxStretch=1.000x and no
///         movement at all under the same clips. So sample the clips in place and measure whether the BAKED
///         mesh moves.
///     </para>
/// </remarks>
public static class WireRetopoAnimation
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/ZombieTest.unity";
    private const string ControllerPath = "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";
    private const string TargetRootName = "Nurse_Retopo";

    /// <remarks>
    ///     Order matters: the LAST entry is the one <see cref="RunPosed" /> leaves applied, and it should be a
    ///     STANDING clip. Holding a death clip produces a face-down pose, which renders as a sprawled shape
    ///     that says very little about whether the skinning is right.
    /// </remarks>
    private static readonly string[] ProbeClips =
        { "Armature|Zombie_Idle_Loop", "Zombie_Bite", "Armature_Death01", "Zombie_Walk_Fwd_Loop" };

    /// <summary>
    ///     Runtime-only flag read by <see cref="Run" />. When true the LAST probe clip is left applied instead
    ///     of being cleared, so a screenshot taken straight afterwards shows that pose rather than the bind
    ///     pose. It is a static field because run_script entry points take a fixed signature.
    /// </summary>
    /// <remarks>
    ///     Without this, a render is a trap: <c>AnimationMode.StopAnimationMode()</c> reverts the mesh to rest,
    ///     so every screenshot would show a T-posed character and read as "the wiring did not take".
    /// </remarks>
    public static bool KeepPosed;

    /// <summary>Re-runs the wiring and deform check, leaving the final probe clip held for a render.</summary>
    public static string RunPosed()
    {
        KeepPosed = true;
        return Run();
    }

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            sb.AppendLine($"[FAIL] no AnimatorController at {ControllerPath}");
            return Finish(sb);
        }

        var scene = EditorSceneManager.GetActiveScene();
        sb.AppendLine($"active scene '{scene.name}' path='{scene.path}' dirty={scene.isDirty}");
        if (scene.path != ScenePath)
        {
            sb.AppendLine($"[FAIL] expected '{ScenePath}' to be the ACTIVE scene; refusing to edit another one");
            return Finish(sb);
        }

        var root = FindRoot(TargetRootName);
        if (root == null)
        {
            sb.AppendLine($"[FAIL] no root GameObject named '{TargetRootName}' in the active scene.");
            sb.AppendLine("       It is an unsaved live object - re-add the FBX to the scene and re-run.");
            return Finish(sb);
        }

        var animator = root.GetComponentInChildren<Animator>(true);
        var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (animator == null || smr == null)
        {
            sb.AppendLine($"[FAIL] animator={(animator != null)} skinnedMesh={(smr != null)} on '{root.name}'");
            return Finish(sb);
        }

        sb.AppendLine();
        sb.AppendLine($"target '{Path(root.transform)}'");
        sb.AppendLine($"  BEFORE avatar={(animator.avatar == null ? "none" : animator.avatar.name)} " +
                      $"isHuman={(animator.avatar != null && animator.avatar.isHuman)} " +
                      $"controller={(animator.runtimeAnimatorController == null ? "none" : animator.runtimeAnimatorController.name)} " +
                      $"applyRootMotion={animator.applyRootMotion}");

        // A Generic clip cannot drive a Humanoid rig and would sample as a silent no-op - every pose would
        // come back identical to rest, which reads as "the rig does not move" rather than "wrong clip type".
        if (animator.avatar == null || !animator.avatar.isHuman)
        {
            sb.AppendLine("[FAIL] avatar is not Humanoid - Humanoid clips cannot drive this rig");
            return Finish(sb);
        }

        Undo.RecordObject(animator, "Wire retopo zombie animation");
        animator.runtimeAnimatorController = controller;
        // All 17 clips carry root motion; the runtime driver clears this anyway
        // (ZombieAnimationController.AnimatorRuntime.cs:177) and the game moves the agent, not the clip.
        animator.applyRootMotion = false;
        EditorUtility.SetDirty(animator);
        EditorSceneManager.MarkSceneDirty(scene);

        sb.AppendLine($"  AFTER  controller={animator.runtimeAnimatorController.name} " +
                      $"applyRootMotion={animator.applyRootMotion}");
        sb.AppendLine($"  scene dirty={scene.isDirty} (NOT saved - ZombieTest is regenerated work)");
        sb.AppendLine($"  activeInHierarchy={root.activeInHierarchy} " +
                      $"localToWorldLossyScale={smr.transform.lossyScale} " +
                      $"worldPos={smr.transform.position}");
        sb.AppendLine($"  smr bounds(local)={smr.localBounds.center}/{smr.localBounds.size}");
        sb.AppendLine($"  bounds in WORLD at rest={WorldBounds(smr)}");

        AppendDeformCheck(sb, root, animator, smr, controller);
        AppendInventory(sb, root);
        return Finish(sb);
    }

    /// <summary>
    ///     Lists the target's hierarchy and components, so a save can be judged rather than assumed.
    /// </summary>
    /// <remarks>
    ///     The point is to spot anything hand-added in the Inspector that this script did not put there -
    ///     a script component, a collider, a <c>ZombieAnimationController</c>. Those are the things that would
    ///     justify saving or not saving the scene, and none of them are visible from a controller reference.
    /// </remarks>
    private static void AppendInventory(StringBuilder sb, GameObject root)
    {
        sb.AppendLine();
        sb.AppendLine($"hierarchy of '{root.name}':");
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var indent = new string(' ', 2 * Depth(t, root.transform));
            var names = new List<string>();
            foreach (var c in t.GetComponents<Component>())
                names.Add(c == null ? "<missing script>" : c.GetType().Name);

            sb.AppendLine($"  {indent}{t.name}  [{string.Join(", ", names)}]");
        }
    }

    private static int Depth(Transform t, Transform stopAt)
    {
        var d = 0;
        for (var p = t.parent; p != null && p != stopAt; p = p.parent)
            d++;
        return d;
    }

    /// <summary>
    ///     Samples clips in place and reports whether the baked mesh bounds actually move.
    /// </summary>
    /// <remarks>
    ///     <c>AnimationMode</c> rather than play mode: it needs no domain reload, cannot be defeated by the
    ///     unsaved scene, and leaves the scene as it found it once <c>StopAnimationMode</c> runs. Bounds are
    ///     compared in WORLD space because <c>BakeMesh</c> returns vertices in the SkinnedMeshRenderer's local
    ///     space and this rig's armature imports at object scale 100 - a local-space comparison against a
    ///     fixed epsilon would be meaningless.
    /// </remarks>
    private static void AppendDeformCheck(StringBuilder sb, GameObject root, Animator animator,
        SkinnedMeshRenderer smr, AnimatorController controller)
    {
        var clips = controller.animationClips;
        var byName = new Dictionary<string, AnimationClip>();
        foreach (var c in clips)
            if (c != null)
                byName[c.name] = c;

        sb.AppendLine();
        sb.AppendLine($"deform check (rest bounds size={WorldBounds(smr).size})");

        var generic = 0;
        foreach (var c in clips)
            if (c != null && !c.humanMotion && !c.legacy)
                generic++;
        sb.AppendLine($"  clips={clips.Length} nonHumanMotion={generic} " +
                      (generic == 0 ? "(all retargetable)" : "(a Generic clip cannot drive this rig)"));

        foreach (var name in ProbeClips)
        {
            if (!byName.TryGetValue(name, out var clip))
            {
                sb.AppendLine($"  {name,-28} MISSING from controller");
                continue;
            }

            var hold = KeepPosed && name == ProbeClips[ProbeClips.Length - 1];
            AnimationMode.StartAnimationMode();
            try
            {
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(root, clip, Mathf.Clamp(clip.length * 0.5f, 0f, clip.length));
                AnimationMode.EndSampling();

                var bounds = WorldBounds(smr);
                sb.AppendLine($"  {name,-28} len={clip.length,6:F3}s humanMotion={clip.humanMotion,-5} " +
                              $"y {bounds.min.y,8:F4}..{bounds.max.y,8:F4} size={bounds.size}" +
                              (hold ? "   <- LEFT APPLIED for the next render" : ""));
            }
            finally
            {
                // Holding the pose means deliberately NOT stopping animation mode, so the next screenshot
                // shows that pose instead of the bind pose.
                if (!hold)
                    AnimationMode.StopAnimationMode();
            }
        }
    }

    private static GameObject FindRoot(string name)
    {
        foreach (var go in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name == name)
                return go;
        return null;
    }

    private static Bounds WorldBounds(SkinnedMeshRenderer smr)
    {
        var mesh = new Mesh();
        try
        {
            // BakeMesh gives the DEFORMED vertices; sharedMesh.vertices is always the bind pose.
            smr.BakeMesh(mesh, true);
            var v = mesh.vertices;
            if (v.Length == 0)
                return new Bounds();
            var toWorld = smr.transform.localToWorldMatrix;
            var b = new Bounds(toWorld.MultiplyPoint3x4(v[0]), Vector3.zero);
            for (var i = 1; i < v.Length; i++)
                b.Encapsulate(toWorld.MultiplyPoint3x4(v[i]));
            return b;
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static string Path(Transform t)
    {
        var s = t.name;
        for (var p = t.parent; p != null; p = p.parent)
            s = p.name + "/" + s;
        return s;
    }

    private static string Finish(StringBuilder sb)
    {
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
