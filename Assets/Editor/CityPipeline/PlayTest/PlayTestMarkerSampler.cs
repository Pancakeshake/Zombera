#if UNITY_EDITOR
// PlayTestMarkerSampler.cs
// Per-marker self/total time and GC allocation, sampled live during a play-test settle window.
//
// WHY THIS EXISTS, AND WHAT IT IS NOT. The built-in MCP profiler tools (profiler-capture-frame,
// profiler-get-rendering-stats, profiler-get-status) are scalar readers: they return FrameTimeMs, Fps,
// TotalFrameCount, VSyncCount and a module-name list. Measured, not assumed - profiler-capture-frame returned
// `FrameTimeMs=333.3 Fps=3 TotalFrameCount=386 RealtimeSinceStartup=1803` and nothing else. They carry no
// marker identity, so they cannot attribute a frame to a method. profiler-enable-module is worse than useless:
// its own description says it edits "the wrapper's local bookkeeping set", it never calls Unity, and it
// therefore disagrees with profiler-get-status about which modules are active.
//
// The hierarchy equivalent - the thing a human reads in the Profiler window - lives in profile-tree.txt and
// profile-gameplay.txt, which need a binary capture plus a dump job. This file is the cheap middle: named
// markers, sampled every editor frame, written as text. No binary capture, no Profiler window, no MCP call in
// flight while it samples.
//
// THE NUMBER THAT MATTERS IS PER-FRAME, NOT THE TOTAL. profile-gameplay.txt reports `selfMsTotal`, a SUM over
// the sampled frames, so a 25 s window and a 5 s window differ by 5x before any code change is considered.
// AGENTS.md records that this already produced one fabricated "5x win" in this project. Every table below
// therefore leads with selfMs/frame and selfMs/call, which are comparable across windows of different length,
// and prints the raw total only as context.
//
// IT CANNOT DISCOVER MARKERS. ProfilerRecorder needs a name up front and there is no public API to enumerate
// markers, so this complements the hierarchy dump rather than replacing it: this answers "what does each of
// these known markers cost", the dump answers "what did I not think to look at". A name that does not resolve
// is REPORTED as unavailable rather than omitted, so a typo can never read as a real zero.
//
// IT MUST NEVER BREAK A RUN. Recorder creation is wrapped; an unresolvable name degrades to an unavailable row.
// Sampling is one pass over a small fixed array per frame.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Unity.Profiling;

namespace Zombera.Editor.PlayTest
{
    /// <summary>
    ///     Samples a fixed set of profiler markers across the settle window and writes
    ///     <c>artifacts/playtest/&lt;runId&gt;/markers.txt</c>.
    /// </summary>
    public static class PlayTestMarkerSampler
    {
        /// <summary>
        ///     Upper bound on sampled frames, matching the frame sampler's own cap. A settle window longer
        ///     than this truncates rather than growing without limit.
        /// </summary>
        private const int MaxFrames = 20000;

        /// <summary>Rows per table. A frame's worth of the slowest markers is what a reader can act on.</summary>
        private const int TopRows = 40;

        /// <summary>One marker to resolve and sample.</summary>
        private readonly struct MarkerSpec
        {
            /// <summary>Human label + the name to try first. Kept identical to the profile's own marker text.</summary>
            public readonly string Label;

            /// <summary>True for the engine-side control marker that cannot move because of game code.</summary>
            public readonly bool IsControl;

            public MarkerSpec(string label, bool isControl = false)
            {
                Label = label;
                IsControl = isControl;
            }
        }

        /// <summary>
        ///     The sampled markers, named EXACTLY as the engine registers them.
        /// </summary>
        /// <remarks>
        ///     WHY THESE NAMES AND NOT THE PerfTrace SCOPE LABELS. Measured 2026-10-01: this project's own
        ///     instrumentation uses PerfTrace.Measure / Profiler.BeginSample with string names ("ZAC: OnEnable",
        ///     "Zombie: Update total"). Those samples DO appear in the Profiler window's hierarchy, but they are
        ///     NOT discoverable as recordable markers - the live catalogue held 12,124 markers and ZERO
        ///     occurrences of any of those names. A report keyed on them can therefore only ever say
        ///     "unresolved", which is indistinguishable from "costs nothing".
        ///     These method-level [Invoke] markers cover the same work, ARE enumerable, and so ARE measurable -
        ///     including the exact marker the supplied capture showed at 10.55 ms.
        /// </remarks>
        private static readonly MarkerSpec[] Specs =
        {
            // The 10.55 ms marker from the supplied profiler capture, and its siblings.
            new MarkerSpec("Zombera.AI.dll!Zombera.AI::ZombieAnimationController.OnEnable() [Invoke]"),
            new MarkerSpec("Zombera.AI.dll!Zombera.AI::ZombieAnimationController.Update() [Invoke]"),
            new MarkerSpec("Zombera.AI.dll!Zombera.AI::ZombieController.OnEnable() [Invoke]"),
            new MarkerSpec("Zombera.AI.dll!Zombera.AI::ZombieController.Update() [Invoke]"),

            // The per-frame method that showed 91.25 ms of SELF time in the supplied capture.
            new MarkerSpec("Zombera.World.dll!Zombera.Systems::ZombieManager.Update() [Invoke]"),

            // The known 8.2 ms/zombie spawn cost, kept visible so the AITickManager fix stays verified.
            new MarkerSpec("Zombera.World.dll!Zombera.Systems::ZombieManager.PrewarmZombieSpawnerPoolDeferred() [Coroutine: MoveNext] [Invoke]"),

            // Drift controls: engine-internal, driven by 144 active terrains. These cannot move because of game
            // code, which is exactly what makes them able to prove two windows are comparable.
            new MarkerSpec("Terrain.UpdateSplatProperties", isControl: true),
            new MarkerSpec("TerrainManager.CullAllTerrains", isControl: true),

            // ---- zombie spawn path, bracketed to find the 33-38 ms frame ----
            // The spawn chain is: TickAmbientSpawn -> policy -> SpawnZombieWave -> per zombie:
            // FinalizeSpawnCenter (terrain), TryResolveValidatedSpawnPosition (NavMesh + physics), then
            // ZombieSpawner.SpawnZombie (Instantiate) -> OnEnable. OnEnable and Prewarm are already above and
            // together account for only ~2.8 ms of the spike, so these are the remaining candidates.
            new MarkerSpec("Instantiate"),
            new MarkerSpec("Physics.OverlapBoxNonAlloc"),
            new MarkerSpec("NavMesh.SamplePosition"),
            new MarkerSpec("GameObject.AddComponent"),

            // ---- who builds the physics scene at join? ----
            // PxScene.simulate is 813-1150 ms on the first frames after join while every PhysX SUB-task is
            // <=1.1 ms, so the cost is untraced internal shape/AABB work. The tree cannot name the source, so
            // these record the CANDIDATE BUILDERS instead: terrain colliders, streamed building colliders, and
            // the NavMesh tile bake that Unity also feeds into terrain physics.
            new MarkerSpec("Physics.Simulate"),
            new MarkerSpec("NavMesh.AddTile"),
            new MarkerSpec("Terrain.CreateTerrainGameObject"),
            new MarkerSpec("NavMeshBuilder.BuildNavMeshData"),
            new MarkerSpec("Physics.BakeMesh"),
            new MarkerSpec("Zombera.World.CityPipeline.WorldBuilder.Views::WorldBuildingMaterializer.EnsureReady() [Invoke]"),
            new MarkerSpec("Zombera.World.CityPipeline.WorldBuilder.Views::WorldBuildingMaterializer.UpdateStreaming(UnityEngine.Vector3) [Invoke]")
        };

        /// <summary>
        ///     The one metric this API can produce per marker.
        /// </summary>
        /// <remarks>
        ///     THIS IS A SINGLE-ELEMENT SET DELIBERATELY, AND BOTH OMISSIONS WERE MEASURED.
        ///
        ///     Self time: StartNew's only selector is the marker NAME (overloads are
        ///     (ProfilerCategory, string statName, int capacity, options) and (ProfilerMarker, capacity,
        ///     options)). There is no counter-name parameter, so a "Self" lane resolved the SAME counter as
        ///     Total and printed a byte-identical column.
        ///
        ///     Call count: same reason, plus the retained-sample Count was probed directly. For
        ///     TerrainManager.CullAllTerrains - read here as 883/883 non-zero frames at 3.65 ms/frame - a fresh
        ///     recorder reported count=0, because ProfilerRecorder counts RETAINED SAMPLES, which with a large
        ///     capacity reflects the window size rather than invocations. Call counts do exist, via
        ///     HierarchyFrameDataView.columnCalls, which is what profile-tree.txt reports.
        ///
        ///     Per-marker GC: "GC.Alloc" is a GLOBAL counter resolving under any category, so every marker's GC
        ///     lane returned the same frame-wide series (measured twice). Frame-wide GC is gcAllocInFrameBytes
        ///     in frames.txt.
        /// </remarks>
        private enum Metric
        {
            Total
        }

        /// <summary>Metrics per marker. PlayTestMarkerRender.MetricsPerMarker must match this count.</summary>
        private static readonly Metric[] Metrics = { Metric.Total };

        // One lane per (marker, metric). A flat array keeps the per-frame sample a single indexed loop with no
        // allocation and no dictionary lookup.
        private static ProfilerRecorder[] _lanes;
        private static bool[] _laneValid;

        /// <summary>
        ///     Growable per-lane sample storage, indexed the same way as <see cref="_lanes" />, so
        ///     <c>LaneIndex(spec, metric)</c> addresses both. Sized once from the compile-time spec list.
        /// </summary>
        private static readonly List<double>[] LaneValues = new List<double>[Specs.Length * Metrics.Length];

        /// <summary>
        ///     Per-lane count of frames whose reading was non-zero, and the largest reading seen.
        /// </summary>
        /// <remarks>
        ///     These exist to distinguish two faults that look identical in a summary table: a recorder that
        ///     reads its value a frame late (non-zero count rises, peaks appear) and a recorder that never reads
        ///     anything at all (every count stays 0). Measured 2026-10-01: every marker resolved to a VALID
        ///     recorder while every sampled total was exactly 0.0000, which is the second fault.
        /// </remarks>
        private static int[] _nonZeroFrameCounts;
        private static double[] _lanePeakValues;

        private static bool _active;
        private static int _frames;
        private static bool _truncated;
        private static string _runId;
        private static int _lanesResolved;

        /// <summary>
        ///     The catalogue name each spec actually resolved to, or null. Reported, because a spec label and the
        ///     engine's real marker name are not the same string - the scopes added to ZombieManager appear in the
        ///     catalogue as "&lt;assembly&gt;!&lt;Namespace&gt;::&lt;Method&gt;() [Invoke]", not as "Zombie: Update total".
        /// </summary>
        private static string[] _resolvedNames;

        private static int LaneIndex(int specIndex, Metric metric) => specIndex * Metrics.Length + (int)metric;

        /// <summary>
        ///     Marker names this sampler tries to resolve. Exposed so PlayTestMarkerDiagnose can ask the engine
        ///     which of them actually exist, instead of a naming scheme being guessed a second time.
        /// </summary>
        public static string[] MarkerNames
        {
            get
            {
                var names = new string[Specs.Length];
                for (var i = 0; i < Specs.Length; i++)
                    names[i] = Specs[i].Label;
                return names;
            }
        }

        /// <summary>
        ///     Counts colliders across the whole settle window, to see whether the Physics.Simulate spike
        ///     coincides with colliders being ADDED or ENABLED.
        /// </summary>
        /// <remarks>
        ///     SCHEDULE CORRECTED AFTER A FALSE NEGATIVE. The first version sampled frames 1..40 and found the
        ///     count FLAT at 73182, which looked like a refutation of the collider-burst idea - but at ~55 fps
        ///     frame 40 is only ~0.7 s in, while the spike lands at ~2.7 s (settle frames 2-4 of a window whose
        ///     join is stamped ~2 s BEFORE the loading overlay actually hides). The schedule measured the wrong
        ///     window and reported "flat" for a period the spike is not in. It now runs well past the spike.
        ///
        ///     The spike is ~1100 ms of Physics.Simulate on ONE frame while Instantiate and AddComponent never
        ///     fire, NavMesh.AddTile totals 2.8 ms, and every PhysX SUB-task is &lt;=1.1 ms - untraced internal
        ///     PhysX work rather than game-code construction the profiler can name.
        ///
        ///     It counts ENABLED colliders separately: enabling a collider that already exists is
        ///     indistinguishable from adding one as far as PhysX is concerned, and this project activates world
        ///     objects progressively, so counting only instantiated colliders could miss the real trigger.
        ///
        ///     It is two whole-scene finds, so it runs on the named frames ONLY and never per frame - the rule
        ///     PlayTestFrameSampler.CaptureCensus already follows.
        /// </remarks>
        private static readonly int[] ColliderCensusFrames =
        {
            1, 2, 3, 4, 6, 8, 12, 20, 40, 60, 80, 100, 120, 140, 160, 180, 220, 260, 300, 400
        };

        private static void SampleColliderCensus()
        {
            var wanted = false;
            for (var i = 0; i < ColliderCensusFrames.Length; i++)
            {
                if (ColliderCensusFrames[i] == _frames)
                {
                    wanted = true;
                    break;
                }
            }

            if (!wanted)
                return;

            try
            {
                var colliders = UnityEngine.Object.FindObjectsByType<Collider>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);

                var enabled = 0;
                for (var i = 0; i < colliders.Length; i++)
                {
                    if (colliders[i] != null && colliders[i].enabled)
                        enabled++;
                }

                var rigidbodies = UnityEngine.Object.FindObjectsByType<Rigidbody>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);

                var activeRigidbodies = 0;
                for (var i = 0; i < rigidbodies.Length; i++)
                {
                    if (rigidbodies[i] != null && rigidbodies[i].gameObject.activeInHierarchy)
                        activeRigidbodies++;
                }

                var text = "frame=" + _frames.ToString(CultureInfo.InvariantCulture) +
                           " colliders=" + colliders.Length.ToString(CultureInfo.InvariantCulture) +
                           " enabled=" + enabled.ToString(CultureInfo.InvariantCulture) +
                           " rigidbodies=" + rigidbodies.Length.ToString(CultureInfo.InvariantCulture) +
                           " activeRigidbodies=" + activeRigidbodies.ToString(CultureInfo.InvariantCulture) + "\n";

                var path = System.IO.Path.Combine(
                    PlayTestReportWriter.ProjectRoot, "artifacts", "playtest", "collider-census.txt");

                System.IO.File.AppendAllText(path, text);
            }
            catch (Exception)
            {
                // A diagnostic must never cost a run.
            }
        }

        /// <summary>
        ///     Resolves the marker names and opens the sampling window. Called from the frame sampler's
        ///     StartSettle, which has already switched the profiler on - recorders created while the profiler
        ///     is disabled come back invalid, so the ordering matters.
        /// </summary>
        public static void Begin()
        {
            Reset();

            _runId = SessionState.GetString(PlayTestHarness.RunIdKey, string.Empty);
            _active = true;

            var laneCount = Specs.Length * Metrics.Length;
            _lanes = new ProfilerRecorder[laneCount];
            _laneValid = new bool[laneCount];
            _resolvedNames = new string[Specs.Length];

            // Enumerate what the engine actually exposes, once, and resolve each spec against it. A label is a
            // QUERY, not a name: the engine spells a managed marker as
            // "<assembly>.dll!<Namespace>::<Method>() [Invoke]", so matching on the label alone finds nothing.
            // Exact match wins; otherwise a unique case-insensitive substring match is accepted. Ambiguity is
            // refused rather than guessed, because guessing is what produced a wrong report once already.
            var catalogue = EnumerateMarkerNames();

            for (var s = 0; s < Specs.Length; s++)
            {
                var resolved = ResolveMarkerName(Specs[s].Label, catalogue);
                _resolvedNames[s] = resolved;

                if (resolved == null)
                    continue;

                for (var m = 0; m < Metrics.Length; m++)
                {
                    var lane = LaneIndex(s, Metrics[m]);

                    if (!TryCreateRecorder(resolved, Metrics[m], out var recorder))
                        continue;

                    _lanes[lane] = recorder;
                    _laneValid[lane] = true;
                    LaneValues[lane] = new List<double>(1024);
                    _lanesResolved++;
                }
            }

            // Run the engine-side marker diagnostic at the same moment, while the scopes are registered. It
            // writes artifacts/playtest/marker-diagnose.txt and never throws. Without it, a name that does not
            // resolve is indistinguishable from a marker that costs nothing, which is how the first live run
            // produced 20 identical rows.
            PlayTestMarkerDiagnose.Run(MarkerNames);

            // And the raw recorder readings, which answer a question markers.txt cannot: a recorder can report
            // Valid == true while LastValue stays 0.0 forever. Counting frames is what separates "the value
            // arrives late" from "it never arrives".
            _nonZeroFrameCounts = new int[laneCount];
            _lanePeakValues = new double[laneCount];
        }

        /// <summary>Every marker name the engine currently exposes. Delegated to PlayTestMarkerCatalog.</summary>
        private static List<string> EnumerateMarkerNames() => PlayTestMarkerCatalog.Enumerate();

        private static string ResolveMarkerName(string label, List<string> catalogue) =>
            PlayTestMarkerCatalog.Resolve(label, catalogue);

        /// <summary>Records one frame. Called from the frame sampler's Tick.</summary>
        public static void Sample()
        {
            if (!_active || _lanes == null)
                return;

            if (_frames >= MaxFrames)
            {
                _truncated = true;
                return;
            }

            _frames++;

            SampleColliderCensus();

            for (var lane = 0; lane < _lanes.Length; lane++)
            {
                if (!_laneValid[lane])
                    continue;

                var list = LaneValues[lane];
                if (list == null)
                    continue;
                if (list.Count >= MaxFrames)
                {
                    _truncated = true;
                    continue;
                }

                var value = _lanes[lane].LastValue;
                list.Add(value);

                if (value > 0d)
                {
                    _nonZeroFrameCounts[lane]++;
                    if (value > _lanePeakValues[lane])
                        _lanePeakValues[lane] = value;
                }
            }
        }

        /// <summary>
        ///     Closes the window, disposes the recorders and writes the report. Called from the frame sampler's
        ///     Finish, which runs BEFORE ExitPlaymode - exiting reloads the domain and these statics go with it.
        /// </summary>
        public static void Finish()
        {
            // Idempotent: the second call must be a no-op, not a rewrite. `_active` alone is not enough
            // because a lane array can outlive it.
            if (!_active)
                return;

            var report = BuildReport();
            var runId = _runId;

            _active = false;
            DisposeRecorders();

            // Cleared so a later run cannot read this one's samples through the shared static array.
            for (var i = 0; i < LaneValues.Length; i++)
                LaneValues[i] = null;

            if (string.IsNullOrEmpty(runId))
                return;

            try
            {
                var directory = PlayTestReportWriter.RunDirectory(runId);
                if (string.IsNullOrEmpty(directory))
                    return;

                Directory.CreateDirectory(directory);
                File.WriteAllText(
                    Path.Combine(directory, "markers.txt"),
                    report,
                    new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayTestMarkerSampler] could not write markers.txt: " + exception.Message);
            }
        }

        // ---------------------------------------------------------------- recorders

        /// <summary>
        ///     Creates one recorder for a marker and metric, trying the marker-name-as-category form first.
        ///     A name that resolves to nothing returns false; it is reported as unavailable, never omitted, so
        ///     a typo cannot read as a real zero.
        /// </summary>
        private static bool TryCreateRecorder(string markerName, Metric metric, out ProfilerRecorder recorder)
        {
            recorder = default;

            // NO counter name is passed, because the API has no parameter for one. The recorder yields exactly
            // ONE time per marker: Total. An earlier version also recorded a "Self" lane, but since statName is
            // the only selector, both lanes resolved the same counter and printed byte-identical columns - which
            // is precisely how the bogus Calls column presented itself. Recording one metric is honest about
            // what the API provides.
            try
            {
                var candidate = ProfilerRecorder.StartNew(ProfilerCategory.Internal, markerName);

                if (candidate.Valid)
                {
                    recorder = candidate;
                    return true;
                }

                candidate.Dispose();
            }
            catch (Exception)
            {
                // An unknown marker name must never break a run.
            }

            return false;
        }

        private static void DisposeRecorders()
        {
            if (_lanes == null)
                return;

            for (var lane = 0; lane < _lanes.Length; lane++)
            {
                if (!_laneValid[lane])
                    continue;

                try
                {
                    _lanes[lane].Dispose();
                }
                catch (Exception)
                {
                    // Disposal during play-mode teardown can throw; nothing useful to do about it.
                }

                _laneValid[lane] = false;
            }

            _lanes = null;
        }

        private static void Reset()
        {
            DisposeRecorders();
            _lanes = null;
            _laneValid = null;
            _frames = 0;
            _truncated = false;
            _lanesResolved = 0;
            _resolvedNames = null;
            _nonZeroFrameCounts = null;
            _lanePeakValues = null;

            for (var i = 0; i < LaneValues.Length; i++)
                LaneValues[i] = null;
        }

        // ---------------------------------------------------------------- report

        /// <summary>
        ///     Hands a snapshot to the renderer. Rendering lives in PlayTestMarkerRender so this class stays a
        ///     sampler; the snapshot is plain data, so nothing downstream can mutate or dispose a recorder.
        /// </summary>
        private static string BuildReport()
        {
            var labels = new string[Specs.Length];
            var controls = new bool[Specs.Length];
            for (var s = 0; s < Specs.Length; s++)
            {
                labels[s] = Specs[s].Label;
                controls[s] = Specs[s].IsControl;
            }

            var snapshot = new PlayTestMarkerSnapshot(
                _runId,
                _frames,
                _lanesResolved,
                Specs.Length * Metrics.Length,
                _truncated,
                _laneValid,
                LaneValues,
                labels,
                _resolvedNames,
                controls,
                _nonZeroFrameCounts,
                _lanePeakValues);

            return PlayTestMarkerRender.Build(snapshot);
        }
    }
}
#endif
