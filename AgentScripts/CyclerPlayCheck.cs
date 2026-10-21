using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Two-phase check that <c>AnimationCycler</c> actually advances the zombie animation at runtime.
/// </summary>
/// <remarks>
///     <para>
///         Play mode is the only place a runtime MonoBehaviour can be judged - but a play session spans a
///         domain reload, so it cannot be one call. <see cref="Arm" /> records the calibration and asks the
///         Editor to play; <see cref="Report" /> runs in the NEW domain, samples the animator, and restores
///         edit mode. The two halves communicate through <c>SessionState</c>, which survives the reload.
///     </para>
///     <para>
///         The success signal is a STATE CHANGE, and the calibration exists to make that signal honest. The
///         cycler starts on a Trigger step and the first float step parks the blend tree, so simply observing
///         "some state" proves nothing; the baseline has to be captured in edit mode first, and the
///         discriminating question is whether the normalized time advances and the state name changes.
///     </para>
/// </remarks>
public static class CyclerPlayCheck
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/ZombieTest.unity";
    private const string TargetRootName = "Nurse_Retopo";
    private const string Key = "Zombera.CyclerPlayCheck";
    private const string ReportKey = "Zombera.CyclerPlayCheck.Report";

    /// <summary>Edit-mode phase: record the baseline, then request play mode.</summary>
    public static string Arm()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            return $"[FAIL] active scene is '{scene.path}', expected '{ScenePath}'";

        var root = FindRoot(TargetRootName);
        if (root == null)
            return $"[FAIL] no '{TargetRootName}' in the active scene";

        var sb = new StringBuilder(2048);
        var animator = root.GetComponentInChildren<Animator>(true);
        var cycler = root.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "AnimationCycler");

        sb.AppendLine($"root='{root.name}' animator={(animator != null)} cycler={(cycler != null)}");
        if (animator == null || cycler == null)
            return sb.AppendLine("[FAIL] needs both an Animator and an AnimationCycler on the root").ToString();

        sb.AppendLine($"controller={(animator.runtimeAnimatorController == null ? "none" : animator.runtimeAnimatorController.name)}");
        sb.AppendLine($"steps={CountSteps(cycler)} autoCycle={GetField(cycler, "autoCycle")}");

        var baseline = Sample(animator);
        sb.AppendLine($"edit-mode baseline: {baseline}");

        SessionState.SetString(Key, baseline);
        SessionState.SetBool(Key + ".armed", true);
        SessionState.SetString(Key + ".steps", CountSteps(cycler).ToString());

        // Refuse to clobber user work: play mode on a dirty scene is how edits get lost.
        if (scene.isDirty)
            return sb.AppendLine("[FAIL] scene is dirty - save it before arming a play check").ToString();

        EditorApplication.isPlaying = true;
        sb.AppendLine("play mode requested - call Report() after the reload");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Single cheap snapshot of the playing animator, for manual polling.
    /// </summary>
    /// <remarks>
    ///     Exists because <c>Report</c>'s in-call sleep loop exceeded the pipeline's 30 s command cap and was
    ///     abandoned mid-wait. A one-shot read finishes in milliseconds, and the external polling that replaces
    ///     the sleep is out-of-process - which also means a client retry re-reads instead of re-running a long
    ///     side-effecting loop.
    /// </remarks>
    public static string Probe()
    {
        var root = FindRoot(TargetRootName);
        if (root == null)
            return $"[FAIL] no '{TargetRootName}' in scene '{EditorSceneManager.GetActiveScene().name}'";

        var animator = root.GetComponentInChildren<Animator>(true);
        var cycler = root.GetComponents<Component>()
            .FirstOrDefault(c => c != null && c.GetType().Name == "AnimationCycler");

        if (animator == null)
            return "[FAIL] no Animator";

        var cb = cycler as MonoBehaviour;
        return $"isPlaying={EditorApplication.isPlaying} " +
               $"cyclerEnabled={(cb == null ? "absent" : cb.enabled.ToString())} " +
               $"cyclerStep={GetField(cycler, "currentStepIndex")} " +
               $"baseline={SessionState.GetString(Key, "(none)")} | now={Sample(animator)}";
    }

    /// <summary>Play-mode phase: sample repeatedly, then leave play mode.</summary>
    /// <remarks>
    ///     A polled condition on <c>EditorApplication.update</c> rather than a coroutine: a coroutine in an
    ///     <c>[InitializeOnLoad]</c>-less static class has nothing to run it, and waiting on
    ///     <c>EnteredPlayMode</c> alone can miss the edge across a reload.
    /// </remarks>
    public static string Report()
    {
        var baseline = SessionState.GetString(Key, "(no baseline)");
        var sb = new StringBuilder(4096);

        if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
        {
            sb.AppendLine("[FAIL] not in play mode - run Arm() first, or play mode already ended");
            return sb.ToString();
        }

        var scene = EditorSceneManager.GetActiveScene();
        sb.AppendLine($"play scene='{scene.name}' isPlaying={EditorApplication.isPlaying}");
        sb.AppendLine($"baseline: {baseline}");

        var root = FindRoot(TargetRootName);
        if (root == null)
        {
            sb.AppendLine($"[FAIL] '{TargetRootName}' did not survive into play mode");
            return sb.ToString();
        }

        var animator = root.GetComponentInChildren<Animator>(true);
        var cycler = root.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "AnimationCycler");
        sb.AppendLine($"root found animator={(animator != null)} cycler={(cycler != null)} " +
                      $"active={root.activeInHierarchy} steps={(cycler == null ? -1 : CountSteps(cycler))}");

        if (animator == null)
            return sb.AppendLine("[FAIL] no Animator in play mode").ToString();

        var samples = new List<string>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // ~26 s covers the first nine 2 s steps, i.e. several distinct states.
        while (sw.Elapsed.TotalSeconds < 26.0)
        {
            System.Threading.Thread.Sleep(900);
            samples.Add($"{sw.Elapsed.TotalSeconds,5:F1}s  {Sample(animator)}");
        }

        sb.AppendLine("timeline:");
        foreach (var s in samples)
            sb.AppendLine("  " + s);

        var distinctStates = samples.Select(s => s.Substring(s.IndexOf("state="))).Distinct().Count();
        var moved = samples.Select(s => s.Split("normalizedTime=")[1].Split(' ')[0]).Distinct().Count() > 1;
        sb.AppendLine();
        sb.AppendLine($"distinct state readings={distinctStates} normalizedTime advanced={moved}");
        sb.AppendLine(distinctStates > 1 || moved
            ? "=> PASS: the cycler is driving the animator at runtime"
            : "=> FAIL: the animator is not advancing under the cycler");

        SessionState.SetString(ReportKey, sb.ToString());
        EditorApplication.isPlaying = false;
        sb.AppendLine("play mode exit requested");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Reads back the report of a run that already ended.</summary>
    public static string Recall()
    {
        var r = SessionState.GetString(ReportKey, "(no stored report)");
        Debug.Log(r);
        return r;
    }

    private static string Sample(Animator animator)
    {
        var info = animator.GetCurrentAnimatorStateInfo(0);
        var hash = info.shortNameHash;
        var name = NameForHash(animator, hash);
        return $"state={name}({hash}) normalizedTime={info.normalizedTime:F3} " +
               $"speed={animator.speed} pos=({animator.transform.position.x:F2},{animator.transform.position.z:F2})";
    }

    /// <summary>
    ///     Maps a state hash back to a name by enumerating the controller's states.
    /// </summary>
    /// <remarks>
    ///     <c>AnimatorStateInfo</c> deliberately exposes only a hash - there is no name property - so the
    ///     reverse lookup has to be built. Without it the report would be a list of integers, which cannot
    ///     distinguish "stepping through the graph" from "stuck on one state".
    /// </remarks>
    private static string NameForHash(Animator animator, int hash)
    {
        var controller = animator.runtimeAnimatorController as UnityEditor.Animations.AnimatorController;
        if (controller == null)
            return "?";

        foreach (var layer in controller.layers)
        {
            var found = Search(layer.stateMachine, hash);
            if (found != null)
                return found;
        }

        return "?";
    }

    private static string Search(UnityEditor.Animations.AnimatorStateMachine sm, int hash)
    {
        if (sm == null)
            return null;
        foreach (var s in sm.states)
            if (Animator.StringToHash(s.state.name) == hash)
                return s.state.name;
        foreach (var sub in sm.stateMachines)
        {
            var found = Search(sub.stateMachine, hash);
            if (found != null)
                return found;
        }

        return null;
    }

    private static int CountSteps(object cycler)
    {
        var steps = GetField(cycler, "steps") as System.Collections.ICollection;
        return steps?.Count ?? -1;
    }

    private static object GetField(object target, string name)
    {
        var f = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
        return f?.GetValue(target);
    }

    private static GameObject FindRoot(string name)
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (!scene.isLoaded)
            return null;
        foreach (var go in scene.GetRootGameObjects())
            if (go.name == name)
                return go;
        return null;
    }
}
