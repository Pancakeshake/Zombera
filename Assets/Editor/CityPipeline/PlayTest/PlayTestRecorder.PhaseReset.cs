#if UNITY_EDITOR
// PlayTestRecorder.PhaseReset.cs
// The per-session half of the recorder's state machine.
//
// WHY THIS EXISTS. EnterPlayModeOptions disables the scene reload but NOT the domain reload in most
// projects; this project turns the domain reload off as well, so a static that is only initialised at
// declaration survives every play session in the domain. `_phase` was one of those: Finish sets Done, and a
// second armed run then found the recorder "already busy" and waited forever. ExitingEditMode is the one
// edge that fires for every session, before EnteredPlayMode and before TryBeginCapture, so the phase is
// returned to Idle there.
//
// Done ONLY. Loading and Settling are a capture that is still live (ExitingPlayMode finishes those), and
// the refusal warning must not fire once per idle frame either - _refusedRunId keeps it to one line per
// armed run.

using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.PlayTest
{
    public static partial class PlayTestRecorder
    {
        private static string _refusedRunId;

        /// <summary>Returns a finished recorder to Idle so the next armed play session can start a capture.</summary>
        private static void ResetPhaseForNewSession()
        {
            if (_phase != Phase.Done)
                return;

            _phase = Phase.Idle;
            _refusedRunId = null;
        }

        /// <summary>
        ///     Explains once per armed run why an armed play session was not captured, instead of returning
        ///     silently and leaving the caller to time out.
        /// </summary>
        private static void LogRefusedOnce(string where)
        {
            if (!SessionState.GetBool(PlayTestHarness.ArmedKey, false))
                return;

            var runId = SessionState.GetString(PlayTestHarness.RunIdKey, string.Empty);
            if (string.IsNullOrEmpty(runId) || runId == _refusedRunId)
                return;

            _refusedRunId = runId;
            Debug.LogWarning("[PlayTestRecorder] not capturing run " + runId + ": phase=" + _phase + " (" + where + ")");
        }
    }
}
#endif
