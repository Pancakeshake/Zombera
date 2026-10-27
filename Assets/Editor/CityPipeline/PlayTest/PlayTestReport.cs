#if UNITY_EDITOR
// PlayTestReport.cs
// Serializable shape of one play-test run.
//
// WHY DTOs AND NOT A HAND-BUILT STRING: every number the loop acts on has to be readable by a machine AND by
// a human, and JsonUtility is what this project already uses for its run reports (WorldDevelopmentTestOrchestrator
// writes WorldTestRunReport the same way). The DTO is deliberately flat: JsonUtility silently drops
// dictionaries, interfaces and properties, so the counter list is a List of concrete blocks rather than a map.
//
// run.json must be WRITTEN BEFORE ExitPlaymode(), because exiting play mode reloads the script domain and
// destroys the static state holding these values. Facts that are only known after the reload (flag restore,
// dirty-flag clearing) therefore live in complete.txt, not here.

using System;
using System.Collections.Generic;

namespace Zombera.Editor.PlayTest
{
    [Serializable]
    public sealed class PlayTestTimestamps
    {
        public string armedUtc;
        public string playStartedUtc;
        public string joinedUtc;
        public string settleEndUtc;
        public string exitedUtc;
        public string completeUtc;
    }

    /// <summary>One loading stage, parsed from the GameManager stage log lines.</summary>
    [Serializable]
    public sealed class PlayTestStageEntry
    {
        public string name;
        public bool seen;
        public bool timedOut;
        public double ms;

        /// <summary>True when the stage exceeded <c>loadingStageBottleneckWarningSeconds</c>, so it logged as a warning.</summary>
        public bool warning;

        public string detail;
    }

    /// <summary>A counter's window statistics. <c>available=false</c> means the name does not exist in this Unity build.</summary>
    [Serializable]
    public sealed class PlayTestCounterBlock
    {
        public string key;
        public string unit;
        public bool available;
        public double last;
        public double mean;
        public double p50;
        public double p95;
        public double max;
    }

    /// <summary>
    ///     One <c>PerfTrace.Measure</c> scope observed in the console. These are the sub-stage numbers: they sit
    ///     INSIDE the five loading stages, so they are what says which part of a 7 s stage is the 7 s.
    /// </summary>
    /// <remarks>
    ///     Read from the console rather than from a ProfilerRecorder on purpose. Each of these scopes runs once,
    ///     during the load, and the settle window covers the seconds afterwards - so a recorder would read zero
    ///     and report a fast subsystem. The scope's own log line carries its exact duration, and reading it
    ///     costs nothing in a baseline run. (Profiler.BeginSample in PerfTrace.Scope is unconditional; only the
    ///     Debug.Log is gated by PerfTrace.Enabled, so a perfTrace run is what produces these lines.)
    /// </remarks>
    [Serializable]
    public sealed class PlayTestScopeEntry
    {
        public string name;
        public int count;
        public double totalMs;
        public double maxMs;
        public double lastMs;
    }

    /// <summary>One phase of frame timing. The load phase has no counters; the settle phase is the 5 s window.</summary>
    [Serializable]
    public sealed class PlayTestFramePhase
    {
        public string phase;
        public int frames;
        public double totalMs;
        public double medianMs;
        public double p95Ms;
        public double maxMs;
        public double fpsMedian;

        /// <summary>
        ///     Frames slower than 50 ms / 100 ms. These are the load STALLS, and they are the reason the load
        ///     phase is sampled at all: a stage that takes 7 s as one frozen frame and a stage that takes 7 s
        ///     as 420 smooth frames look identical in the stage table but are not the same problem.
        /// </summary>
        public int framesOver50ms;

        public int framesOver100ms;
        public bool truncated;

        /// <summary>Per-second buckets as <c>t=0-1s frames=57 medianMs=16.8 p95Ms=17.2</c>, oldest first.</summary>
        public List<string> buckets;
    }

    [Serializable]
    public sealed class PlayTestMemoryBlock
    {
        public double monoUsedMB;
        public double totalAllocatedMB;
        public double totalReservedMB;
        public double gcAllocAtStartMB;
    }

    [Serializable]
    public sealed class PlayTestConsoleBlock
    {
        public int total;
        public int log;
        public int warning;
        public int error;
        public int exception;
        public int assert;
        public int distinctExact;
        public int distinctShape;
        public bool truncated;
        public bool foldingOverflow;
        public long consoleLogBytes;
    }

    /// <summary>A folded console message: how many times it fired, and a sample of its text.</summary>
    [Serializable]
    public sealed class PlayTestMessageCount
    {
        public int count;
        public string level;
        public string text;
        public string firstAtMs;
        public string lastAtMs;
    }

    /// <summary>
    ///     One-shot object census at the moment the world was joined. Counters explain nothing on their own -
    ///     a draw-call count means one thing with 40 renderers in view and another with 40,000, and the census
    ///     is what separates "the renderer is drawing too much" from "there is too much to draw".
    /// </summary>
    /// <remarks>
    ///     Every type here is a plain <c>UnityEngine</c> type on purpose. Counting gameplay types would mean
    ///     binding this editor tool to runtime assemblies whose namespaces it does not own, so a rename
    ///     elsewhere would break the harness compile. The typed finds are run ONCE, at join, never per frame.
    /// </remarks>
    [Serializable]
    public sealed class PlayTestCensusBlock
    {
        public int renderers;
        public int visibleRenderers;
        public int terrains;
        public int lodGroups;
        public int navMeshAgents;
        public int cameras;
        public int enabledCameras;
        public int canvases;
        public int colliders;
        public int rigidbodies;
        public int audioSources;
        public int particleSystems;
        public int lights;
        public string gameState;
    }

    /// <summary>Everything that must be identical between two runs for their numbers to be comparable.</summary>
    [Serializable]
    public sealed class PlayTestConfoundBlock
    {
        public List<string> openScenes;
        public int sceneCount;
        public int sceneViews;
        public int gameViews;
        public int profilerWindows;

        /// <summary>
        ///     Inspector windows, recorded because they are not cosmetic: measured from a profiler capture,
        ///     <c>Inspector.Tick</c> cost 2,412 ms of a single 31,963 ms load frame and
        ///     <c>Application.TickSceneTracker</c> (the Scene View's scene tracking) cost another 6,856 ms. That
        ///     is ~9.3 s of editor-window overhead inside a load a standalone build would not pay at all, so two
        ///     runs with different editor layouts are not comparable and neither is a build-equivalent number.
        /// </summary>
        public int inspectorWindows;
        public int screenWidth;
        public int screenHeight;
        public int targetFrameRate;
        public int vSyncCount;
        public int qualityLevel;
        public string qualityName;
        public string graphicsDevice;
        public string processor;
        public string fullScreenMode;
        public bool frameRateUncapped;
    }

    [Serializable]
    public sealed class PlayTestOptionsBlock
    {
        public int settleSeconds;
        public string settleFrom;

        /// <summary>
        ///     Console substring whose log line opens a marker-armed settle window. Empty for every existing
        ///     Arm* entry point, whose window opens at join.
        /// </summary>
        public string settleMarker;

        /// <summary>Seconds that must pass after join before the marker may open the window.</summary>
        public int settleMinSecondsAfterJoin;

        public bool perfTrace;
        public bool deepProfile;
        public bool unCapFrameRate;

        /// <summary>
        ///     When true the harness does NOT exit play mode, so the session can be inspected live in the
        ///     Profiler window. Artifacts are still written and `ready.txt` marks them as complete; play mode is
        ///     then ended by hand or by <c>PlayTestHarness.Abort()</c>, which is what triggers the post-reload
        ///     cleanup in complete.txt.
        /// </summary>
        public bool leaveInPlayMode;

        /// <summary>
        ///     A GameManager serialized bool this run flipped for its duration: the field name, and the value it
        ///     was set to. Recorded because a run with an override is only comparable to another run with the
        ///     SAME override - a number without this is a number that cannot be attributed.
        /// </summary>
        public string gameManagerOverride;

        public bool gameManagerOverrideValue;

        public bool binaryProfilerLog;
        public string binaryProfilerLogPath;
        public long binaryProfilerLogBytes;

        /// <summary>True when the capture hit its size ceiling and was stopped early.</summary>
        public bool binaryProfilerLogTruncated;
    }

    /// <summary>The artifact written to <c>artifacts/playtest/&lt;runId&gt;/run.json</c>.</summary>
    [Serializable]
    public sealed class PlayTestRunReport
    {
        public string runId;
        public string label;

        /// <summary><c>joined+settled</c>, <c>TIMED OUT</c>, <c>ABORTED</c>, or <c>FAILED: &lt;reason&gt;</c>.</summary>
        public string outcome;

        public PlayTestTimestamps timestamps;

        /// <summary>Milliseconds from play-mode entry to <c>GameState.Playing</c>. -1 when it never joined.</summary>
        public long joinedMs;

        public string joinedFrom;

        /// <summary>Milliseconds from play-mode entry to the loading overlay hiding. -1 when unknown.</summary>
        public long overlayHiddenMs;

        /// <summary>
        ///     How a marker-armed settle window opened: <c>marker</c> when the marker was seen in time,
        ///     <c>timeout</c> when it opened at the marker timeout instead. Empty for a join-based run.
        /// </summary>
        public string settleGate;

        /// <summary>Milliseconds from play-mode entry to the marker log line. -1 when no marker was seen.</summary>
        public long markerSeenMs;

        /// <summary>Milliseconds from play-mode entry to the settle window actually opening. -1 when unknown.</summary>
        public long settleStartMs;

        public List<PlayTestStageEntry> stages;

        /// <summary>PerfTrace scopes seen in the console, worst total first. Empty unless the run had perfTrace on.</summary>
        public List<PlayTestScopeEntry> perfScopes;

        public PlayTestFramePhase loadPhase;
        public PlayTestFramePhase settlePhase;
        public List<PlayTestCounterBlock> counters;
        public PlayTestMemoryBlock memory;
        public PlayTestConsoleBlock console;
        public List<PlayTestMessageCount> topMessages;
        public PlayTestCensusBlock census;
        public PlayTestConfoundBlock confounds;
        public PlayTestOptionsBlock options;

        /// <summary>Anything the harness itself failed to do. A non-empty list makes the run non-comparable.</summary>
        public List<string> harnessErrors;
    }
}
#endif
