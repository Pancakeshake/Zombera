#if UNITY_EDITOR
// PlayTestFrameSampler.cs
// Frame and profiler sampling for one play-test run, in two PHASES that must not be confused with each other.
//
// PHASE 1 - LOAD (play-mode entry until the world is joined). Frame deltas ONLY, with the profiler left
// alone. The profiler's own data collection costs main-thread time, and load duration is this loop's primary
// metric; turning the profiler on during the phase we are trying to shorten would move the number we are
// measuring. What this phase is for is the SHAPE of the load: how many frames stalled past 50 ms and 100 ms,
// and in which second. A stage that spends 7 s as one frozen frame and one that spends 7 s as 420 smooth
// frames are the same number in the stage table and completely different problems.
//
// PHASE 2 - SETTLE (the N seconds after joining). Counters plus deltas. This is the only place the profiler
// is enabled, and it is enabled BEFORE the frames it measures - the render-budget probe in this repo reported
// zero for every counter precisely because it created its recorders and read them inside one synchronous job,
// so no frame ever elapsed in between.
//
// WHY `deltaMs` IS NOT THE HEADLINE NUMBER. Boot.unity runs with enforceStartupFramePacing, a 60 fps target
// and vsync disabled, so the frame delta may sit at a ~16.7 ms floor no matter how much headroom exists.
// `mainThreadMs` from the profiler is the uncapped answer; the delta is kept as the cross-check that tells you
// whether the cap was active.
//
// DELIBERATELY NOT REUSING EditorFrameProbe. That class refuses to run in play mode and forces
// SceneView.RepaintAll() every tick, which would inject the Scene View's cost into a game-frame measurement.
// Only its counter names and its per-counter "unavailable" honesty are carried over here.

using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.Core;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Two-phase frame + profiler sampler for the play-test loop. Editor-only, no play-mode entry of its own.</summary>
    internal static class PlayTestFrameSampler
    {
        private const double BucketSeconds = 1d;
        private const int MaxFramesPerPhase = 6000;
        private const int MaxBuckets = 600;
        private const double StallMs = 50d;
        private const double BigStallMs = 100d;

        /// <summary>
        ///     Frames discarded at the top of the settle window. The one-shot census and confound capture run
        ///     between joining and the window opening, and their cost lands on the first frame or two after it.
        ///     Without this the window's reported `maxMs` would be the harness measuring itself.
        /// </summary>
        private const int SettleWarmupFrames = 3;

        private static List<double> _loadDeltas;
        private static List<double>[] _loadBuckets;
        private static double _loadStart;
        private static bool _loadTruncated;

        private static List<double> _settleDeltas;
        private static List<double>[] _settleBuckets;
        private static double _settleStart;
        private static double _settleEnd;
        private static bool _settleTruncated;
        private static bool _settleActive;
        private static bool _settleExpired;
        private static int _settleWarmup;

        private static List<ProfilerRecorder> _recorders;
        private static List<double>[] _counterValues;
        private static bool[] _counterAvailable;

        private static double _lastTick;
        private static bool _profilerWasEnabled;
        private static bool _uncapped;
        private static int _savedTargetFrameRate;
        private static long _totalAllocatedAtStartBytes;

        /// <summary>True once the settle window's end time has passed.</summary>
        public static bool SettleExpired => _settleExpired;

        // ---------------------------------------------------------------- lifecycle

        /// <summary>Starts the load phase. Called once, when play mode is entered.</summary>
        public static void BeginClock()
        {
            _loadDeltas = new List<double>(1024);
            _loadBuckets = AllocateBuckets();
            _loadTruncated = false;
            _loadStart = EditorApplication.timeSinceStartup;
            _lastTick = _loadStart;
            _settleActive = false;
            _settleExpired = false;
            _settleDeltas = null;
            _settleBuckets = null;
            _totalAllocatedAtStartBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
        }

        /// <summary>
        ///     Opens the settle window: enables the profiler, creates the recorders, and optionally lifts the
        ///     frame-rate cap for the duration so the window measures cost instead of the cap.
        /// </summary>
        public static void StartSettle(int seconds, bool unCapFrameRate)
        {
            var clamped = Mathf.Clamp(seconds, 1, 120);
            _settleDeltas = new List<double>(clamped * 200);
            _settleBuckets = AllocateBuckets();
            _settleTruncated = false;
            _settleStart = EditorApplication.timeSinceStartup;
            _settleEnd = _settleStart + clamped;
            _settleExpired = false;
            _settleActive = true;
            _settleWarmup = SettleWarmupFrames;

            _profilerWasEnabled = UnityEngine.Profiling.Profiler.enabled;
            UnityEngine.Profiling.Profiler.enabled = true;

            _uncapped = unCapFrameRate;
            _savedTargetFrameRate = Application.targetFrameRate;
            if (unCapFrameRate) Application.targetFrameRate = -1;

            CreateRecorders();

            // Opens the per-marker sampling window. Deliberately AFTER Profiler.enabled = true above: a
            // ProfilerRecorder created while the profiler is off comes back invalid, so ordering matters.
            PlayTestMarkerSampler.Begin();
        }

        /// <summary>Records one editor frame. Safe to call when no phase is running.</summary>
        public static void Tick()
        {
            var now = EditorApplication.timeSinceStartup;
            var deltaMs = (now - _lastTick) * 1000d;
            _lastTick = now;

            if (deltaMs < 0d || deltaMs > 10000d)
                deltaMs = 0d;

            if (_settleActive)
            {
                if (now >= _settleEnd)
                {
                    _settleExpired = true;
                    return;
                }

                if (_settleWarmup > 0)
                {
                    _settleWarmup--;
                    return;
                }

                Add(_settleDeltas, _settleBuckets, _settleStart, deltaMs, ref _settleTruncated);
                RecordCounters();
                PlayTestMarkerSampler.Sample();
                return;
            }

            if (_loadDeltas != null)
                Add(_loadDeltas, _loadBuckets, _loadStart, deltaMs, ref _loadTruncated);
        }

        /// <summary>Closes the settle window and restores everything it changed. Idempotent.</summary>
        public static void Finish()
        {
            if (!_settleActive && _recorders == null)
                return;

            _settleActive = false;

            DisposeRecorders();

            // Writes markers.txt and disposes the marker recorders. Must run BEFORE the profiler is switched
            // back off below, and before ExitPlaymode - exiting reloads the domain and these statics go with it.
            PlayTestMarkerSampler.Finish();

            if (_uncapped)
            {
                Application.targetFrameRate = _savedTargetFrameRate;
                _uncapped = false;
            }

            try
            {
                UnityEngine.Profiling.Profiler.enabled = _profilerWasEnabled;
            }
            catch (Exception)
            {
                // Profiler.enabled can throw if the editor is tearing down play mode; nothing to do about it.
            }
        }

        // ---------------------------------------------------------------- sampling

        private static List<double>[] AllocateBuckets()
        {
            var buckets = new List<double>[MaxBuckets];
            for (var i = 0; i < buckets.Length; i++)
                buckets[i] = new List<double>(64);
            return buckets;
        }

        private static void Add(
            List<double> deltas,
            List<double>[] buckets,
            double phaseStart,
            double deltaMs,
            ref bool truncated)
        {
            if (deltas == null)
                return;

            if (deltas.Count < MaxFramesPerPhase)
                deltas.Add(deltaMs);
            else
                truncated = true;

            var elapsed = EditorApplication.timeSinceStartup - phaseStart;
            var index = Mathf.Clamp((int)(elapsed / BucketSeconds), 0, buckets.Length - 1);
            buckets[index].Add(deltaMs);
        }

        private static void CreateRecorders()
        {
            _recorders = new List<ProfilerRecorder>(PlayTestCounters.Count);
            _counterValues = new List<double>[PlayTestCounters.Count];
            _counterAvailable = new bool[PlayTestCounters.Count];

            for (var i = 0; i < PlayTestCounters.Count; i++)
            {
                _counterValues[i] = new List<double>(1024);
                var spec = PlayTestCounters.All[i];
                try
                {
                    _recorders.Add(ProfilerRecorder.StartNew(spec.Category, spec.Name));
                }
                catch (Exception)
                {
                    // An unknown counter name must never break a run; it reports as unavailable instead.
                    _recorders.Add(default);
                }
            }
        }

        private static void RecordCounters()
        {
            if (_recorders == null)
                return;

            for (var i = 0; i < _recorders.Count; i++)
            {
                var recorder = _recorders[i];
                if (!recorder.Valid)
                    continue;

                _counterAvailable[i] = true;
                var values = _counterValues[i];
                if (values.Count < MaxFramesPerPhase)
                    values.Add(recorder.LastValue / PlayTestCounters.All[i].UnitDivisor);
            }
        }

        private static void DisposeRecorders()
        {
            if (_recorders == null)
                return;

            for (var i = 0; i < _recorders.Count; i++)
            {
                if (_recorders[i].Valid)
                    _recorders[i].Dispose();
            }

            _recorders = null;
        }

        // ---------------------------------------------------------------- results

        /// <summary>Builds the load-phase block. Safe to call once, at the end of the run.</summary>
        public static PlayTestFramePhase BuildLoadPhase() =>
            BuildPhase("load", _loadDeltas, _loadBuckets, _loadTruncated);

        /// <summary>Builds the settle-phase block. Safe to call once, at the end of the run.</summary>
        public static PlayTestFramePhase BuildSettlePhase() =>
            BuildPhase("settle", _settleDeltas, _settleBuckets, _settleTruncated);

        private static PlayTestFramePhase BuildPhase(
            string name,
            List<double> deltas,
            List<double>[] buckets,
            bool truncated)
        {
            var phase = new PlayTestFramePhase
            {
                phase = name,
                buckets = new List<string>(),
                truncated = truncated
            };

            deltas ??= new List<double>();
            phase.frames = deltas.Count;
            if (deltas.Count == 0)
                return phase;

            var total = 0d;
            var over50 = 0;
            var over100 = 0;
            for (var i = 0; i < deltas.Count; i++)
            {
                total += deltas[i];
                if (deltas[i] > StallMs) over50++;
                if (deltas[i] > BigStallMs) over100++;
            }

            var sorted = new List<double>(deltas);
            sorted.Sort();

            phase.totalMs = total;
            phase.medianMs = Percentile(sorted, 0.50);
            phase.p95Ms = Percentile(sorted, 0.95);
            phase.maxMs = sorted[sorted.Count - 1];
            phase.framesOver50ms = over50;
            phase.framesOver100ms = over100;
            phase.fpsMedian = 1000d / Math.Max(0.01d, phase.medianMs);
            AppendBuckets(phase, buckets);
            return phase;
        }

        private static void AppendBuckets(PlayTestFramePhase phase, List<double>[] buckets)
        {
            if (buckets == null)
                return;

            for (var i = 0; i < buckets.Length; i++)
            {
                var bucket = buckets[i];
                if (bucket.Count == 0)
                    continue;

                var sorted = new List<double>(bucket);
                sorted.Sort();
                phase.buckets.Add(
                    "t=" + i.ToString(CultureInfo.InvariantCulture) + "-" +
                    (i + 1).ToString(CultureInfo.InvariantCulture) + "s frames=" + bucket.Count +
                    " medianMs=" + Percentile(sorted, 0.50).ToString("F1", CultureInfo.InvariantCulture) +
                    " p95Ms=" + Percentile(sorted, 0.95).ToString("F1", CultureInfo.InvariantCulture) +
                    " maxMs=" + sorted[sorted.Count - 1].ToString("F0", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Window statistics per counter. Unavailable names stay in the list and say so.</summary>
        public static List<PlayTestCounterBlock> BuildCounterBlocks()
        {
            var blocks = new List<PlayTestCounterBlock>(PlayTestCounters.Count);

            for (var i = 0; i < PlayTestCounters.Count; i++)
            {
                var spec = PlayTestCounters.All[i];
                var block = new PlayTestCounterBlock
                {
                    key = spec.Key,
                    unit = spec.Unit,
                    available = _counterAvailable != null && _counterAvailable[i]
                };

                var values = _counterValues?[i];
                if (values is { Count: > 0 })
                {
                    var sorted = new List<double>(values);
                    sorted.Sort();
                    var sum = 0d;
                    for (var v = 0; v < sorted.Count; v++)
                        sum += sorted[v];

                    block.last = values[values.Count - 1];
                    block.mean = sum / sorted.Count;
                    block.p50 = Percentile(sorted, 0.50);
                    block.p95 = Percentile(sorted, 0.95);
                    block.max = sorted[sorted.Count - 1];
                }

                blocks.Add(block);
            }

            return blocks;
        }

        /// <summary>Memory footprint now, plus the growth since the load started.</summary>
        public static PlayTestMemoryBlock CaptureMemory()
        {
            var allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            return new PlayTestMemoryBlock
            {
                monoUsedMB = ToMegabytes(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()),
                totalAllocatedMB = ToMegabytes(allocated),
                totalReservedMB = ToMegabytes(UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()),
                gcAllocAtStartMB = ToMegabytes(_totalAllocatedAtStartBytes)
            };
        }

        private static double ToMegabytes(long bytes) => bytes / (1024d * 1024d);

        // ---------------------------------------------------------------- census and confounds

        /// <summary>
        ///     One-shot object census. Run ONCE at join - these are whole-scene finds and must never appear in a
        ///     per-frame path (AGENTS.md section 4). Its cost lands before the settle window opens.
        /// </summary>
        public static PlayTestCensusBlock CaptureCensus()
        {
            var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var visible = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].isVisible)
                    visible++;
            }

            var cameras = UnityEngine.Object.FindObjectsByType<Camera>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var enabledCameras = 0;
            for (var i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != null && cameras[i].enabled && cameras[i].gameObject.activeInHierarchy)
                    enabledCameras++;
            }

            WriteTypeHistogram();

            return new PlayTestCensusBlock
            {
                renderers = renderers.Length,
                visibleRenderers = visible,
                terrains = Count<Terrain>(),
                lodGroups = Count<LODGroup>(),
                navMeshAgents = Count<NavMeshAgent>(),
                cameras = cameras.Length,
                enabledCameras = enabledCameras,
                canvases = Count<Canvas>(),
                colliders = Count<Collider>(),
                rigidbodies = Count<Rigidbody>(),
                audioSources = Count<AudioSource>(),
                particleSystems = Count<ParticleSystem>(),
                lights = Count<Light>(),
                gameState = DescribeGameState()
            };
        }

        private static int Count<T>() where T : UnityEngine.Object =>
            UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;

        /// <summary>
        ///     Writes a component-type histogram of the joined world to artifacts/diag/scene-type-census.txt.
        /// </summary>
        /// <remarks>
        ///     WHY IT RIDES ON THE CENSUS. The world's blocking load is Unity scene integration, which runs every
        ///     component's Awake/OnEnable with no frame in between - no timer can see inside it. What CAN be
        ///     measured is what the scene is made of: a load that got ~10x worse per object usually means one
        ///     component type exploded in count and does real work in Awake. Doing it here costs nothing extra,
        ///     because the census already runs once at join and is already documented as never being per-frame.
        /// </remarks>
        private static void WriteTypeHistogram()
        {
            try
            {
                var report = new System.Text.StringBuilder(8192);

                var behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);

                report.AppendLine("MonoBehaviours total=" + behaviours.Length);

                var counts = new System.Collections.Generic.Dictionary<string, int>(512);
                var disabledCounts = new System.Collections.Generic.Dictionary<string, int>(512);

                for (var i = 0; i < behaviours.Length; i++)
                {
                    var behaviour = behaviours[i];
                    if (behaviour == null) continue;

                    var typeName = behaviour.GetType().Name;
                    counts.TryGetValue(typeName, out var count);
                    counts[typeName] = count + 1;

                    if (behaviour.enabled) continue;
                    disabledCounts.TryGetValue(typeName, out var off);
                    disabledCounts[typeName] = off + 1;
                }

                var ordered = new System.Collections.Generic.List<
                    System.Collections.Generic.KeyValuePair<string, int>>(counts);
                ordered.Sort((left, right) => right.Value.CompareTo(left.Value));

                report.AppendLine("distinct types=" + ordered.Count);
                report.AppendLine();
                report.AppendLine("=== top 30 types by count ===");

                var limit = Mathf.Min(30, ordered.Count);
                for (var i = 0; i < limit; i++)
                {
                    var pair = ordered[i];
                    disabledCounts.TryGetValue(pair.Key, out var off);
                    report.Append("  ").Append(pair.Value.ToString().PadLeft(8)).Append("  ").Append(pair.Key);
                    if (off > 0) report.Append("   (disabled=").Append(off).Append(')');
                    report.AppendLine();
                }

                AppendInteriorPropsMass(report);
                WriteDiagFile(report.ToString());
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[PlayTestFrameSampler] type histogram failed: " + exception.Message);
            }
        }

        /// <summary>
        ///     Quantifies the interior-prop mass directly, because that is the hypothesis being tested: if most
        ///     of the scene's renderers hang under an 'InteriorProps' root, deferring them is the whole fix.
        /// </summary>
        private static void AppendInteriorPropsMass(System.Text.StringBuilder report)
        {
            var transforms = UnityEngine.Object.FindObjectsByType<Transform>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            var propRoots = 0;
            var propRenderers = 0;
            var propColliders = 0;
            var otherRenderers = 0;

            for (var i = 0; i < transforms.Length; i++)
            {
                var transform = transforms[i];
                if (transform == null) continue;

                var isPropRoot = transform.name.IndexOf("InteriorProps", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isPropRoot)
                {
                    var rendererHere = transform.GetComponent<Renderer>();
                    if (rendererHere != null) otherRenderers++;
                    continue;
                }

                propRoots++;
                propRenderers += transform.GetComponentsInChildren<Renderer>(true).Length;
                propColliders += transform.GetComponentsInChildren<Collider>(true).Length;
            }

            report.AppendLine();
            report.AppendLine("=== interior props ===");
            report.AppendLine("propRoots named 'InteriorProps'=" + propRoots);
            report.AppendLine("renderers under them=" + propRenderers);
            report.AppendLine("colliders under them=" + propColliders);
            report.AppendLine("renderers elsewhere=" + otherRenderers);
        }

        private static void WriteDiagFile(string text)
        {
            var root = System.IO.Directory.GetParent(Application.dataPath);
            var basePath = root != null ? root.FullName : Application.dataPath;
            var path = System.IO.Path.Combine(basePath, "artifacts", "diag", "scene-type-census.txt");
            var directory = System.IO.Path.GetDirectoryName(path);

            if (directory != null)
                System.IO.Directory.CreateDirectory(directory);

            System.IO.File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
        }

        private static string DescribeGameState()
        {
            var manager = GameManager.Instance;
            return manager == null ? "null" : manager.CurrentState.ToString();
        }

        /// <summary>
        ///     Everything that has to match between two runs before their numbers may be compared. The
        ///     EditorFrameProbe notes in this repo record the same content measuring 33.8 ms, 133 ms and
        ///     222.9 ms in one session; without these fields there is no way to tell afterwards which
        ///     differences were content and which were configuration.
        /// </summary>
        public static PlayTestConfoundBlock CaptureConfounds(bool frameRateUncapped)
        {
            var scenes = new List<string>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                scenes.Add(scene.name + (scene.isDirty ? "(dirty)" : string.Empty));
            }

            var windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
            var sceneViews = 0;
            var gameViews = 0;
            var profilerWindows = 0;
            var inspectorWindows = 0;
            for (var i = 0; i < windows.Length; i++)
            {
                var typeName = windows[i].GetType().Name;
                if (typeName == "SceneView") sceneViews++;
                else if (typeName == "GameView") gameViews++;
                else if (typeName == "ProfilerWindow") profilerWindows++;
                else if (typeName == "InspectorWindow") inspectorWindows++;
            }

            var level = QualitySettings.GetQualityLevel();
            var names = QualitySettings.names;

            return new PlayTestConfoundBlock
            {
                openScenes = scenes,
                sceneCount = scenes.Count,
                sceneViews = sceneViews,
                gameViews = gameViews,
                profilerWindows = profilerWindows,
                inspectorWindows = inspectorWindows,
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                targetFrameRate = Application.targetFrameRate,
                vSyncCount = QualitySettings.vSyncCount,
                qualityLevel = level,
                qualityName = names != null && level >= 0 && level < names.Length ? names[level] : "unknown",
                graphicsDevice = SystemInfo.graphicsDeviceName,
                processor = SystemInfo.processorType,
                fullScreenMode = Screen.fullScreenMode.ToString(),
                frameRateUncapped = frameRateUncapped
            };
        }

        private static double Percentile(List<double> sorted, double fraction)
        {
            if (sorted.Count == 0)
                return 0d;

            var index = Mathf.Clamp((int)Math.Round(fraction * (sorted.Count - 1)), 0, sorted.Count - 1);
            return sorted[index];
        }
    }
}
#endif
