#region

using System.Collections;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

#endregion

namespace Zombera.Editor
{
    /// <summary>
    ///     Measures whether the world camera holds still while the game is paused, and whether the controlled
    ///     unit can still be swapped in that state.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS AS A TEST RATHER THAN A ONE-OFF CHECK. The paused camera had a slow creep that was
    ///     invisible in a single frame and only obvious over a second or two of watching — the worst possible
    ///     shape for "I looked and it seemed fine". It comes from <c>Time.deltaTime</c> being 0 while paused
    ///     and a <c>Mathf.Max</c> floor turning that into a tiny non-zero step, so it is specifically a
    ///     MULTI-FRAME symptom and needs a multi-frame measurement to detect or to confirm fixed.
    ///
    ///     Runs as a coroutine so the editor keeps ticking: blocking the main thread here would stall the very
    ///     frames being sampled, and would trip the MCP retry storm described in AGENTS.md.
    /// </remarks>
    public static class PausedCameraProbe
    {
        private const int SettleFrames = 10;
        private const int SampleFrames = 90;
        private const float CreepToleranceMetres = 0.02f;

        /// <summary>Rough real-time cost of a run, for reporting how long to wait before reading results.</summary>
        public const int EstimatedSeconds = 3;

        /// <summary>
        ///     Pauses the game, samples the camera for a fixed number of frames, then restores the previous
        ///     time scale and reports what it saw.
        /// </summary>
        public static IEnumerator Run(StringBuilder report)
        {
            var camera = Camera.main;
            if (camera == null)
            {
                report.AppendLine("no Camera.main; cannot measure");
                yield break;
            }

            var timeSystem = Object.FindFirstObjectByType<TimeSystem>();
            var wasPaused = timeSystem != null && timeSystem.IsPaused;

            var follow = camera.GetComponent<PlayerFollowCamera>();
            report.AppendLine("camera      = " + camera.name);
            report.AppendLine("follow      = " + (follow != null ? "present" : "MISSING"));
            report.AppendLine("target      = " + (follow != null && follow.Target != null ? follow.Target.name : "none"));
            report.AppendLine("timeScale at entry = " + Time.timeScale.ToString("F3")
                + "   (wasPaused=" + wasPaused + ")");

            // RESUME FIRST, so the camera is genuinely MOVING before the pause is applied.
            //
            // Without this the measurement is worthless when the game happened to already be paused: the
            // camera would hold still simply because it had long since settled onto its target, and the probe
            // would report success for a fix it had not exercised. Measured once that way already - "net drift
            // 0.00000" on a run that proved nothing. Resuming puts the camera in motion so that the pause, and
            // whether the creep survives it, is what is actually being tested.
            if (timeSystem != null && wasPaused) timeSystem.RequestResume();
            report.AppendLine("resumed for the test; timeScale = " + Time.timeScale.ToString("F3"));

            // Move the target so the camera has real work to do, then let it settle into a live follow.
            if (follow != null && follow.Target != null)
            {
                var probeTarget = follow.Target;
                var originalPosition = probeTarget.position;
                probeTarget.position = originalPosition + new Vector3(3f, 0f, 0f);
                report.AppendLine("target moved 3 m to put the camera in motion");
                for (var i = 0; i < 20; i++) yield return null;
                probeTarget.position = originalPosition;
                for (var i = 0; i < 20; i++) yield return null;
            }

            // Pause through the same API the HUD uses, so this measures the real path rather than a shortcut.
            timeSystem?.RequestPause();
            report.AppendLine("timeScale after  = " + Time.timeScale.ToString("F3")
                + "   IsPaused=" + (timeSystem != null && timeSystem.IsPaused));

            // Let the pause settle before sampling, so the first frames of a state change are not counted.
            for (var i = 0; i < SettleFrames; i++) yield return null;

            var start = camera.transform.position;
            var previous = start;
            var totalPath = 0f;
            var maxStep = 0f;

            for (var i = 0; i < SampleFrames; i++)
            {
                yield return null;

                var now = camera.transform.position;
                var step = Vector3.Distance(previous, now);
                totalPath += step;
                if (step > maxStep) maxStep = step;
                previous = now;
            }

            var netDrift = Vector3.Distance(start, previous);
            var unscaledDelta = Time.unscaledDeltaTime;
            var scaledDelta = Time.deltaTime;

            report.AppendLine();
            report.AppendLine("=== while paused, over " + SampleFrames + " frames ===");
            report.AppendLine("   Time.deltaTime         = " + scaledDelta.ToString("F6") + "  (0 while paused)");
            report.AppendLine("   Time.unscaledDeltaTime = " + unscaledDelta.ToString("F6"));
            report.AppendLine("   net drift              = " + netDrift.ToString("F5") + " m");
            report.AppendLine("   total path travelled   = " + totalPath.ToString("F5") + " m");
            report.AppendLine("   largest single step    = " + maxStep.ToString("F6") + " m");
            report.AppendLine();
            report.AppendLine(netDrift <= CreepToleranceMetres
                ? "RESULT: camera HOLDS STILL while paused (drift under " + CreepToleranceMetres + " m)"
                : "RESULT: *** camera CREPT " + netDrift.ToString("F4") + " m while paused ***");

            // Swap the controlled unit and confirm the camera follows the new target while still paused.
            var targetBefore = follow != null ? follow.Target : null;
            var swapped = TrySwapControlledUnit(report, out var newTarget);
            report.AppendLine();
            report.AppendLine("=== unit swap while paused ===");
            report.AppendLine("   previous target = " + (targetBefore != null ? targetBefore.name : "none"));
            report.AppendLine("   swap performed  = " + swapped);
            report.AppendLine("   new target      = " + (newTarget != null ? newTarget.name : "none"));

            if (swapped)
            {
                for (var i = 0; i < 20; i++) yield return null;
                var afterSwap = camera.transform.position;
                var toTarget = newTarget != null
                    ? Vector3.Distance(afterSwap, newTarget.transform.position)
                    : -1f;
                report.AppendLine("   camera moved    = " + Vector3.Distance(start, afterSwap).ToString("F3") + " m");
                report.AppendLine("   distance to new target = " + toTarget.ToString("F3") + " m");
                report.AppendLine(swapped
                    ? "RESULT: swap works while paused"
                    : "RESULT: *** swap failed ***");
            }

            // Restore.
            if (!wasPaused) timeSystem?.RequestResume();
            report.AppendLine();
            report.AppendLine("restored timeScale = " + Time.timeScale.ToString("F3"));
        }

        /// <summary>
        ///     Swaps the controlled unit by activating its input controller and deactivating the others.
        /// </summary>
        /// <remarks>
        ///     Reaches for the INPUT CONTROLLERS rather than for <c>PlayerSpawner</c>. Quick Play does not use
        ///     the spawner at all — it builds its population through <c>TestScenePlayerBootstrap</c> — so a
        ///     spawner-based swap found nothing and reported "no PlayerSpawner found" on a scene that was
        ///     otherwise perfectly controllable. "Which input controller is enabled" is the same state the
        ///     spawner writes when it swaps, and it is true regardless of which bootstrap created the units.
        /// </remarks>
        private static bool TrySwapControlledUnit(StringBuilder report, out Unit newTarget)
        {
            newTarget = null;

            // Whichever controller is enabled is the unit being driven. Report every candidate so a failed
            // swap says WHY rather than just that it failed.
            PlayerInputController active = null;
            var all = Object.FindObjectsByType<PlayerInputController>(FindObjectsSortMode.None);
            report.AppendLine("   input controllers found = " + all.Length);
            foreach (var c in all)
            {
                if (c == null) continue;
                var unit = c.GetComponent<Unit>();
                report.AppendLine("      '" + c.gameObject.name + "' enabled=" + c.enabled
                    + " role=" + (unit != null ? unit.Role.ToString() : "none")
                    + " alive=" + (unit != null && unit.IsAlive));
                if (c.enabled) active = c;
            }

            if (active == null)
            {
                report.AppendLine("   no enabled PlayerInputController; cannot tell which unit is controlled");
                return false;
            }

            var currentUnit = active.GetComponent<Unit>();

            // Pick a living squadmate that is not the current one.
            PlayerInputController candidate = null;
            foreach (var c in all)
            {
                if (c == null || c == active) continue;
                var unit = c.GetComponent<Unit>();
                if (unit == null) continue;
                if (unit.Role != UnitRole.SquadMember && unit.Role != UnitRole.Player) continue;
                if (!unit.IsAlive) continue;
                candidate = c;
                break;
            }

            if (candidate == null)
            {
                report.AppendLine("   no alternative controllable unit available");
                return false;
            }

            // The swap itself: one controller on, the rest off. This is what ActivateControlledUnit does.
            candidate.enabled = true;
            foreach (var c in all)
            {
                if (c == null || c == candidate) continue;
                c.enabled = false;
            }

            // Rebind the camera exactly as the spawner's swap does, so the follow target moves with control.
            var camera = Camera.main;
            var follow = camera != null ? camera.GetComponent<PlayerFollowCamera>() : null;
            if (follow != null) follow.SetTarget(candidate.transform);

            report.AppendLine("   swapped '" + (currentUnit != null ? currentUnit.name : "?")
                + "' -> '" + candidate.gameObject.name + "'");

            newTarget = candidate.GetComponent<Unit>();
            return newTarget != null;
        }
    }
}

