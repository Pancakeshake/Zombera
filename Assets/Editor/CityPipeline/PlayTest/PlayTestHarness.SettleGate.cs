#if UNITY_EDITOR
// PlayTestHarness.SettleGate.cs
// The marker-armed entry point and the arm-time half of the settle gate.
//
// WHY IT EXISTS. A run that measures steady state must not open its settle window at the first frame of
// GameState.Playing: the world-tile streamer is still finishing its first pass there, and measuring during
// that pass reports the streamer's own work as gameplay (api3.md section 3). ArmAfterLogMarker therefore
// records a console substring and defers the window until the subsystem says it is ready.
//
// WHAT LIVES WHERE. This file only records the gate in SessionState and writes it into the arm-time
// manifest. The recorder owns the runtime decision (PlayTestRecorder.SettleGate.cs), because the decision
// has to survive the play-mode domain reload and is made while play mode is live.

using UnityEditor;

namespace Zombera.Editor.PlayTest
{
    public static partial class PlayTestHarness
    {
        // ---------------------------------------------------------------- SessionState keys
        // Public for the same reason the other keys are: PlayTestRecorder reads the exact same strings in
        // the new domain after play mode has reloaded the script assembly.

        /// <summary>Console substring that must be seen before the settle window may open. Empty = no gate.</summary>
        public const string SettleMarkerKey = "Zombera.PlayTest.SettleMarker";

        /// <summary>Seconds that must pass after join before the marker may open the settle window.</summary>
        public const string SettleMinSecondsAfterJoinKey = "Zombera.PlayTest.SettleMinSecondsAfterJoin";

        /// <summary>Seconds after join at which the window opens even though the marker was never seen.</summary>
        public const string SettleMarkerTimeoutKey = "Zombera.PlayTest.SettleMarkerTimeoutSeconds";

        // ---------------------------------------------------------------- arm

        /// <summary>
        ///     Arms a run exactly like <see cref="Arm" />, except the settle window opens only when the world
        ///     has joined, a console line containing <paramref name="settleAfterLogContains" /> has been logged
        ///     since play-mode entry, and <paramref name="minSecondsAfterJoin" /> seconds have passed since the
        ///     join. A marker that never arrives opens the window at
        ///     <paramref name="markerTimeoutSeconds" /> after join instead, so a missing marker cannot turn a
        ///     run into a wall-clock timeout.
        /// </summary>
        /// <remarks>
        ///     The wall-clock ceiling still applies: the gate delays the SETTLE window, not the run's deadline.
        ///     Every other Arm* entry point leaves the gate empty and therefore behaves exactly as before.
        /// </remarks>
        public static string ArmAfterLogMarker(
            string label,
            int settleSeconds,
            bool perfTrace,
            string settleAfterLogContains,
            int minSecondsAfterJoin,
            int markerTimeoutSeconds)
        {
            if (string.IsNullOrWhiteSpace(settleAfterLogContains))
                return "REFUSED: settleAfterLogContains is required for a marker-armed run.";

            if (markerTimeoutSeconds <= 0)
                return "REFUSED: markerTimeoutSeconds must be positive.";

            return ArmCore(
                label,
                settleSeconds,
                perfTrace,
                false,
                false,
                false,
                null,
                false,
                settleMarker: settleAfterLogContains,
                settleMinSecondsAfterJoin: minSecondsAfterJoin,
                settleMarkerTimeoutSeconds: markerTimeoutSeconds);
        }

        // ---------------------------------------------------------------- arm job hooks

        /// <summary>
        ///     Records the gate before the manifest is written, so the manifest and the post-reload recorder
        ///     read the same values. Erases a previous run's gate when this run has none.
        /// </summary>
        internal static void PrepareSettleGate(
            string settleMarker,
            int minSecondsAfterJoin,
            int markerTimeoutSeconds)
        {
            SessionState.SetString(SettleMarkerKey, settleMarker ?? string.Empty);
            SessionState.SetInt(SettleMinSecondsAfterJoinKey, minSecondsAfterJoin < 0 ? 0 : minSecondsAfterJoin);
            SessionState.SetInt(SettleMarkerTimeoutKey, markerTimeoutSeconds);
        }

        /// <summary>
        ///     Rewrites the arm-time manifest options for a marker run. A run with no marker keeps the existing
        ///     <c>settleFrom=playing</c> output byte-for-byte.
        /// </summary>
        internal static void ApplySettleGateManifestOptions(PlayTestOptionsBlock options)
        {
            var marker = SessionState.GetString(SettleMarkerKey, string.Empty);
            if (string.IsNullOrEmpty(marker))
                return;

            options.settleFrom = "marker";
            options.settleMarker = marker;
            options.settleMinSecondsAfterJoin = SessionState.GetInt(SettleMinSecondsAfterJoinKey, 0);
        }
    }
}
#endif
