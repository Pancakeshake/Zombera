#if UNITY_EDITOR
// RiverCarveTuningEditor.cs
// The tuning surface for the river/lake carve.
//
// WHY THIS EXISTS: the carve's knobs live in a ScriptableObject, so editing them is instant but SEEING what they
// did costs a full pipeline run. Without this inspector the author has to leave the editor, run the pipeline,
// and come back to answer "did that help?" - per question.
//
// HOW IT WORKS: an edit re-runs the REAL pipeline through CarveWaterFeatures via WorldBuildStageReplay, which
// skips only ResetGeneratedWorld. No snapshots, no approximations, no separate carve path - so the verdict here
// IS the build's verdict, gates and all. The job runs through EditorJobQueue, so it is one-at-a-time, cannot
// block the editor, and its result lands in artifacts/jobs/last-job.txt like every other editor job.
//
// It is deliberately the honest, slower thing. A previous version restored a terrain snapshot and offered a
// one-pass "preview" carve; that could show a world a build would refuse, and it was removed rather than
// documented. The hub window (Tools > World > World Terrain Live Editor) is the general surface; this inspector
// is the carve-specific shortcut to the same exact runner.

using System;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Stages;

namespace Zombera.Editor
{
    [CustomEditor(typeof(RiverCarveTuningProfile))]
    public sealed class RiverCarveTuningEditor : UnityEditor.Editor
    {
        private const string AutoKey = "Zombera.RiverCarveTuning.Auto";

        /// <summary>
        /// Quiet period after the last edit before a re-carve starts, in seconds. Long enough that dragging a
        /// slider or typing a number does not queue a carve per intermediate value, short enough to feel live.
        /// </summary>
        private const double AutoDelaySeconds = 0.5d;

        private static bool _auto;
        private static string _status = "not run yet";
        private static double _autoDueAt;
        private static bool _autoPending;
        private static bool _autoHooked;

        private static void EnsureAutoState()
        {
            if (SessionState.GetBool(AutoKey + ".loaded", false))
                return;
            SessionState.SetBool(AutoKey + ".loaded", true);
            _auto = EditorPrefs.GetBool(AutoKey, false);
        }

        /// <summary>
        public override void OnInspectorGUI()
        {
            EnsureAutoState();
            DrawTuningHeader();
            DrawActions();
            DrawAutoRow();
            DrawAutoHint();

            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            var edited = EditorGUI.EndChangeCheck();
            serializedObject.ApplyModifiedProperties();

            if (edited && _auto)
                ScheduleAuto();
        }

        /// <summary>
        ///     Draws this inspector's own header.
        /// </summary>
        /// <remarks>
        ///     Named for the surface rather than plain <c>DrawHeader</c> because <see cref="UnityEditor.Editor"/> already
        ///     declares a public <c>DrawHeader</c>: the shorter name hid the inherited member and compiled with CS0108,
        ///     which is a fair warning here - a reader cannot tell the two apart, and the base method is callable from
        ///     this type.
        /// </remarks>
        private void DrawTuningHeader()
        {
            EditorGUILayout.LabelField("River Carve — live tuning", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Edits re-run the REAL pipeline through the carve, skipping only the world reset. The verdict is " +
                "the build's own verdict: every gate is enforced and nothing is approximated.",
                MessageType.None);

            // EVERY line below is drawn unconditionally. Layout and Repaint are separate passes over this same
            // method, so an `if` around a control - especially one keyed on a job that can finish between the
            // two - desynchronises the layout group and aborts the whole inspector.
            EditorGUILayout.LabelField("Context", LiveWorldContext.Status);
            EditorGUILayout.LabelField("Last carve", _status);
            EditorGUILayout.LabelField(
                "Queue",
                EditorJobQueue.IsRunning ? EditorJobQueue.RunningJobName + " (running)" : "idle");
        }

        private void DrawActions()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(EditorJobQueue.IsRunning))
                {
                    if (GUILayout.Button("Re-run pipeline through the carve", GUILayout.Height(24)))
                        RequestReplay();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(EditorJobQueue.IsRunning))
                {
                    if (GUILayout.Button("Rebuild world to water surfaces (~43 s)"))
                        RequestWorldStep();
                }
            }
        }

        private void DrawAutoRow()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                var auto = EditorGUILayout.ToggleLeft("Auto re-run on edit", _auto, GUILayout.Width(190));
                if (EditorGUI.EndChangeCheck())
                {
                    _auto = auto;
                    EditorPrefs.SetBool(AutoKey, auto);
                    if (!auto)
                        CancelAuto();
                }
            }
        }

        private void DrawAutoHint()
        {
            // Drawn unconditionally: a separate line that appeared only while a run was pending would change
            // the control count between the Layout and Repaint passes and abort the inspector.
            EditorGUILayout.LabelField("auto", DescribeAutoPending());
        }

        private static string DescribeAutoPending()
        {
            if (!_autoPending)
                return _auto ? "armed" : "off";
            var remaining = Mathf.Max(0f, (float)(_autoDueAt - EditorApplication.timeSinceStartup));
            return "running in " + remaining.ToString("F1") + "s…";
        }

        // ---------------------------------------------------------------- run request

        private static void RequestReplay()
        {
            CancelAuto();
            if (EditorJobQueue.IsRunning)
            {
                _status = "refused: " + EditorJobQueue.RunningJobName + " is already running";
                return;
            }

            // Immediate: this is a button, so no MCP call is waiting on the result.
            if (!EditorJobQueue.TryBeginImmediate(
                    "river-carve (pipeline)",
                    RunReplay,
                    out var error))
            {
                _status = "refused: " + error;
                return;
            }

            _status = "queued pipeline run through the carve…";
        }

        /// <summary>
        ///     Runs on the editor's update loop with no MCP request in flight, so a long run cannot time out a
        ///     client call. The status string is stored BEFORE the result is returned, so the inspector shows the
        ///     carve's own verdict rather than a stale "queued".
        /// </summary>
        private static EditorJobResult RunReplay()
        {
            var context = LiveWorldContext.Resolve(out var contextError);
            if (context == null)
            {
                _status = "cannot re-carve: " + contextError;
                RepaintAll();
                return EditorJobResult.Failure(_status);
            }

            var outcome = WorldBuildStageReplay.Run(
                context,
                WorldBuildStageId.SolveHydrology,
                WorldBuildStageId.CarveWaterFeatures,
                reBakeTerrains: false);
            _status = outcome.Message;
            RepaintAll();

            // A run that failed its own gates is a FAILED JOB: the carve did not produce a world, and the status
            // file has to say so. See ReplayResult for why this is not inferred from the message text.
            return outcome.Ok
                ? EditorJobResult.Success(outcome.Message)
                : EditorJobResult.Failure(outcome.Message);
        }

        private static void RequestWorldStep()
        {
            CancelAuto();
            if (!CoastIterationLoop.StartToWaterSurfaces(out var error))
            {
                _status = "refused: " + error;
                return;
            }

            _status = "queued full world rebuild to water surfaces";
        }

        // ---------------------------------------------------------------- debounced auto

        private static void ScheduleAuto()
        {
            _autoPending = true;
            _autoDueAt = EditorApplication.timeSinceStartup + AutoDelaySeconds;
            HookAuto();
        }

        private static void CancelAuto()
        {
            _autoPending = false;
            UnhookAuto();
        }

        private static void HookAuto()
        {
            if (_autoHooked)
                return;
            _autoHooked = true;
            EditorApplication.update += TickAuto;
        }

        private static void UnhookAuto()
        {
            if (!_autoHooked)
                return;
            _autoHooked = false;
            EditorApplication.update -= TickAuto;
        }

        private static void TickAuto()
        {
            if (!_autoPending)
            {
                UnhookAuto();
                return;
            }

            // Waiting is correct rather than dropping the request: a domain reload or an asset import in flight
            // would refuse the job, and the author would see nothing happen for an edit they made.
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            if (EditorApplication.timeSinceStartup < _autoDueAt)
                return;

            _autoPending = false;
            UnhookAuto();
            if (EditorJobQueue.IsRunning)
            {
                _status = "auto skipped: " + EditorJobQueue.RunningJobName + " is running";
                RepaintAll();
                return;
            }

            RequestReplay();
            RepaintAll();
        }

        private static void RepaintAll()
        {
            var windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
            for (var i = 0; i < windows.Length; i++)
                windows[i]?.Repaint();
        }
    }
}
#endif
