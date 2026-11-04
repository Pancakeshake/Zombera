#if UNITY_EDITOR
// LandscapingL3Probe.Control.cs
// The MCP/queue-facing surface. Start() only asks PlayTestHarness for a Boot play session and returns; the
// measuring half is LandscapingL3Probe.cs, driven by EditorApplication.update in the new domain. Keeping the
// control surface separate is also what keeps each file under the 500-line ceiling in AGENTS.md section 2.

using System;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor.PlayTest;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        /// <summary>Queues a Boot play session and attaches this probe to it. Returns immediately.</summary>
        public static string Start()
        {
            if (SessionState.GetBool(OptInKey, false) &&
                (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                return "ALREADY ATTACHED: " + ProbeName + " is waiting for GameState.Playing in the current session.";
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "REFUSED: Unity is compiling or updating; retry once it is idle.";

            SessionState.SetBool(AbortKey, false);
            SessionState.SetBool(OptInKey, true);
            SessionState.SetString(ArmUtcKey, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            EnsureHooked();

            if (EditorApplication.isPlaying)
                return "ATTACHED: " + ProbeName + " will start when GameState.Playing is reached. " +
                       "Artifacts: " + ArtifactDirectory();

            var arm = PlayTestHarness.Arm(ProbeName, SettleSeconds, false, false, false, false);
            if (arm.StartsWith("REFUSED", StringComparison.Ordinal))
            {
                SessionState.SetBool(OptInKey, false);
                return arm;
            }

            return "QUEUED: " + arm + " | probe=" + ProbeName + " frameBudget=" + FrameBudget +
                   " artifacts=" + ArtifactDirectory();
        }

        /// <summary>Requests an abort; the next editor frame restores the baseline and writes a partial report.</summary>
        public static string Abort()
        {
            SessionState.SetBool(AbortKey, true);
            return "ABORT REQUESTED: " + ProbeName + " will restore the baseline on the next editor frame. " +
                   "If it is not in play mode, call PlayTestHarness.Abort() as well.";
        }

        /// <summary>One line of state. Cheap; safe to call any time.</summary>
        public static string Status()
        {
            var b = new System.Text.StringBuilder();
            b.Append("probe=").Append(ProbeName)
                .Append(" optIn=").Append(SessionState.GetBool(OptInKey, false))
                .Append(" running=").Append(_running)
                .Append(" finished=").Append(_finished)
                .Append(" phase=").Append(_phase)
                .Append(" frame=").Append(_frame).Append('/').Append(FrameBudget)
                .Append(" isPlaying=").Append(EditorApplication.isPlaying)
                .Append(" gameState=").Append(GameManager.HasInstance
                    ? GameManager.Instance.CurrentState.ToString()
                    : "none");
            if (_job != null)
                b.Append(" units=").Append(_job.Plan.DoneCount).Append('/').Append(_job.UnitCount);
            if (!string.IsNullOrEmpty(_error))
                b.Append(" error=").Append(_error);
            return b.ToString();
        }

        /// <summary>
        ///     One line for `unity command eval` after play exits: <c>runtimeInstances=&lt;n&gt; playing=&lt;bool&gt;</c>.
        ///     Expected 0 once play mode ends; a non-zero count is a leaked session host.
        /// </summary>
        public static string CountRuntimeInstances() =>
            "runtimeInstances=" + RuntimeInstanceCount() +
            " playing=" + (Application.isPlaying ? "true" : "false");

        [MenuItem("Tools/World/Probes \u2014 Landscaping L3 (arm Boot play session)", priority = 78)]
        private static void MenuStart() => Debug.Log("[LandscapingL3] " + Start());

        [MenuItem("Tools/World/Probes \u2014 Landscaping L3 Abort", priority = 79)]
        private static void MenuAbort() => Debug.Log("[LandscapingL3] " + Abort());

        [MenuItem("Tools/World/Probes \u2014 Landscaping L3 Status", priority = 80)]
        private static void MenuStatus() => Debug.Log("[LandscapingL3] " + Status());

        [MenuItem("Tools/World/Probes \u2014 Landscaping L3 Verify Restored", priority = 81)]
        private static void MenuVerify() => Debug.Log("[LandscapingL3] " + VerifyRestored());

        [MenuItem("Tools/World/Probes \u2014 Landscaping L3 Restore From Baseline", priority = 82)]
        private static void MenuRestoreFromBaseline() =>
            Debug.Log("[LandscapingL3] " + RestoreFromBaseline());
    }
}
#endif
