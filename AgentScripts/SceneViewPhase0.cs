using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// Phase 0 of the approved Scene View performance plan: the two baselines that have never been taken.
//   State()  - reports the framing and editor state a sample will be taken under.
//   Idle()   - IDLE baseline (no forced repaint): the number that tracks "feels laggy".
//   Swept()  - pinned + swept forced-repaint baseline (admissible per T1).
//
// EditorFrameProbe.Sample() is ASYNC by design - it arms, returns immediately, samples on
// EditorApplication.update and appends to artifacts/probes/scene-view-frames.txt. Nothing here blocks.
//
// Run: unity command run_script --file AgentScripts/SceneViewPhase0.cs --entry SceneViewPhase0.State
public static class SceneViewPhase0
{
    /// <summary>What a sample would be taken under, including the confounders the probe omits.</summary>
    public static string State()
    {
        var sb = new StringBuilder();
        sb.Append("playing=").Append(EditorApplication.isPlaying)
          .Append(" compiling=").Append(EditorApplication.isCompiling)
          .Append(" sceneViews=").Append(SceneView.sceneViews.Count).Append('\n');

        sb.Append("activeScene=").Append(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)
          .Append(" scenes=").Append(UnityEngine.SceneManagement.SceneManager.sceneCount)
          .Append(" areasRoot=").Append(GameObject.Find("CityNamedAreas") != null).Append('\n');

        var view = SceneView.lastActiveSceneView;
        if (view == null || view.camera == null)
        {
            sb.Append("sceneView=NOT READY\n");
            return sb.ToString();
        }

        sb.Append("framing pivot=").Append(view.pivot.ToString("F1"))
          .Append(" size=").Append(view.size.ToString("F1"))
          .Append(" ortho=").Append(view.orthographic)
          .Append(" far=").Append(view.camera.farClipPlane.ToString("F0"))
          .Append(" dynamicClip=").Append(view.cameraSettings.dynamicClip).Append('\n');

        // The probe records windows and subsystems but NOT these, and all of them move the number.
        // The viewport is the Scene View WINDOW rect - Screen.width is the editor's screen and is not
        // what the view renders into, so it would be a misleading confounder.
        sb.Append("confounders selection=").Append(Selection.objects != null ? Selection.objects.Length : 0)
          .Append(" viewport=").Append(view.position.width.ToString("F0")).Append('x')
          .Append(view.position.height.ToString("F0"))
          .Append(" lodBias=").Append(QualitySettings.lodBias.ToString("F1"))
          .Append(" quality=").Append(QualitySettings.GetQualityLevel()).Append('\n');

        sb.Append("subsystems=").Append(EditorFrameProbe.SubsystemStates()).Append('\n');
        sb.Append("report=").Append(EditorFrameProbe.ReportPath).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    ///     Idle baseline: pinned framing, NO forced repaint. This is the editor frame the user actually
    ///     experiences while working, and the repo has never recorded it with full content on.
    /// </summary>
    public static string Idle(string label, int seconds)
    {
        var pinned = EditorFrameProbe.PinCamera();
        var sweep = EditorFrameProbe.SetSweep(false, 0f);
        var repaint = EditorFrameProbe.SetForceRepaint(false);
        var sample = EditorFrameProbe.Sample(label, seconds);

        return pinned + "\n" + sweep + "\n" + repaint + "\n" + sample + "\n" + Framing();
    }

    /// <summary>
    ///     Forced-repaint baseline with a deterministic yaw sweep. Pinned-but-static is not admissible:
    ///     it reuses cached culling and reports a fake-cheap frame.
    /// </summary>
    public static string Swept(string label, int seconds, float degreesPerSecond)
    {
        var pinned = EditorFrameProbe.PinCamera();
        var sweep = EditorFrameProbe.SetSweep(true, degreesPerSecond);
        var repaint = EditorFrameProbe.SetForceRepaint(true);
        var sample = EditorFrameProbe.Sample(label, seconds);

        return pinned + "\n" + sweep + "\n" + repaint + "\n" + sample + "\n" + Framing();
    }

    /// <summary>Restores the probe to its stock state without touching content.</summary>
    public static string Reset()
    {
        var sweep = EditorFrameProbe.SetSweep(false, 0f);
        var repaint = EditorFrameProbe.SetForceRepaint(true);
        var unpin = EditorFrameProbe.UnpinCamera();
        return sweep + "\n" + repaint + "\n" + unpin;
    }

    // ---- parameterless entries (run_script invokes an entry with no arguments) ----------------

    /// <summary>
    ///     The framing every baseline was taken at. Restoring it explicitly is not optional: a sweep
    ///     leaves the camera rotated, so a second PinCamera() captures the END of the previous sweep
    ///     and the two samples are then measuring different views (T1: framing must be pinned).
    /// </summary>
    private const float OriginalPivotX = 10040.98f;
    private const float OriginalPivotY = 189.43f;
    private const float OriginalPivotZ = 7968.92f;
    private const float OriginalEulerX = 24.61f;
    private const float OriginalEulerY = 0.45f;
    private const float OriginalSize = 502.1f;
    private const float OriginalFarClip = 5000f;

    public static string ResetFraming()
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null) return "no scene view";

        view.orthographic = true;
        view.pivot = new Vector3(OriginalPivotX, OriginalPivotY, OriginalPivotZ);
        view.rotation = Quaternion.Euler(OriginalEulerX, OriginalEulerY, 0f);
        view.size = OriginalSize;
        view.cameraSettings.dynamicClip = false;
        view.camera.farClipPlane = OriginalFarClip;
        view.Repaint();
        return "framing restored to the baseline view (farClip " + OriginalFarClip.ToString("F0") + ")";
    }

    /// <summary>Disarms a sample that was armed at the wrong framing, so it is not mistaken for data.</summary>
    public static string Abort() => EditorFrameProbe.Stop();

    /// <summary>Idle baseline, current world. 45 s: at a ~300 ms frame that is ~150 frames.</summary>
    public static string TakeIdle()
    {
        ResetFraming();
        return Idle("p0-idle-trimmed-fullcontent", 45);
    }

    /// <summary>Forced-repaint + sweep baseline, current world. 60 s at 20 deg/s.</summary>
    public static string TakeSwept()
    {
        ResetFraming();
        return Swept("p0-swept-trimmed-fullcontent", 60, 20f);
    }

    /// <summary>
    ///     Phase 1 lever 1: the game camera renders to 300 m (DisplayCameraUtility.WorldRenderDistanceMeters)
    ///     while the Scene View clips to 5000. This pins, THEN truncates the far clip, because PinCamera
    ///     captures the camera state and would otherwise put the old clip back.
    /// </summary>
    public static string TakeSweptFarClip300()
    {
        ResetFraming();

        var pinned = EditorFrameProbe.PinCamera();
        var view = SceneView.lastActiveSceneView;
        if (view == null || view.camera == null) return "no scene view";

        var before = view.cameraSettings.farClip;
        view.cameraSettings.dynamicClip = false;
        // THE SCENE VIEW RE-DRIVES camera.farClipPlane FROM CameraSettings ON EVERY REPAINT. Setting
        // view.camera.farClipPlane instead is silently thrown away - measured: visible renderers stayed
        // at 5899 and the frame stayed at 311-314 ms, i.e. the clip had no effect whatsoever.
        view.cameraSettings.farClip = 300f;
        view.camera.farClipPlane = 300f;
        view.Repaint();

        var sweep = EditorFrameProbe.SetSweep(true, 20f);
        var repaint = EditorFrameProbe.SetForceRepaint(true);
        var sample = EditorFrameProbe.Sample("p1-farclip300-swept-fixed", 60);

        return pinned + "\ncameraSettings.farClip " + before.ToString("F0") + " -> " +
               view.cameraSettings.farClip.ToString("F0") +
               " dynamicClip=" + view.cameraSettings.dynamicClip + "\n" +
               sweep + "\n" + repaint + "\n" + sample;
    }

    private static string Framing()
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null) return "framing=NOT READY";
        return "sampled at pivot=" + view.pivot.ToString("F1") + " size=" + view.size.ToString("F1") +
               " far=" + (view.camera != null ? view.camera.farClipPlane.ToString("F0") : "?") +
               " selection=" + (Selection.objects != null ? Selection.objects.Length : 0) +
               " viewport=" + view.position.width.ToString("F0") + "x" + view.position.height.ToString("F0");
    }
}
