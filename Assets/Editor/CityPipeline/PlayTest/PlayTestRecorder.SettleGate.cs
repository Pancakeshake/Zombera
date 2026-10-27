#if UNITY_EDITOR
// PlayTestRecorder.SettleGate.cs
// The play-mode half of the marker settle gate.
//
// WHY THE WINDOW IS DEFERRED. api3.md section 3: the world-tile streamer finishes its first pass during
// early GameState.Playing, and that pass is not gameplay. A run that measures from the join therefore
// reports the streamer's own work. This gate holds the settle window until the subsystem logs its ready
// marker, so the window starts after the work being measured has finished.
//
// WHERE IT IS EVALUATED. The marker is latched from the console callback (OnLogMessage ->
// TrackSettleMarker), and the decision is made once per editor frame in Tick (EvaluateSettleGate), before
// AdvanceByState can look at the settle window. A run with no marker in SessionState never enters this
// path: JoinWithSettleGate returns false and Join starts the window exactly as it always did.
//
// THE LOAD PHASE KEEPS SAMPLING until the gate opens, because the frame sampler only stops adding to the
// load phase when a settle window starts. That is deliberate: it never shortens the load phase, and a
// gate run's joinedMs/stages are unaffected.

using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.PlayTest
{
    public static partial class PlayTestRecorder
    {
        private static string _gateMarker;
        private static int _gateMinSecondsAfterJoin;
        private static int _gateMarkerTimeoutSeconds;
        private static bool _gateActive;
        private static bool _gateOpen;
        private static string _gateOutcome;

        private static long _markerSeenMs = -1L;
        private static long _settleStartMs = -1L;

        /// <summary>
        ///     Reads the gate out of SessionState. Called once per capture start, after the play-mode reload,
        ///     so the arm-time options reach this domain unchanged.
        /// </summary>
        private static void LoadSettleGateOptions()
        {
            _gateMarker = SessionState.GetString(PlayTestHarness.SettleMarkerKey, string.Empty);
            _gateMinSecondsAfterJoin = SessionState.GetInt(PlayTestHarness.SettleMinSecondsAfterJoinKey, 0);
            _gateMarkerTimeoutSeconds = SessionState.GetInt(PlayTestHarness.SettleMarkerTimeoutKey, 0);
            _gateActive = !string.IsNullOrEmpty(_gateMarker);
            _gateOpen = false;
            _gateOutcome = string.Empty;
            _markerSeenMs = -1L;
            _settleStartMs = -1L;
        }

        /// <summary>Latches the first console line containing the marker, on the same clock as console.log's t=.</summary>
        private static void TrackSettleMarker(string condition)
        {
            // The recorder's own lines quote the marker text (JoinWithSettleGate logs it), so they must never satisfy the gate.
            if (condition != null && condition.StartsWith("[PlayTestRecorder]", System.StringComparison.Ordinal))
                return;

            if (!_gateActive || _markerSeenMs >= 0L || string.IsNullOrEmpty(condition))
                return;

            if (condition.IndexOf(_gateMarker, System.StringComparison.Ordinal) < 0)
                return;

            _markerSeenMs = ElapsedMs();
            Debug.Log("[PlayTestRecorder] settle marker seen at " + _markerSeenMs + "ms");
        }

        /// <summary>
        ///     Called from Join in place of StartSettle. Returns true when the window is deferred, so the caller
        ///     leaves it closed until the gate's conditions hold.
        /// </summary>
        private static bool JoinWithSettleGate()
        {
            if (!_gateActive)
                return false;

            _gateOpen = false;
            _settleStartMs = -1L;
            Debug.Log("[PlayTestRecorder] joined at " + _joinedMs + "ms; settle gate waits for '" + _gateMarker +
                      "' (minSecondsAfterJoin=" + _gateMinSecondsAfterJoin +
                      ", timeout=" + _gateMarkerTimeoutSeconds + "s)");
            return true;
        }

        /// <summary>
        ///     Opens the settle window once per run: on the marker after the minimum post-join delay, or at the
        ///     timeout when the marker never arrived. Runs every editor frame; the guards make it a no-op after
        ///     the window is open and for every existing join-based run.
        /// </summary>
        private static void EvaluateSettleGate()
        {
            if (!_gateActive || _gateOpen)
                return;

            if (_phase != Phase.Settling || _joinedMs < 0L)
                return;

            var sinceJoinMs = ElapsedMs() - _joinedMs;
            if (MarkerGateReady(sinceJoinMs))
                OpenSettleGate("marker");
            else if (_markerSeenMs < 0L && sinceJoinMs >= _gateMarkerTimeoutSeconds * 1000L)
                OpenSettleGate("timeout");
        }

        private static bool MarkerGateReady(long sinceJoinMs) =>
            _markerSeenMs >= 0L && sinceJoinMs >= _gateMinSecondsAfterJoin * 1000L;

        private static void OpenSettleGate(string via)
        {
            _gateOpen = true;
            _gateOutcome = via;
            _settleStartMs = ElapsedMs();

            // Exactly the call Join makes for an ungated run, so the window itself is unchanged - only its
            // start time moved.
            PlayTestFrameSampler.StartSettle(_settleSeconds, _unCapFrameRate);

            Debug.Log("[PlayTestRecorder] settle gate opened via " + via + " at " + _settleStartMs +
                      "ms (markerSeenMs=" + _markerSeenMs + "); sampling " + _settleSeconds + "s");
        }

        // ---------------------------------------------------------------- report hooks

        private static string SettleFromLabel() => _gateActive ? "marker" : "playing";

        private static string SettleMarkerOption() => _gateMarker ?? string.Empty;

        private static int SettleMinSecondsAfterJoinOption() => _gateActive ? _gateMinSecondsAfterJoin : 0;
    }
}
#endif
