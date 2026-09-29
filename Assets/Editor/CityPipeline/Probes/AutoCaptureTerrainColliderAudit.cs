#if UNITY_EDITOR
// AutoCaptureTerrainColliderAudit.cs
// When Unity emits "TerrainCollider: MeshCollider is not supported on terrain at the moment.", capture the
// MANAGED CALL STACK that provoked it, and queue the registered audit probe.
//
// WHY THE STACK, AND NOT ANOTHER SCENE SCAN. A scene scan was tried first and it came back all zeros:
// 66209 MeshColliders, and not one of them on or under a terrain. That is the expected result when the thing
// being asked for is an ADD THAT FAILED - Unity refuses the MeshCollider, emits the warning, and leaves nothing
// behind for a later scan to find. Looking at the scene after the fact can only ever see the survivors.
//
// The stack is captured from INSIDE the log callback on purpose. Application.logMessageReceived is raised
// SYNCHRONOUSLY, on the calling thread, from within the native log call - so the managed frames that made the
// failing call are still live on the stack when this handler runs, even though Unity itself attaches no
// StackTrace to a native warning. That is the whole trick: the information exists, but only at that instant and
// only on that stack, so it has to be read from there rather than looked for in the scene.
//
// WHY IT IS SAFE TO LEAVE RUNNING.
//   * It reacts to ONE exact message and ignores everything else.
//   * It captures a stack AT MOST 5 TIMES per playthrough and queues AT MOST ONE probe per playthrough,
//     re-arming when play mode exits. A trigger that fired on every repetition would capture 1107 stacks and
//     enqueue hundreds of jobs for one fault - the retry storm this project has already been bitten by.
//   * It only ever calls EditorJobQueue.TryBegin through WorldProbeRunner, which REFUSES a second concurrent
//     job, so it cannot stack work behind an in-flight probe.
//   * It performs no sampling itself. All the work is the registered, budget-bounded
//     WorldProbeCatalog.TerrainColliderAuditProbe, written to artifacts/probes/terrain-collider-audit.txt.
//   * The only I/O is a few KB appended to artifacts/probes/terrain-collider-stack.txt, five times per load.
//
// DELETE THIS FILE once the offending content has been found and fixed; it exists to answer one question.

using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Zombera.Editor
{
    /// <summary>Captures the managed call stack behind Unity's MeshCollider-on-terrain warning, once per playthrough.</summary>
    /// <remarks>
    ///     <c>[InitializeOnLoad]</c> IS LOAD-BEARING, and its absence is silent. A static class with a static
    ///     constructor is only initialised when something first touches the type, and nothing touches this one - so
    ///     without the attribute the handler is never attached, no report is ever written, and the class still
    ///     compiles and still shows up in the assembly as loaded. Verified the hard way: a playthrough logged the
    ///     warning 1107 times, `Type.GetType(...)` reported the type loaded, and no capture happened.
    /// </remarks>
    [InitializeOnLoad]
    internal static class AutoCaptureTerrainColliderAudit
    {
        private const string WarningMarker = "MeshCollider is not supported on terrain";

        /// <summary>
        ///     Stacks are cheap but not free, and the warning repeats ~1107 times per load. Five is enough to see
        ///     whether the caller is one site or several, and bounded enough to stay off the critical path.
        /// </summary>
        private const int MaxStackCapturesPerPlaythrough = 5;

        private const string StackReportRelativePath = "artifacts/probes/terrain-collider-stack.txt";

        /// <summary>
        ///     Once per PLAYTHROUGH, not once per domain.
        /// </summary>
        /// <remarks>
        ///     A domain-scoped flag was the first design and it was wrong in both directions: a recompile silently
        ///     re-armed it, so a second capture could overwrite the first with a worse sample, and a capture wasted on
        ///     a scene that happened to contain nothing useful could not be retried without a code change. Resetting
        ///     on play-mode exit ties the guard to the thing that actually produces the warning - one world load -
        ///     and means a playthrough always gets exactly one capture.
        /// </remarks>
        private static bool _alreadyQueuedThisPlaythrough;

        private static int _stackCaptures;

        static AutoCaptureTerrainColliderAudit()
        {
            // Unsubscribe first: a domain reload normally clears these handlers with the old domain, but this
            // costs nothing and makes a double subscription impossible if that ever stops being true.
            Application.logMessageReceived -= OnLogMessage;
            Application.logMessageReceived += OnLogMessage;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingPlayMode) return;

            var wasArmed = _alreadyQueuedThisPlaythrough || _stackCaptures > 0;
            _alreadyQueuedThisPlaythrough = false;
            _stackCaptures = 0;
            if (wasArmed) Debug.Log("[AutoCaptureTerrainColliderAudit] Re-armed for the next playthrough.");
        }

        private static void OnLogMessage(string message, string stackTrace, LogType type)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (message.IndexOf(WarningMarker, StringComparison.Ordinal) < 0) return;

            CaptureManagedStack(message, stackTrace);

            if (_alreadyQueuedThisPlaythrough) return;

            _alreadyQueuedThisPlaythrough = true;

            var status = WorldProbeRunner.QueueProbe(WorldProbeCatalog.TerrainColliderAuditProbe);
            Debug.Log(
                "[AutoCaptureTerrainColliderAudit] Unity reported '" + WarningMarker + "'; " + status +
                " Read the report at " + WorldProbeRunner.ReportPath(WorldProbeCatalog.TerrainColliderAuditProbe) +
                ". One capture per playthrough.");
        }

        /// <summary>
        ///     Writes the live managed stack to the stack report. Called from inside the log callback, which is the
        ///     only moment the offending frames are still on the stack.
        /// </summary>
        private static void CaptureManagedStack(string message, string unityStack)
        {
            if (_stackCaptures >= MaxStackCapturesPerPlaythrough) return;

            var managedStack = BuildManagedStack();

            var builder = new StringBuilder(4096);
            if (_stackCaptures == 0)
            {
                builder.AppendLine("probe=terrain-collider-stack");
                builder.AppendLine("captured=inside Application.logMessageReceived, synchronously as Unity emitted the warning");
                builder.AppendLine("why=the warning is native and carries no StackTrace; these frames are only live at this instant");
                builder.AppendLine();
            }

            _stackCaptures++;
            builder.AppendLine("=== capture " + _stackCaptures + " ===");
            builder.AppendLine("message: " + message);
            builder.AppendLine(
                "unitySuppliedStack: " +
                (string.IsNullOrEmpty(unityStack) ? "(empty - native log, Unity attaches none)" : unityStack));
            builder.AppendLine("managedStackAtLogTime:");
            builder.AppendLine(managedStack);
            builder.AppendLine();

            AppendToReport(builder.ToString());
        }

        /// <summary>
        ///     System.Environment.StackTrace rather than <c>new StackTrace(true)</c>: the file/line info is worth
        ///     little here (the frames that matter are usually Unity's own bindings) and this avoids the cost of
        ///     resolving debug symbols on a path that can run on the loading critical path. Fully qualified because
        ///     Zombera has its own <c>Zombera.Environment</c> namespace, which shadows <c>System.Environment</c>
        ///     from inside <c>Zombera.Editor</c> and produced CS0234 here once already.
        /// </summary>
        private static string BuildManagedStack()
        {
            try
            {
                return System.Environment.StackTrace;
            }
            catch (Exception e)
            {
                return "(stack unavailable: " + e.GetType().Name + ": " + e.Message + ")";
            }
        }

        private static void AppendToReport(string text)
        {
            try
            {
                var path = ResolveReportPath();
                if (_stackCaptures == 1 && File.Exists(path)) File.Delete(path);

                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory)) Directory.CreateDirectory(directory);

                File.AppendAllText(path, text);
            }
            catch (Exception e)
            {
                // A capture must never escalate into an exception on the loading path; log once and give up.
                Debug.LogWarning("[AutoCaptureTerrainColliderAudit] Could not write the stack report: " + e.Message);
            }
        }

        /// <summary>
        ///     Resolved from <c>Application.dataPath</c> rather than the process working directory: the report has to
        ///     land under the project's artifacts/ folder regardless of where the editor was launched from.
        /// </summary>
        private static string ResolveReportPath() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", StackReportRelativePath));
    }
}
#endif
