using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Unity.Profiling;
using UnityEngine;

namespace Zombera.Core
{
    /// <summary>
    ///     Opt-in command-line switches for an automated run of a BUILT player, plus the self-timed report that run
    ///     needs in order to be measurable at all.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS. The editor's play-test loop drives a session by flipping <c>GameManager</c> fields in
    ///         memory (<c>PlayTestHarness</c>), which a player build cannot do - so a built player sits on the main
    ///         menu and the real, player-facing load can never be measured. These switches are the player-build
    ///         equivalent of that harness, and they are completely inert without the arguments: no switch, no
    ///         behaviour change, nothing logged.
    ///     </para>
    ///     <para>
    ///         The report matters as much as the auto-start. Every number the play-test loop has produced is an
    ///         EDITOR number, carrying <c>EditorLoop</c> and <c>Profiler.FlushMemoryCounters</c> on every frame and
    ///         ~12 s of <c>TickSceneTracker</c>/<c>Inspector.Tick</c> inside the load. This is how the same
    ///         quantities get read from the player instead.
    ///     </para>
    ///     <para>
    ///         THE GPU SPLIT COMES FROM <c>FrameTimingManager</c>, NOT FROM A MARKER. <c>ProfilerRecorder</c> on
    ///         <c>Gfx.WaitForPresentOnGfxThread</c> reports <c>Valid == false</c> in this build even with
    ///         <c>-profiler-enable</c> - the log shows <c>kGfxThreadingModeClientWorkerJobs</c>, and that present-wait
    ///         marker belongs to the older render-thread model. <c>FrameTimingManager</c> is the documented,
    ///         player-only route and gives <c>gpuFrameTime</c> directly; the marker probe is kept as a fallback that
    ///         names whichever marker it did find.
    ///     </para>
    /// </remarks>
    public sealed partial class GameManager
    {
        private const string AutoStartSwitch = "-zomberaAutoStart";
        private const string RunSecondsPrefix = "-zomberaRunSeconds=";
        private const string ProbePrefix = "-zomberaProbe=";
        private const string ScreenshotPrefix = "-zomberaScreenshot=";

        /// <summary>
        ///     Present-wait markers to probe, newest first. A missing name is not an error - <c>Valid</c> is false and
        ///     the next one is tried - so this stays a cheap discovery step rather than a guess baked into the report.
        /// </summary>
        private static readonly string[] PresentWaitMarkerNames =
        {
            "Gfx.WaitForPresentOnGfxThread",
            "Gfx.WaitForPresent",
            "WaitForPresentOnGfxThread",
            "Gfx.PresentFrame"
        };

        private float _commandLineQuitAfterSeconds;
        private string _commandLineProbe;
        private string _commandLineScreenshotPath;
        private int _pacingVSyncBeforeWindow;
        private int _pacingTargetFrameRateBeforeWindow;

        /// <summary>Reads the optional switches. Called from Awake, before Start consumes auto-start.</summary>
        private void ApplyCommandLineOverrides()
        {
            var args = System.Environment.GetCommandLineArgs();

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.IsNullOrEmpty(arg)) continue;

                if (string.Equals(arg, AutoStartSwitch, System.StringComparison.OrdinalIgnoreCase))
                {
                    autoStartSessionForTesting = true;
                    Debug.Log("[GameManager] " + AutoStartSwitch + " accepted: auto-starting a session.");
                    continue;
                }

                if (arg.StartsWith(ProbePrefix, System.StringComparison.OrdinalIgnoreCase))
                {
                    _commandLineProbe = arg.Substring(ProbePrefix.Length).Trim().ToLowerInvariant();
                    continue;
                }

                if (arg.StartsWith(ScreenshotPrefix, System.StringComparison.OrdinalIgnoreCase))
                {
                    _commandLineScreenshotPath = arg.Substring(ScreenshotPrefix.Length).Trim().Trim('"');
                    continue;
                }

                if (!arg.StartsWith(RunSecondsPrefix, System.StringComparison.OrdinalIgnoreCase)) continue;

                var text = arg.Substring(RunSecondsPrefix.Length);
                if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)) continue;

                _commandLineQuitAfterSeconds = Mathf.Max(1f, seconds);
                Debug.Log("[GameManager] " + arg + " accepted: will report and quit " +
                          _commandLineQuitAfterSeconds.ToString("F0", CultureInfo.InvariantCulture) +
                          "s after the session starts.");
            }

            if (_commandLineQuitAfterSeconds > 0f) StartCoroutine(CommandLineRunReport());
        }

        /// <summary>
        ///     Waits for the session to reach Playing, reports the player-facing load time, samples frames for the
        ///     requested window, then quits the process so the run terminates by itself.
        /// </summary>
        private IEnumerator CommandLineRunReport()
        {
            // Sample the LOAD as frames, before the session reaches Playing. The editor's frames.txt showed ZERO
            // frames across a 23 s span of its load, i.e. one blocking native operation; whether the player has the
            // same shape decides whether the load can be improved by per-frame work at all.
            var loadFrames = 0;
            var loadSeconds = 0f;
            var loadWorstSeconds = 0f;

            while (CurrentState != GameState.Playing)
            {
                var loadDelta = Time.unscaledDeltaTime;
                loadFrames++;
                loadSeconds += loadDelta;
                if (loadDelta > loadWorstSeconds) loadWorstSeconds = loadDelta;
                yield return null;
            }

            // This is the number the editor harness calls joinedMs - measured in the PLAYER, with no editor in the
            // loop and no profiler attached.
            var joinedSeconds = Time.realtimeSinceStartup;
            Debug.Log("[BuildReport] reachedPlayingAtStartupSeconds=" +
                      joinedSeconds.ToString("F2", CultureInfo.InvariantCulture));
            Debug.Log("[BuildReport] loadShape frames=" + loadFrames +
                      " managedSeconds=" + loadSeconds.ToString("F1", CultureInfo.InvariantCulture) +
                      " worstFrameMs=" + (loadWorstSeconds * 1000f).ToString("F1", CultureInfo.InvariantCulture) +
                      " - few frames carrying one huge one means a single blocking native load; many small frames " +
                      "mean per-frame work that can actually be optimised.");

            BeginMeasurementWindow();

            using var gpuWait = CreatePresentWaitRecorder(out var presentMarkerName);
            using var renderCounters = new RenderCounterSet();

            var frames = 0;
            var totalSeconds = 0f;
            var worstSeconds = 0f;
            var gpuWaitTotalMs = 0d;
            var gpuWaitSamples = 0;

            // Per-second buckets, so a STALL is visible as a stall rather than averaged into a mean. The window
            // previously kept only frames/total/worst, which cannot distinguish "one 330 ms hitch at join" from
            // "a 330 ms hitch every 3 seconds" - and those need opposite fixes. Measured: every probe run reports
            // worstFrameMs 323-337 ms even at half render scale, so the hitch is real and not GPU work.
            var buckets = new List<FrameBucket>(64);

            while (totalSeconds < _commandLineQuitAfterSeconds)
            {
                var delta = Time.unscaledDeltaTime;
                frames++;
                totalSeconds += delta;
                if (delta > worstSeconds) worstSeconds = delta;

                AccumulateBucket(buckets, totalSeconds, delta);

                if (gpuWait.Valid && gpuWait.Count > 0)
                {
                    gpuWaitTotalMs += gpuWait.LastValueAsDouble / 1000000d;
                    gpuWaitSamples++;
                }

                renderCounters.Sample();
                yield return null;
            }

            LogFrameWindowSummary(frames, totalSeconds, worstSeconds);
            LogFrameDistribution(buckets);
            LogFrameTimingSummary();
            LogPresentWaitSummary(gpuWait, presentMarkerName, gpuWaitTotalMs, gpuWaitSamples);
            renderCounters.Log();
            LogSceneDiagnostics();
            EndMeasurementWindow();
            yield return CaptureScreenshot();

            Debug.Log("[BuildReport] quitting.");
            Application.Quit();
        }

        /// <summary>
        ///     Writes one PNG of the live player, so "is the world actually on screen?" is answerable from the artefact
        ///     rather than from someone describing it. Every number in this report can look healthy while the player
        ///     renders an empty field - measured: the terrain, the HUD and 34 fps were all fine in a build whose
        ///     buildings never materialised.
        /// </summary>
        private IEnumerator CaptureScreenshot()
        {
            if (string.IsNullOrEmpty(_commandLineScreenshotPath)) yield break;

            // CaptureScreenshot reads the back buffer at the END of a frame, so the process has to survive several
            // more frames or the file is never written and the run reports a screenshot that does not exist.
            ScreenCapture.CaptureScreenshot(_commandLineScreenshotPath);
            for (var i = 0; i < 5; i++) yield return new WaitForEndOfFrame();

            var written = System.IO.File.Exists(_commandLineScreenshotPath);
            Debug.Log("[BuildReport] screenshot=" + _commandLineScreenshotPath + " written=" + written);
        }

        /// <summary>
        ///     Sets up the sample window so that its numbers mean something.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         VSYNC IS TURNED OFF FOR THE WINDOW, and that is not a gameplay opinion - it is what makes the window
        ///         measurable at all. The first player runs measured 32.4-34.7 ms against <c>vSyncCount=1</c>, i.e.
        ///         pinned to exactly two 16.67 ms refresh intervals. On a refresh-quantised frame every improvement
        ///         smaller than a whole interval is INVISIBLE: the GPU can shed 8 ms of work and the report still says
        ///         33.3 ms. Uncapped, the same number becomes the real cost and moves when the frame gets cheaper.
        ///     </para>
        ///     <para>
        ///         The probe switch exists so a GPU hypothesis can be A/B tested without editing code between runs:
        ///         each probe removes one candidate cost, and the drop in <c>gpuMs</c> attributes it. This is only
        ///         reachable through the command-line report, so a shipped player is unaffected.
        ///     </para>
        /// </remarks>
        private void BeginMeasurementWindow()
        {
            _pacingVSyncBeforeWindow = QualitySettings.vSyncCount;
            _pacingTargetFrameRateBeforeWindow = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            Debug.Log("[BuildReport] display " + Screen.width + "x" + Screen.height +
                      " " + Screen.fullScreenMode +
                      " - gpuMs only compares between runs at the same resolution.");

            var probeNote = ApplyProbe();
            Debug.Log("[BuildReport] measurement window: vSync " + _pacingVSyncBeforeWindow + " -> 0, targetFrameRate " +
                      _pacingTargetFrameRateBeforeWindow + " -> -1, probe=" +
                      (string.IsNullOrEmpty(_commandLineProbe) ? "(none)" : _commandLineProbe) + probeNote +
                      " - an uncapped frame is the only way a GPU win smaller than one refresh interval shows up.");
        }

        private void EndMeasurementWindow()
        {
            QualitySettings.vSyncCount = _pacingVSyncBeforeWindow;
            Application.targetFrameRate = _pacingTargetFrameRateBeforeWindow;
        }

        private void LogFrameWindowSummary(int frames, float totalSeconds, float worstSeconds)
        {
            var meanMs = frames > 0 ? totalSeconds * 1000f / frames : 0f;
            Debug.Log("[BuildReport] windowSeconds=" + totalSeconds.ToString("F1", CultureInfo.InvariantCulture) +
                      " frames=" + frames +
                      " meanFrameMs=" + meanMs.ToString("F1", CultureInfo.InvariantCulture) +
                      " worstFrameMs=" + (worstSeconds * 1000f).ToString("F1", CultureInfo.InvariantCulture) +
                      " meanFps=" + (meanMs > 0f ? (1000f / meanMs) : 0f).ToString("F1", CultureInfo.InvariantCulture));

            // A frame time that is exactly a whole multiple of the refresh interval is a FLOOR, not a cost. The window
            // runs with vsync off (see BeginMeasurementWindow), so this line reports what pacing WAS, which is what a
            // reader of an earlier report needs in order to compare against it at all.
            Debug.Log("[BuildReport] pacing shippedVsync=" + _pacingVSyncBeforeWindow +
                      " shippedTargetFrameRate=" + _pacingTargetFrameRateBeforeWindow +
                      " - the window itself ran uncapped; if meanFrameMs is near a whole multiple of the refresh " +
                      "interval in a report that did NOT disable vsync, that frame was capped, not saturated.");
        }

        /// <summary>
        ///     The CPU/GPU split, from the player-only timing API. <c>gpuFrameTime</c> was never available in the
        ///     editor - <c>frameGpuTimeMs</c> there always fell back to the frame time - so this is the first
        ///     measurement that can say whether the frame is GPU-bound.
        /// </summary>
        private static void LogFrameTimingSummary()
        {
            var buffer = new FrameTiming[64];
            var count = FrameTimingManager.GetLatestTimings((uint)buffer.Length, buffer);
            if (count == 0)
            {
                Debug.Log("[BuildReport] frameTiming=unavailable (FrameTimingManager returned no completed frames).");
                return;
            }

            double cpu = 0d, gpu = 0d, mainThread = 0d, renderThread = 0d, presentWait = 0d;
            for (var i = 0; i < (int)count; i++)
            {
                cpu += buffer[i].cpuFrameTime;
                gpu += buffer[i].gpuFrameTime;
                mainThread += buffer[i].cpuMainThreadFrameTime;
                renderThread += buffer[i].cpuRenderThreadFrameTime;
                presentWait += buffer[i].cpuMainThreadPresentWaitTime;
            }

            var samples = (double)count;
            var cpuMs = cpu / samples;
            var gpuMs = gpu / samples;
            var mainThreadMs = mainThread / samples;

            Debug.Log("[BuildReport] frameTiming frames=" + count +
                      " cpuMs=" + cpuMs.ToString("F2", CultureInfo.InvariantCulture) +
                      " gpuMs=" + gpuMs.ToString("F2", CultureInfo.InvariantCulture) +
                      " mainThreadMs=" + mainThreadMs.ToString("F2", CultureInfo.InvariantCulture) +
                      " renderThreadMs=" + (renderThread / samples).ToString("F2", CultureInfo.InvariantCulture) +
                      " mainThreadPresentWaitMs=" + (presentWait / samples).ToString("F2", CultureInfo.InvariantCulture) +
                      " - " + DescribeFrameBound(cpuMs, gpuMs, mainThreadMs));
        }

        /// <summary>
        ///     States which processor the frame is waiting on, from the timings rather than from a fixed string.
        /// </summary>
        /// <remarks>
        ///     THE VERDICT WAS PREVIOUSLY HARD-CODED AND THEREFORE WRONG. The line used to end with a fixed
        ///     "gpuMs at or above cpuMs means the frame is GPU-bound", which printed verbatim on a run measuring
        ///     cpuMs=10.16 against gpuMs=5.45 - the GPU was idle half the frame while the report told the reader
        ///     the GPU was the limiter. A report that asserts a conclusion its own numbers contradict is worse
        ///     than one that states no conclusion, because it is acted on.
        /// </remarks>
        private static string DescribeFrameBound(double cpuMs, double gpuMs, double mainThreadMs)
        {
            // The GPU is only the limiter when it is at least level with the CPU AND the main thread is not
            // already saturated; otherwise main-thread work is what the next millisecond has to come out of.
            if (gpuMs >= cpuMs && mainThreadMs < gpuMs)
                return "GPU-BOUND: gpuMs (" + gpuMs.ToString("F2", CultureInfo.InvariantCulture) +
                       ") is at or above cpuMs and the main thread is not saturated - reduce pixel/GPU work.";

            return "CPU-BOUND: gpuMs (" + gpuMs.ToString("F2", CultureInfo.InvariantCulture) +
                   ") is below cpuMs (" + cpuMs.ToString("F2", CultureInfo.InvariantCulture) +
                   "), so the GPU idles part of each frame and main-thread work (" +
                   mainThreadMs.ToString("F2", CultureInfo.InvariantCulture) +
                   ") is the limiter - a GPU-side change cannot raise this frame rate.";
        }

        private static void LogPresentWaitSummary(
            ProfilerRecorder gpuWait, string markerName, double totalMs, int samples)
        {
            if (samples > 0)
            {
                Debug.Log("[BuildReport] gfxWaitForPresentMeanMs=" +
                          (totalMs / samples).ToString("F2", CultureInfo.InvariantCulture) +
                          " over " + samples + " frames via '" + markerName + "'.");
                return;
            }

            Debug.Log("[BuildReport] gfxWaitForPresent=unavailable - probed " + PresentWaitMarkerNames.Length +
                      " marker names, none present in this build. Use frameTiming above for the CPU/GPU split.");
        }

        /// <summary>
        ///     Returns the first present-wait marker this build actually has, and names it. A recorder for a marker
        ///     that does not exist is simply invalid, so probing costs nothing and removes the guesswork that made the
        ///     first player run report "no profiler" while <c>-profiler-enable</c> was in fact passed.
        /// </summary>
        private static ProfilerRecorder CreatePresentWaitRecorder(out string matchedName)
        {
            for (var i = 0; i < PresentWaitMarkerNames.Length; i++)
            {
                var candidate = PresentWaitMarkerNames[i];
                var recorder = new ProfilerRecorder(
                    ProfilerCategory.Internal, candidate, 1, ProfilerRecorderOptions.Default);
                if (!recorder.Valid)
                {
                    recorder.Dispose();
                    continue;
                }

                matchedName = candidate;
                return recorder;
            }

            matchedName = null;
            return default;
        }
    }
}
