#if UNITY_EDITOR
// PlayTestRecorder.cs
// The play-session half of the play-test loop: everything that must happen WHILE Unity is in play mode.
//
// WHY THIS IS [InitializeOnLoad] AND NOT AN EditorJobQueue JOB. An EditorJobQueue job is one synchronous
// Func<EditorJobResult> on EditorApplication.update. Entering play mode reloads the script domain (Boot's
// EditorSettings has EnterPlayModeOptions=DisableSceneReload only, so the DOMAIN still reloads), and a reload
// destroys that delegate - a job cannot span the entry. Worse, a job that BLOCKED for the length of a load
// would be exactly the "MCP call doing real work" failure AGENTS.md section 9 exists to prevent, because the
// client would time out and re-queue it about ten times.
//
// So the arm step only starts play mode (see PlayTestHarness) and this class picks the run up from
// SessionState, which survives the reload. The pattern is copied from CharacterCreatorPipeline, which had to
// survive a reload for the same reason.
//
// ARTIFACTS ARE WRITTEN BEFORE ExitPlaymode(). Exiting play mode causes a second reload, so anything still
// held in a static at that point is gone. run.json, frames.txt and the rest are therefore written while the
// session is still live, and only the post-reload facts (flag restore, dirty-flag clearing) are appended
// afterwards in complete.txt.
//
// NOTHING HERE IS CALLED FROM MCP. The agent arms the run with one small call and then reads files.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using Zombera.Core;
using Zombera.UI.Menus;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Observes one armed play session and writes its artifacts. Does nothing for an unarmed Play.</summary>
    [InitializeOnLoad]
    public static partial class PlayTestRecorder
    {
        /// <summary>
        ///     Wall-clock ceiling on a run. A load that never joins must not leave the editor in play mode
        ///     forever, and a bounded job is a rule of this project (AGENTS.md section 9, rule 3).
        /// </summary>
        /// <remarks>
        ///     Raised from 180 s on 2026-10-17, and made overridable, because the ceiling was shorter than the
        ///     thing it was measuring: World.unity integrates in 390-400 s (measured over three consecutive
        ///     loads), so EVERY run recorded "TIMED OUT before joining the world" no matter how healthy it was.
        ///     A ceiling that fires before the signal it waits for turns a slow load into a permanent false
        ///     failure, which is exactly how it was read. Call <see cref="SetMaxPlaySeconds" /> to tune it for a
        ///     single investigation without editing this file again.
        /// </remarks>
        private const double DefaultMaxPlaySeconds = 900d;

        /// <summary>
        ///     SessionState override for the ceiling, so a value chosen for one investigation survives the
        ///     domain reload that play mode itself causes.
        /// </summary>
        private const string MaxPlaySecondsKey = "Zombera.PlayTest.MaxPlaySeconds";

        /// <summary>Sets the wall-clock ceiling for subsequent runs. Returns the value now in force.</summary>
        public static string SetMaxPlaySeconds(double seconds)
        {
            if (seconds <= 0d)
            {
                SessionState.EraseFloat(MaxPlaySecondsKey);
                return "maxPlaySeconds reset to default " + DefaultMaxPlaySeconds.ToString(CultureInfo.InvariantCulture);
            }

            SessionState.SetFloat(MaxPlaySecondsKey, (float)seconds);
            return "maxPlaySeconds=" + seconds.ToString(CultureInfo.InvariantCulture);
        }

        private static double EffectiveMaxPlaySeconds
        {
            get
            {
                var stored = SessionState.GetFloat(MaxPlaySecondsKey, 0f);
                return stored > 0f ? stored : DefaultMaxPlaySeconds;
            }
        }

        /// <summary>How many top messages the report keeps.</summary>
        private const int TopMessageCount = 30;

        private enum Phase
        {
            Idle,
            Loading,
            Settling,
            Done
        }

        private static Phase _phase = Phase.Idle;
        private static bool _updateSubscribed;

        private static string _runId;
        private static string _label;
        private static string _armedUtc;
        private static int _settleSeconds;
        private static bool _perfTrace;
        private static bool _deepProfile;
        private static bool _hierarchyOnlyCapture;
        private static int _captureClearDelaySeconds;
        private static bool _unCapFrameRate;
        private static bool _leaveInPlayMode;
        private static string _overrideField;
        private static bool _overrideValue;

        private static double _playStart;
        private static double _deadline;
        private static string _playStartedUtc;
        private static string _joinedUtc;
        private static string _settleEndUtc;
        private static string _exitedUtc;

        private static long _joinedMs = -1L;
        private static long _overlayHiddenMs = -1L;
        private static string _joinedFrom = "none";
        private static bool _overlayWasVisible;
        private static bool _sawLoadingWorld;

        private static PlayTestCensusBlock _census;
        private static PlayTestConfoundBlock _confounds;

        private static string _binaryLogPath;
        private static bool _binaryLogActive;
        private static long _binaryLogBytes = -1L;
        private static bool _previousAllocationCallstacks;

        /// <summary>
        ///     Ceiling on the binary capture, checked while it runs. A hierarchy capture of a load that
        ///     deserialises a 1782 MB scene is large, and this project has already had its disk and its log
        ///     caches strained; an unbounded diagnostic file is not a diagnostic.
        /// </summary>
        private const long MaxBinaryLogBytes = 512L * 1024L * 1024L;

        private static int _binaryLogSizeCheckTick;
        private static bool _binaryLogTruncated;

        /// <summary>The profiler's enabled state before a deep run touched it, so it can be put back.</summary>
        private static bool _profilerWasEnabledBeforeDeep;
        private static bool _profilerTouchedByDeep;

        /// <summary>First and last profiler frame of the post-join window, for the gameplay ranking.</summary>
        private static int _gameplayWindowFirstFrame = -1;
        private static int _gameplayWindowLastFrame = -1;

        /// <summary>Profiler window options as they were found, so the loop leaves them alone.</summary>
        private static bool _profileEditorBefore = true;
        private static bool _profileGpuBefore;

        /// <summary>True when GPU timing could not be trusted, so the report says so instead of guessing.</summary>
        private static bool _gpuProfilingUnavailable;

        /// <summary>How many of the retained frames the gameplay ranking samples.</summary>
        private const int ProfilerRankFrames = 400;

        /// <summary>
        ///     Markers given a full per-frame series in profile-gameplay.txt, matched by substring.
        /// </summary>
        /// <remarks>
        ///     A SUBSET ON PURPOSE. Each entry costs a stride-1 re-read of the window, so this list is the
        ///     handful of markers whose per-frame distribution someone is actually trying to reconcile - not
        ///     every marker in the ranking. Names are substrings because the engine spells a managed marker as
        ///     "&lt;assembly&gt;.dll!&lt;Namespace&gt;::&lt;Method&gt;() [Invoke]"; "ZombieManager.Update" is enough and stays
        ///     readable. Add to this list when a screenshot needs explaining, not pre-emptively.
        /// </remarks>
        private static readonly string[] SeriesMarkers =
        {
            "ZombieManager.Update",
            "ZombieAnimationController.OnEnable",
            "ZombieController.OnEnable"
        };

        /// <summary>When the armed flag was first seen, for the give-up timer. -1 when nothing is armed.</summary>
        private static double _armedObservedAt = -1d;

        /// <summary>How long an armed run may sit without play mode arriving before it is abandoned.</summary>
        private const double ArmedGiveUpSeconds = 90d;

        /// <summary>
        ///     How long the Zombies stage completing may precede GameState.Playing before the stage is accepted
        ///     as the join signal. Measured gap on a healthy run was ~1.4 s, so this leaves ample headroom while
        ///     still catching a genuinely stuck transition.
        /// </summary>
        private const double StageFallbackGraceMs = 6000d;

        static PlayTestRecorder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;

            // AND A POLLED FALLBACK, which is the part that matters. EnteredPlayMode is a ONE-SHOT event, and
            // it is raised inside the same assembly reload that runs this constructor, so it can fire before
            // the subscription above exists. Measured: it did - play mode came up, the game ran for minutes,
            // and the recorder never started, because nothing ever re-tested the condition. Polling it is
            // what makes a missed edge self-correcting instead of silent.
            EditorApplication.update += Watchdog;

            // Subscribed for the lifetime of the domain, not just while capturing. The static constructor runs
            // as soon as the play-mode reload finishes, and the play-mode STATE callback arrives later, so
            // subscribing only on that callback would miss the first logs of the session - which is where the
            // loading screen announces itself. The cost when idle is one boolean test per log message.
            Application.logMessageReceived += OnLogMessage;

            // A reload can land mid-session (a script edit during play). SessionState outlives it, so the
            // capture is re-established rather than lost.
            TryBeginCapture();
        }

        /// <summary>
        ///     Turns "armed and playing" into a condition that is re-tested every frame rather than an edge that
        ///     can be missed, and abandons an arm that never reaches play mode so it cannot block every later
        ///     arm behind a stale flag.
        /// </summary>
        private static void Watchdog()
        {
            if (_phase != Phase.Idle)
            {
                if (_phase == Phase.Done)
                    LogRefusedOnce("watchdog");

                _armedObservedAt = -1d;
                return;
            }

            if (!SessionState.GetBool(PlayTestHarness.ArmedKey, false))
            {
                _armedObservedAt = -1d;
                return;
            }


            if (_armedObservedAt < 0d)
                _armedObservedAt = EditorApplication.timeSinceStartup;

            if (EditorApplication.isPlaying)
            {
                Debug.Log("[PlayTestRecorder] armed and in play mode but not capturing; starting capture now " +
                          "(the play-mode state callback was missed).");
                TryBeginCapture();
                return;
            }

            if (EditorApplication.timeSinceStartup - _armedObservedAt < ArmedGiveUpSeconds)
                return;

            AbandonArm("play mode was never entered within " + ArmedGiveUpSeconds + "s of arming");
        }

        /// <summary>
        ///     Gives up on an arm that never reached play mode. Without this the armed flag would stay set and
        ///     every later arm would be refused, which is a much worse failure than the one being reported.
        /// </summary>
        private static void AbandonArm(string reason)
        {
            var lines = PlayTestHarness.RestoreFlagsInternal("abandoned arm");
            lines.Add("dirtyFlagsCleared=" + SceneDirtiness.ClearForTests("playtest: abandoned arm"));

            SessionState.EraseBool(PlayTestHarness.ArmedKey);
            SessionState.EraseBool(PlayTestHarness.FlagRestoreKey);
            SessionState.EraseString(PlayTestHarness.RunIdKey);
            _armedObservedAt = -1d;

            Debug.LogWarning("[PlayTestRecorder] abandoning arm: " + reason + ". " + string.Join("; ", lines));
        }

        // ---------------------------------------------------------------- play mode transitions

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.ExitingEditMode:
                    ResetPhaseForNewSession();
                    break;

                case PlayModeStateChange.EnteredPlayMode:
                    TryBeginCapture();
                    break;

                case PlayModeStateChange.ExitingPlayMode:
                    if (_phase is Phase.Loading or Phase.Settling)
                        Finish("ABORTED: play mode exited early");
                    break;

                case PlayModeStateChange.EnteredEditMode:
                    FinalizeAfterExit();
                    break;
            }
        }

        private static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            TrackSettleMarker(condition);

            if (_phase is Phase.Loading or Phase.Settling)
                PlayTestCapture.AcceptLog(condition, stackTrace, type);
        }

        // ---------------------------------------------------------------- capture lifecycle

        /// <summary>Puts maximumDeltaTime back. Idempotent, and never lets a probe change outlive its run.</summary>
        private static void RestoreMaxDeltaTimeProbe()
        {
            if (!_maxDeltaTimeTouched)
                return;

            _maxDeltaTimeTouched = false;

            try
            {
                Time.maximumDeltaTime = _maxDeltaTimeBefore;
            }
            catch (Exception)
            {
                // Play-mode teardown can refuse; the value is session-scoped anyway.
            }
        }

        /// <summary>
        ///     Caps the physics catch-up a single frame may owe, so the join hitch stops being multiplied.
        /// </summary>
        /// <remarks>
        ///     THE MEASUREMENT THIS SERVES. The join hitch is Physics.Simulate -&gt; PxScene.simulate at 1137 ms on
        ///     ONE frame (p50 0.40 ms), and the profiler shows PxScene.simulate called 3-5 times inside it. The
        ///     physics scene is static throughout - the collider census reads 73182 on every sampled frame, and
        ///     Instantiate / GameObject.AddComponent never fire - so nothing is being built; the scene is simply
        ///     being simulated several times.
        ///
        ///     ProjectSettings has Maximum Allowed Timestep at Unity's default 0.33333334 with a ~0.02 s fixed
        ///     timestep, so after the ~21 s load a frame may owe up to ~16 steps. Setting maximumDeltaTime to
        ///     AT OR BELOW the fixed timestep permits exactly ONE step per frame, which separates the two
        ///     hypotheses: if the spike falls to roughly one step's cost, catch-up multiplication is the
        ///     mechanism; if it stays ~1137 ms, a single first step really is that expensive.
        ///
        ///     SESSION-SCOPED AND REVERTED. Time.maximumDeltaTime is a play-mode-only property; the shipped
        ///     project setting is untouched, and the previous value is restored on every exit path.
        /// </remarks>
        private static void ApplyMaxDeltaTimeProbe()
        {
            if (!ExperimentClampMaxDeltaTime)
                return;

            try
            {
                _maxDeltaTimeBefore = Time.maximumDeltaTime;
                _maxDeltaTimeTouched = true;
                Time.maximumDeltaTime = Time.fixedDeltaTime;
                Debug.Log("[PlayTestRecorder] clamp probe: maximumDeltaTime " +
                          _maxDeltaTimeBefore.ToString("F4", CultureInfo.InvariantCulture) + " -> " +
                          Time.maximumDeltaTime.ToString("F4", CultureInfo.InvariantCulture) +
                          " (one physics step per frame max)");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayTestRecorder] could not clamp maximumDeltaTime: " + exception.Message);
            }
        }

        /// <summary>
        ///     OFF. The clamp experiment is finished and its hypothesis was REFUTED, so it no longer runs.
        /// </summary>
        /// <remarks>
        ///     RESULT (measured 2026-10-01). Setting maximumDeltaTime to the fixed timestep - permitting exactly
        ///     ONE physics step per frame instead of up to ~16 - changed the join spike by nothing:
        ///     Physics.Simulate max 1137.18 ms before, 1153.61 ms after, on a run whose control markers read
        ///     15-30% HIGHER (so the null result is not an artefact of a faster run masking a win).
        ///
        ///     CONCLUSION: the spike is NOT physics catch-up multiplication. A SINGLE physics step immediately
        ///     after the world load genuinely costs ~1.15 s. The profiler's "calls=3-5" was incidental. Any fix
        ///     targeting step COUNT is therefore pointless; the target is the cost of that first step, over a
        ///     scene holding 73,182 static colliders and exactly one rigidbody.
        ///
        ///     Left in the file rather than deleted because the mechanism is one line to re-arm, and because the
        ///     negative result is worth more than the code.
        /// </remarks>
        private const bool ExperimentClampMaxDeltaTime = false;

        private static float _maxDeltaTimeBefore;
        private static bool _maxDeltaTimeTouched;

        /// <summary>
        ///     Starts or resumes capture for an armed run. Idempotent: it is called from the static constructor,
        ///     from EnteredPlayMode, and after a mid-session reload.
        /// </summary>
        private static void TryBeginCapture()
        {
            if (_phase != Phase.Idle)
            {
                if (_phase == Phase.Done)
                    LogRefusedOnce("begin");

                return;
            }

            if (!SessionState.GetBool(PlayTestHarness.ArmedKey, false))
                return;

            if (!EditorApplication.isPlaying)
                return;

            _runId = SessionState.GetString(PlayTestHarness.RunIdKey, string.Empty);
            if (string.IsNullOrEmpty(_runId))
                return;

            _label = SessionState.GetString(PlayTestHarness.LabelKey, "run");
            _armedUtc = SessionState.GetString(PlayTestHarness.ArmedUtcKey, string.Empty);
            _settleSeconds = SessionState.GetInt(PlayTestHarness.SettleKey, 5);
            _perfTrace = SessionState.GetBool(PlayTestHarness.PerfTraceKey, false);
            _deepProfile = SessionState.GetBool(PlayTestHarness.DeepProfileKey, false);
            _hierarchyOnlyCapture = SessionState.GetBool(PlayTestHarness.HierarchyOnlyKey, false);
            _captureClearDelaySeconds = SessionState.GetInt(PlayTestHarness.CaptureClearDelayKey, 0);
            _unCapFrameRate = SessionState.GetBool(PlayTestHarness.UnCapKey, false);
            _leaveInPlayMode = SessionState.GetBool(PlayTestHarness.LeaveInPlayKey, false);
            _overrideField = SessionState.GetString(PlayTestHarness.OverrideFieldKey, string.Empty);
            _overrideValue = SessionState.GetBool(PlayTestHarness.OverrideValueKey, false);
            LoadSettleGateOptions();
            LoadGameSimOptions();

            _playStart = EditorApplication.timeSinceStartup;
            _deadline = _playStart + EffectiveMaxPlaySeconds;
            _playStartedUtc = UtcNow();
            _joinedMs = -1L;
            _overlayHiddenMs = -1L;
            _joinedFrom = "none";
            _overlayWasVisible = false;
            _sawLoadingWorld = false;
            _census = null;
            _confounds = null;
            _binaryLogBytes = -1L;

            var runDirectory = PlayTestReportWriter.RunDirectory(_runId);
            PlayTestCapture.OpenConsole(Path.Combine(runDirectory, "console.log"), _playStart);
            PlayTestFrameSampler.BeginClock();

            // CLEAR AND RECORD, PROGRAMMATICALLY, ON EVERY PLAY. The Profiler is left recording for the whole
            // session so the run can be read afterwards exactly like a hand-made recording in the Profiler
            // window - but cleared first, so a previous run or a hand recording cannot bleed into this one.
            StartProfilerRecording();

            // The binary capture starts HERE, at play-mode entry, not at join. It was originally started at
            // join alongside the counter recorders, which meant a deep run captured only the steady state -
            // the exact opposite of what a deep run is for. The profiler's own overhead during the load is
            // real, which is why this is opt-in and why a deep run's timings are never compared to a baseline.
            //
            // EXCEPT for a hierarchy-only run, which is deliberately started at JOIN instead. Measured
            // 2026-10-01: capturing from play-mode entry reached 553,302,932 bytes against the 512 MB ceiling
            // even with allocation callstacks disabled, was truncated, and ProfilerDriver.LoadProfile then
            // REFUSED it - so the capture was useless for the question it was taken for. The 21-second world
            // load dominates that budget, and the stall being investigated sits AFTER join, so recording the
            // load buys nothing and costs the whole capture.
            if (!_hierarchyOnlyCapture)
                StartBinaryProfilerLog();

            SubscribeUpdate();

            _phase = Phase.Loading;
            SessionState.SetBool(PlayTestHarness.CaptureStartedKey, true);
            Debug.Log("[PlayTestRecorder] capturing run " + _runId + " label=" + _label +
                      " settle=" + _settleSeconds + "s perfTrace=" + _perfTrace +
                      " deepProfile=" + _deepProfile + " unCap=" + _unCapFrameRate);
        }

        private static void SubscribeUpdate()
        {
            if (_updateSubscribed)
                return;

            EditorApplication.update += Tick;
            _updateSubscribed = true;
        }

        private static void UnsubscribeUpdate()
        {
            if (!_updateSubscribed)
                return;

            EditorApplication.update -= Tick;
            _updateSubscribed = false;
        }

        /// <summary>
        ///     Clears the profiler and restarts the binary capture a few seconds after join, so the capture
        ///     contains steady-state gameplay instead of the join transient.
        /// </summary>
        /// <remarks>
        ///     WHY THROW AWAY THE FIRST SECONDS. The join transient holds a single ~1100 ms frame. A profiler
        ///     capture's size is driven by frame DURATION as much as by frame count, so that one frame consumes
        ///     buffer out of all proportion to its share of the timeline: measured, a 20 s capture started at
        ///     join reached 550,731,988 bytes against the recorder's 512 MB ceiling and was TRUNCATED, and a
        ///     truncated capture is one ProfilerDriver.LoadProfile may refuse outright.
        ///
        ///     The transient is also already understood and separately measured, so recording it again buys
        ///     nothing. Clearing a few seconds in spends the entire buffer on the part a hand-played session is
        ///     actually asking about. Runs once: the flag latches.
        /// </remarks>
        private static void MaybeResetCaptureForGameplayWindow()
        {
            if (_captureClearedForGameplayWindow) return;
            if (_captureClearDelaySeconds <= 0) return;
            if (!_binaryLogActive) return;
            if (_phase != Phase.Settling) return;
            if (_settleEnteredAt <= 0d) return;

            if (EditorApplication.timeSinceStartup - _settleEnteredAt < _captureClearDelaySeconds)
                return;

            _captureClearedForGameplayWindow = true;

            try
            {
                // Stop, discard every frame, then restart - so the capture begins at a clean buffer rather than
                // inheriting the transient's cost.
                UnityEditorInternal.ProfilerDriver.enabled = false;
                UnityEditorInternal.ProfilerDriver.ClearAllFrames();

                StopBinaryProfilerLog();

                if (File.Exists(_binaryLogPath))
                    File.Delete(_binaryLogPath);

                StartBinaryProfilerLog();

                UnityEditorInternal.ProfilerDriver.enabled = true;

                Debug.Log("[PlayTestRecorder] cleared the join transient and restarted the capture at +" +
                          _captureClearDelaySeconds.ToString(CultureInfo.InvariantCulture) +
                          "s; the recorded window is steady-state gameplay only.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayTestRecorder] could not reset the capture for the gameplay window: " +
                                 exception.Message);
            }
        }

        private static bool _captureClearedForGameplayWindow;

        /// <summary>When the settle window opened, so the gameplay-capture delay can be measured from join.</summary>
        private static double _settleEnteredAt;

        // ---------------------------------------------------------------- the per-frame tick

        private static void Tick()
        {
            if (_phase is Phase.Idle or Phase.Done)
            {
                UnsubscribeUpdate();
                return;
            }

            if (!EditorApplication.isPlaying)
                return;

            PlayTestFrameSampler.Tick();
            PlayTestCapture.SampleTimeline();
            TrackOverlayHidden();
            CheckBinaryLogSize();
            MaybeResetCaptureForGameplayWindow();
            EvaluateSettleGate();

            var state = CurrentGameState();
            if (state == GameState.LoadingWorld)
                _sawLoadingWorld = true;

            if (AdvanceByState(state))
                return;

            if (EditorApplication.timeSinceStartup >= _deadline)
                Finish(_phase == Phase.Settling
                    ? "TIMED OUT during the settle window"
                    : "TIMED OUT before joining the world");
        }

        /// <summary>
        ///     Moves the run on as a function of game state. Returns true when the run finished, so the caller
        ///     skips the deadline check.
        /// </summary>
        /// <remarks>
        ///     THE ORDER OF THESE TWO CHECKS MATTERS, and iteration 0 proved it. The Zombies-stage fallback used
        ///     to have equal priority, so on a normal run it fired first: measured, it joined at 67400 ms with
        ///     GameState still LoadingWorld, while the real transition to Playing came at 68520 ms. That made
        ///     joinedMs 1.1 s early AND opened the settle window across the tail of the load, so the "steady
        ///     state" numbers included load work. The stage is now only a LAST RESORT, held back until the
        ///     primary signal has had a grace period to arrive.
        /// </remarks>
        private static bool AdvanceByState(GameState state)
        {
            if (_phase == Phase.Loading)
            {
                if (state == GameState.Playing)
                {
                    Join("playing");
                    return false;
                }

                if (StageFallbackReady())
                {
                    Join("zombies-stage-fallback");
                    return false;
                }

                // A load that gives up returns to the menu. Only treated as failure AFTER LoadingWorld was
                // seen, because MainMenu is also the state the session boots into.
                if (_sawLoadingWorld && state == GameState.MainMenu)
                {
                    Finish("FAILED: returned to main menu before joining");
                    return true;
                }

                return false;
            }

            if (_phase == Phase.Settling && (PlayTestFrameSampler.SettleExpired || GameSimRouteComplete()))
            {
                if (string.IsNullOrEmpty(_settleEndUtc))
                    _settleEndUtc = UtcNow();
                Finish("joined+settled");
                return true;
            }

            return false;
        }

        /// <summary>
        ///     True only when every stage has finished AND GameState.Playing has still not arrived after the
        ///     grace period. Reaching the end of the stage pipeline without Playing means the transition itself
        ///     is stuck, which is the case this fallback exists to report rather than hang on.
        /// </summary>
        private static bool StageFallbackReady()
        {
            var zombiesCompletedAt = PlayTestCapture.StageCompletedAtMs("Zombies");
            if (zombiesCompletedAt < 0d)
                return false;

            return ElapsedMs() - zombiesCompletedAt >= StageFallbackGraceMs;
        }

        private static GameState CurrentGameState() =>
            GameManager.HasInstance ? GameManager.Instance.CurrentState : GameState.Booting;

        private static void TrackOverlayHidden()
        {
            var visible = LoadingScreenOverlay.IsVisible;

            if (visible)
            {
                _overlayWasVisible = true;
                return;
            }

            if (_overlayWasVisible && _overlayHiddenMs < 0L)
                _overlayHiddenMs = ElapsedMs();
        }

        // ---------------------------------------------------------------- join

        /// <summary>
        ///     Snaps the gameplay camera to its SETTLED pose before the census is taken, so every run frames the
        ///     same world and two runs can be compared at all.
        /// </summary>
        /// <remarks>
        ///     WHY. <c>PlayerFollowCamera.LateUpdate</c> moves the camera with
        ///     <c>Vector3.Lerp(position, desired, smoothSpeed * Time.deltaTime)</c> and slerps the rotation, so where
        ///     it sits when the world is joined depends on the HISTORY OF FRAME DELTAS - and a load is a handful of
        ///     2-4 s stalls alternating with bursts of short frames. Measured 2026-10-01 on ONE build: six runs
        ///     landed in two poses, which the census reports as <c>visible</c> ~672 or ~630. Those two poses measured
        ///     21.0 ms and 17.6 ms, with gpuMs 10.6 and 8.5 - a 3.4 ms spread, LARGER than every effect measured
        ///     after the duplicate-world-camera fix. It is why a shadow-quality change appeared to be a 3 ms win
        ///     until the runs were stratified by <c>visible</c>.
        ///     <para>
        ///         Re-setting the same target re-snaps: <c>SetTarget</c> calls <c>SnapToTarget</c> when the target is
        ///         unchanged. That makes the pose a pure function of the player's spawn position, and the spawn IS
        ///         deterministic - every run logs (9734.10, 31.58, 7973.00).
        ///     </para>
        /// </remarks>
        private static void PinMeasurementCamera()
        {
            var camera = Zombera.UI.DisplayCameraUtility.FindDisplayCamera();
            if (camera == null) return;

            var follow = camera.GetComponent<Zombera.Characters.PlayerFollowCamera>();
            if (follow == null || follow.Target == null) return;

            follow.SetTarget(follow.Target);
        }

        private static void Join(string from)
        {
            _joinedMs = ElapsedMs();
            _joinedFrom = from;
            _joinedUtc = UtcNow();

            // The camera is snapped to its settled pose FIRST, so the census below and the settle window after it
            // both describe a framing that does not depend on how the load's frame deltas happened to fall.
            BeginGameSimIfArmed();
            if (!_gameSim) PinMeasurementCamera();

            // Census and confounds run BEFORE the settle window opens. They are whole-scene finds, and their
            // cost must not land inside the window they would then be reported as part of the game's frame time.
            _census = PlayTestFrameSampler.CaptureCensus();
            _confounds = PlayTestFrameSampler.CaptureConfounds(_unCapFrameRate);

            if (!JoinWithSettleGate())
                PlayTestFrameSampler.StartSettle(_settleSeconds, _unCapFrameRate);

            ApplyMaxDeltaTimeProbe();

            // Re-read after StartSettle so the recorded pacing is the pacing the window actually ran under.
            _confounds.targetFrameRate = Application.targetFrameRate;
            _confounds.vSyncCount = QualitySettings.vSyncCount;
            _confounds.frameRateUncapped = _unCapFrameRate;

            // Allocation callstacks are switched on only now, at join, even though the binary log has been
            // running since play-mode entry. Recording an allocation stack for every allocation the LOAD makes
            // is far more expensive than recording the load's hierarchy, and the load's hierarchy is the part
            // that answers "where did these 23 seconds go". Steady state is where allocation callstacks earn
            // their cost, because that is where per-frame churn is the question.
            // Allocation callstacks are what make a capture too large to load in this project: measured
            // 2026-10-01, a deep capture reached 560,676,270 bytes against the 512 MB ceiling, was truncated, and
            // ProfilerDriver.LoadProfile then REFUSED it. A hierarchy-only run skips them so the capture stays
            // loadable, which is the whole point when the question is "what dominated this frame".
            if (_hierarchyOnlyCapture)
            {
                // Started HERE, not at play-mode entry, so the 21-second load cannot consume the whole capture
                // budget. The stall this capture exists to attribute happens AFTER join.
                Debug.Log("[PlayTestRecorder] hierarchy-only capture: starting capture at join, no allocation callstacks.");
                StartBinaryProfilerLog();
            }
            else
            {
                EnableAllocationCallstacks();
            }

            // The gameplay window starts here. Everything from join to the end of the run is what the aggregate
            // ranking describes, which is the "walk around a bit" part rather than the load.
            _gameplayWindowFirstFrame = CurrentProfilerFrameIndex();
            _gameplayWindowLastFrame = -1;

            _phase = Phase.Settling;
            _settleEnteredAt = EditorApplication.timeSinceStartup;
            Debug.Log("[PlayTestRecorder] joined via " + from + " at " + _joinedMs + "ms; sampling " +
                      _settleSeconds + "s");
        }

        private static void EnableAllocationCallstacks()
        {
            if (!_binaryLogActive)
                return;

            try
            {
                _previousAllocationCallstacks = Profiler.enableAllocationCallstacks;
                Profiler.enableAllocationCallstacks = true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayTestRecorder] allocation callstacks unavailable: " + exception.Message);
            }
        }

        /// <summary>
        ///     Clears the profiler and starts it recording, so every run is read the same way and no run inherits
        ///     another's frames.
        /// </summary>
        /// <remarks>
        ///     THREE FLAGS MATTER HERE, and none of them is the history length I first invented (ProfilerDriver
        ///     has no such property - re-read the API rather than guessing it):
        ///     <list type="bullet">
        ///         <item><c>profileEditor = false</c> keeps the editor's own frames out of the recording. Measured
        ///         on a hand-made recording, one frame was 3,625 of 3,883 ms pure <c>EditorLoop</c>, and another
        ///         carried 889 ms of it. Left on, that noise swamps the gameplay attribution this exists for.</item>
        ///         <item><c>profileGPU = true</c> is what makes <c>frameGpuTimeMs</c> readable at all; without it
        ///         the field reads 0, which is indistinguishable from a genuinely idle GPU - and "is this
        ///         CPU-bound or GPU-bound" is the first question any frame profile has to answer.</item>
        ///         <item>both are restored at the end of the run, so the loop does not silently rewrite the
        ///         user's own Profiler window settings.</item>
        ///     </list>
        /// </remarks>
        private static void StartProfilerRecording()
        {
            try
            {
                _profileEditorBefore = UnityEditorInternal.ProfilerDriver.profileEditor;
                _profileGpuBefore = UnityEditorInternal.ProfilerDriver.profileGPU;

                UnityEditorInternal.ProfilerDriver.ClearAllFrames();
                UnityEditorInternal.ProfilerDriver.enabled = true;
                UnityEditorInternal.ProfilerDriver.profileEditor = false;

                // Only ask for GPU timing where Unity says it can actually deliver it. Forcing it on an
                // unsupported or driver-buggy setup produced meanGpuMs 97.36 against meanCpuMs 97.50 - two
                // independent measurements agreeing to 0.15% is not a coincidence, it is frameGpuTimeMs falling
                // back to the frame time. A fabricated CPU/GPU ratio is worse than no ratio, because it would
                // send the whole optimisation effort to the wrong processor.
                if (UnityEditorInternal.ProfilerDriver.isGPUProfilerSupported &&
                    !UnityEditorInternal.ProfilerDriver.isGPUProfilerBuggyOnDriver)
                {
                    UnityEditorInternal.ProfilerDriver.profileGPU = true;
                }
                else
                {
                    _gpuProfilingUnavailable = true;
                    Debug.LogWarning("[PlayTestRecorder] GPU profiling is unavailable on this setup (" +
                                     "supported=" + UnityEditorInternal.ProfilerDriver.isGPUProfilerSupported +
                                     ", buggyDriver=" +
                                     UnityEditorInternal.ProfilerDriver.isGPUProfilerBuggyOnDriver +
                                     "); the report will say gpuMs is unavailable rather than guess.");
                }

                UnityEngine.Profiling.Profiler.enabled = true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayTestRecorder] could not start profiler recording: " + exception.Message);
            }
        }

        private static void RestoreProfilerSettings()
        {
            try
            {
                UnityEditorInternal.ProfilerDriver.profileEditor = _profileEditorBefore;
                UnityEditorInternal.ProfilerDriver.profileGPU = _profileGpuBefore;
            }
            catch (Exception)
            {
                // Leaving these flipped only affects the Profiler window's own options; never fail a run for it.
            }
        }

        private static int CurrentProfilerFrameIndex()
        {
            try
            {
                return UnityEditorInternal.ProfilerDriver.lastFrameIndex;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>
        ///     Ranks the markers over the join-to-end window and writes profile-gameplay.txt.
        /// </summary>
        /// <remarks>
        ///     This is the half of the loop that the Profiler window would otherwise provide by hand: one file
        ///     per run, in the same shape as the window's Selection Highlights, so two runs of two different code
        ///     states can be compared line by line instead of by eye.
        /// </remarks>
        private static void WriteGameplayProfile()
        {
            if (_gameplayWindowFirstFrame < 0 || _gameplayWindowLastFrame < _gameplayWindowFirstFrame)
                return;

            try
            {
                var builder = new System.Text.StringBuilder();
                builder.AppendLine("runId=" + _runId);
                builder.AppendLine("label=" + _label);
                builder.AppendLine("joinedMs=" + _joinedMs.ToString(CultureInfo.InvariantCulture));
                builder.AppendLine("window=join..runEnd");
                if (_gpuProfilingUnavailable)
                    builder.AppendLine("gpuTiming=UNRELIABLE on this setup; ignore any gpu number below");

                builder.AppendLine();
                PlayTestProfilerRanking.AppendRange(
                    builder, _gameplayWindowFirstFrame, _gameplayWindowLastFrame, ProfilerRankFrames,
                    SeriesMarkers);

                PlayTestReportWriter.WriteRunFile(_runId, "profile-gameplay.txt", builder.ToString());
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayTestRecorder] could not write the gameplay profile: " + exception.Message);
            }
        }

        private static void StartBinaryProfilerLog()        {
            if (!_deepProfile)
                return;

            try
            {
                _binaryLogPath = Path.Combine(PlayTestReportWriter.RunDirectory(_runId), "capture.raw");
                Directory.CreateDirectory(Path.GetDirectoryName(_binaryLogPath) ?? PlayTestReportWriter.PlayTestRoot);

                // Order matters: the profiler must be enabled, then logFile, then enableBinaryLog.
                _profilerWasEnabledBeforeDeep = Profiler.enabled;
                _profilerTouchedByDeep = true;
                Profiler.enabled = true;

                Profiler.logFile = _binaryLogPath;
                Profiler.enableBinaryLog = true;
                _binaryLogActive = true;
            }
            catch (Exception exception)
            {
                _binaryLogActive = false;
                Debug.LogWarning("[PlayTestRecorder] binary profiler log unavailable: " + exception.Message);
            }
        }

        /// <summary>
        ///     Enforces the capture's size ceiling while it runs. Checked every 60 ticks rather than every frame
        ///     because a FileInfo is a filesystem call, and a bounded diagnostic must not become the cost it is
        ///     trying to measure.
        /// </summary>
        private static void CheckBinaryLogSize()
        {
            if (!_binaryLogActive)
                return;

            if (++_binaryLogSizeCheckTick % 60 != 0)
                return;

            try
            {
                if (!File.Exists(_binaryLogPath))
                    return;

                var length = new FileInfo(_binaryLogPath).Length;
                if (length < MaxBinaryLogBytes)
                    return;

                _binaryLogTruncated = true;
                StopBinaryProfilerLog();
                Debug.LogWarning("[PlayTestRecorder] binary profiler capture hit the " + MaxBinaryLogBytes +
                                 "-byte ceiling and was stopped; the bytes written so far are still openable.");
            }
            catch (Exception)
            {
                // A size check must never be the reason a run fails.
            }
        }

        private static void StopBinaryProfilerLog()        {
            if (!_binaryLogActive)
                return;

            _binaryLogActive = false;
            try
            {
                Profiler.enableBinaryLog = false;
                Profiler.enableAllocationCallstacks = _previousAllocationCallstacks;

                // Put the profiler back the way the deep run found it. The sampler restores its own view of
                // the flag, so without this a deep run would leave the profiler enabled for the rest of the
                // editor session and quietly change the cost of everything measured afterwards.
                if (_profilerTouchedByDeep)
                {
                    Profiler.enabled = _profilerWasEnabledBeforeDeep;
                    _profilerTouchedByDeep = false;
                }
            }
            catch (Exception)
            {
                // Play-mode teardown can invalidate these; the file size below is the part that matters.
            }

            try
            {
                _binaryLogBytes = File.Exists(_binaryLogPath) ? new FileInfo(_binaryLogPath).Length : -1L;
            }
            catch (Exception)
            {
                _binaryLogBytes = -1L;
            }
        }

        // ---------------------------------------------------------------- finish

        private static void Finish(string outcome)
        {
            if (_phase == Phase.Done)
                return;

            _phase = Phase.Done;
            UnsubscribeUpdate();

            PlayTestFrameSampler.Finish();
            RestoreMaxDeltaTimeProbe();
            StopBinaryProfilerLog();

            // Read the gameplay window BEFORE exiting play mode: exiting reloads the domain and the frames go
            // with it. This is the "record, then look at it like the Profiler window" half of the loop.
            _gameplayWindowLastFrame = CurrentProfilerFrameIndex();
            WriteGameplayProfile();
            RestoreProfilerSettings();

            _exitedUtc = UtcNow();
            if (string.IsNullOrEmpty(_settleEndUtc))
                _settleEndUtc = _exitedUtc;

            PlayTestRunReport report;
            try
            {
                report = BuildReport(outcome);
                WriteArtifacts(report);
            }
            catch (Exception exception)
            {
                Debug.LogError("[PlayTestRecorder] could not write run artifacts: " + exception);
            }

            PlayTestCapture.CloseConsole();

            // Hand the post-reload work over. Everything it needs must be in SessionState, because this
            // method's statics do not survive the exit reload.
            SessionState.SetString(PlayTestHarness.WriteErrorKey, PlayTestReportWriter.LastError ?? string.Empty);
            SessionState.SetBool(PlayTestHarness.FlagRestoreKey, true);
            SessionState.SetBool(PlayTestHarness.ArmedKey, false);
            ClearGameSimRunFlags();

            Debug.Log("[PlayTestRecorder] run " + _runId + " finished outcome='" + outcome + "' joinedMs=" +
                      _joinedMs + "; exiting play mode.");

            if (_leaveInPlayMode)
            {
                // Deliberately NOT exiting. The artifacts are complete and marked with ready.txt, and the test
                // flags stay flipped because play mode is still live - RestoreFlagsInternal runs when play mode
                // finally ends, driven by FlagRestoreKey rather than by this method's statics.
                PlayTestReportWriter.WriteReady(
                    _runId,
                    new[]
                    {
                        "outcome=" + outcome,
                        "joinedMs=" + _joinedMs.ToString(CultureInfo.InvariantCulture),
                        "runDirectory=" + PlayTestReportWriter.RunDirectory(_runId),
                        "next=inspect the Profiler window, then PlayTestHarness.Abort() to end and clean up"
                    });

                Debug.Log("[PlayTestRecorder] leaving the editor in play mode on purpose (leaveInPlayMode); " +
                          "call PlayTestHarness.Abort() when you are done looking.");
                return;
            }

            EditorApplication.ExitPlaymode();
        }

        private static PlayTestRunReport BuildReport(string outcome) => new()
        {
            runId = _runId,
            label = _label,
            outcome = outcome,
            joinedMs = _joinedMs,
            joinedFrom = _joinedFrom,
            overlayHiddenMs = _overlayHiddenMs,
            settleGate = _gateActive ? _gateOutcome : string.Empty,
            markerSeenMs = _markerSeenMs,
            settleStartMs = _settleStartMs,
            timestamps = BuildTimestamps(),
            stages = PlayTestCapture.BuildStages(),
            perfScopes = PlayTestCapture.BuildPerfScopes(),
            loadPhase = PlayTestFrameSampler.BuildLoadPhase(),
            settlePhase = PlayTestFrameSampler.BuildSettlePhase(),
            counters = PlayTestFrameSampler.BuildCounterBlocks(),
            memory = PlayTestFrameSampler.CaptureMemory(),
            console = PlayTestCapture.BuildConsoleBlock(),
            topMessages = PlayTestCapture.BuildTopMessages(TopMessageCount),
            census = _census ?? new PlayTestCensusBlock(),
            confounds = _confounds ?? PlayTestFrameSampler.CaptureConfounds(false),
            options = BuildOptions(),
            harnessErrors = CollectHarnessErrors()
        };

        private static PlayTestTimestamps BuildTimestamps() => new()
        {
            armedUtc = _armedUtc,
            playStartedUtc = _playStartedUtc,
            joinedUtc = _joinedUtc,
            settleEndUtc = _settleEndUtc,
            exitedUtc = _exitedUtc
        };

        private static PlayTestOptionsBlock BuildOptions() => new()
        {
            settleSeconds = _settleSeconds,
            settleFrom = SettleFromLabel(),
            settleMarker = SettleMarkerOption(),
            settleMinSecondsAfterJoin = SettleMinSecondsAfterJoinOption(),
            perfTrace = _perfTrace,
            deepProfile = _deepProfile,
            unCapFrameRate = _unCapFrameRate,
            leaveInPlayMode = _leaveInPlayMode,
            gameManagerOverride = _overrideField ?? string.Empty,
            gameManagerOverrideValue = _overrideValue,
            binaryProfilerLog = _deepProfile,
            binaryProfilerLogPath = _binaryLogPath,
            binaryProfilerLogBytes = _binaryLogBytes,
            binaryProfilerLogTruncated = _binaryLogTruncated        };

        private static List<string> CollectHarnessErrors()
        {
            var errors = new List<string>();
            var captureErrors = PlayTestCapture.HarnessErrors;
            for (var i = 0; i < captureErrors.Count; i++)
                errors.Add(captureErrors[i]);

            if (!string.IsNullOrEmpty(PlayTestReportWriter.LastError))
                errors.Add(PlayTestReportWriter.LastError);

            if (_joinedMs < 0L)
                errors.Add("the world was never joined; settle-window counters are unavailable");

            return errors;
        }

        private static void WriteArtifacts(PlayTestRunReport report)
        {
            PlayTestReportWriter.EnsureRunDirectory(_runId);
            PlayTestReportWriter.WriteRunFile(_runId, "stages.txt", PlayTestReportWriter.FormatStages(report));
            PlayTestReportWriter.WriteRunFile(_runId, "frames.txt", PlayTestReportWriter.FormatFrames(report));
            PlayTestReportWriter.WriteRunFile(
                _runId,
                "console-wastage.txt",
                PlayTestReportWriter.FormatConsoleWastage(
                    report,
                    PlayTestCapture.BuildShapeLines(TopMessageCount),
                    report.topMessages));
            PlayTestReportWriter.WriteRunFile(
                _runId,
                "loading-timeline.txt",
                PlayTestCapture.BuildTimelineText());
            PlayTestReportWriter.WriteRunFile(
                _runId,
                "perf-scopes.txt",
                PlayTestReportWriter.FormatPerfScopes(report));

            // run.json goes last inside the run directory: a run.json that exists is a run that finished.
            PlayTestReportWriter.WriteRunJson(_runId, report);
            PlayTestReportWriter.AppendLedger(report);
            PlayTestReportWriter.WriteLatest(_runId, SummaryLine(report));
        }

        private static string SummaryLine(PlayTestRunReport report)
        {
            var builder = new System.Text.StringBuilder();
            builder.Append("outcome=").Append(report.outcome)
                .Append(" joinedMs=").Append(report.joinedMs.ToString(CultureInfo.InvariantCulture))
                .Append(" settleFrames=").Append(report.settlePhase?.frames ?? 0)
                .Append(" settleP50ms=").Append(
                    (report.settlePhase?.medianMs ?? 0d).ToString("F1", CultureInfo.InvariantCulture))
                .Append(" warnings=").Append(report.console.warning)
                .Append(" errors=").Append(report.console.error)
                .Append(" exceptions=").Append(report.console.exception);
            AppendGameSimSummary(builder);
            return builder.ToString();
        }

        // ---------------------------------------------------------------- post-reload

        /// <summary>
        ///     Runs in the NEW domain after play mode has exited: restores what the harness changed, clears the
        ///     dirty flags the session left behind, and closes the run out with complete.txt.
        /// </summary>
        private static void FinalizeAfterExit()
        {
            var runId = SessionState.GetString(PlayTestHarness.RunIdKey, string.Empty);

            // Armed-but-never-captured must ALSO reach the restore. Gating only on FlagRestoreKey (which Finish
            // sets) meant an arm whose capture never began left autoStartSessionForTesting flipped forever -
            // exactly the leak the harness refuses to arm on top of.
            var restorePending = SessionState.GetBool(PlayTestHarness.FlagRestoreKey, false);
            var armedButUnfinished = SessionState.GetBool(PlayTestHarness.ArmedKey, false);
            if ((!restorePending && !armedButUnfinished) || string.IsNullOrEmpty(runId))
                return;

            var lines = PlayTestHarness.RestoreFlagsInternal("after play-test run");
            lines.Add("captureStarted=" + SessionState.GetBool(PlayTestHarness.CaptureStartedKey, false));
            lines.Add("finalisedVia=" + (restorePending ? "completed run" : "arm that never captured"));
            lines.Add("dirtyFlagsCleared=" + SceneDirtiness.ClearForTests("playtest: after run"));

            var writeError = SessionState.GetString(PlayTestHarness.WriteErrorKey, string.Empty);
            lines.Add("reportWriteError=" + (string.IsNullOrEmpty(writeError) ? "<none>" : writeError));
            lines.Add("completeUtc=" + UtcNow());

            PlayTestReportWriter.WriteComplete(runId, lines);

            SessionState.EraseBool(PlayTestHarness.ArmedKey);
            SessionState.EraseBool(PlayTestHarness.FlagRestoreKey);
            SessionState.EraseBool(PlayTestHarness.CaptureStartedKey);
            SessionState.EraseString(PlayTestHarness.RunIdKey);
            SessionState.EraseString(PlayTestHarness.LabelKey);
            SessionState.EraseString(PlayTestHarness.WriteErrorKey);
            SessionState.EraseString(PlayTestHarness.OverrideFieldKey);

            Debug.Log("[PlayTestRecorder] run " + runId + " closed out: " + string.Join("; ", lines));
        }

        // ---------------------------------------------------------------- helpers

        private static long ElapsedMs() =>
            _playStart <= 0d ? 0L : (long)Math.Round((EditorApplication.timeSinceStartup - _playStart) * 1000d);

        private static string UtcNow() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
    }
}
#endif
