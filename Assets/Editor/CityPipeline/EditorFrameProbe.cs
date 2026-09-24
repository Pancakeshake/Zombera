#if UNITY_EDITOR
// EditorFrameProbe.cs
// Measures EDITOR FRAME TIME and the render counters, which is the only way to answer "why is the Scene
// View laggy" with numbers instead of a guess.
//
// WHY THIS IS NOT AN EditorJobQueue JOB. A job blocks the main thread, so no editor frame completes while
// it runs - which is exactly why the render-budget probe reports 0 for every counter: it enables the
// profiler and reads the counters inside the same synchronous job. There is no frame in between to
// measure. This probe therefore runs ASYNCHRONOUSLY on EditorApplication.update, forcing a Scene View
// repaint every tick so the delta between ticks IS the Scene View frame cost, and writes its result to
// artifacts/probes/scene-view-frames.txt for the agent to read with local file tools.
//
// THE A/B IS THE POINT. A single number cannot say WHICH subsystem makes the view slow. SetSubsystemEnabled
// turns one root off at a time (enviro / terrains / water / city / roads / cars) so the same measurement can
// be repeated with one suspect removed and the recovery attributed.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Async editor frame-time sampler with per-subsystem A/B toggles.</summary>
    public static class EditorFrameProbe
    {
        private const string ArtifactRelativeDir = "artifacts/probes";
        private const string ArtifactFileName = "scene-view-frames.txt";

        /// <summary>Frames discarded before sampling: the first ticks after arming include view warm-up.</summary>
        private const int WarmupFrames = 5;

        private const int MinSeconds = 3;
        private const int MaxSeconds = 60;

        /// <summary>Scene roots, relative to the CityPrefabRoadNetworkBuilder, that can be A/B'd.</summary>
        private static readonly Dictionary<string, string[]> Subsystems = new(StringComparer.OrdinalIgnoreCase)
        {
            ["enviro"] = new[] { "WorldBuilderStack/EnviroRoot/Enviro 3" },
            ["terrains"] = new[] { "WorldBuilderStack/WorldTerrainGrid" },
            ["water"] = new[]
            {
                "WorldBuilderStack/Ocean", "WorldBuilderStack/Lakes", "WorldBuilderStack/Rivers"
            },
            ["city"] = new[] { "CityNamedAreas" },
            ["roads"] = new[] { "ProceduralRoadNetwork" },
            ["cars"] = new[] { "ProceduralRoadNetwork/ParkedCars" }
        };

        private static readonly string[] RenderCounters =
        {
            "Draw Calls Count",
            "Batches Count",
            "SetPass Calls Count",
            "Triangles Count",
            "Vertices Count"
        };

        private static bool _armed;
        private static bool _forceRepaint = true;
        private static string _label;
        private static double _endAt;
        private static double _lastTick;
        private static int _ticks;
        private static List<double> _deltas;
        private static bool _profilerWasEnabled;
        private static List<ProfilerRecorder> _recorders;

        /// <summary>Last and worst value seen per counter across the sample window.</summary>
        private static long[] _recorderLast;
        private static long[] _recorderMax;

        /// <summary>
        ///     Subsystem states captured when the sample STARTS. It must not be read at the end: toggling a
        ///     root during or just after a sample made the previous sample's report describe the NEXT sample's
        ///     configuration, which silently mis-attributes a measurement.
        /// </summary>
        private static string _subsystemsAtArm;

        /// <summary>Absolute path of the sampler's report.</summary>
        public static string ReportPath => Path.Combine(ProjectRoot, ArtifactRelativeDir, ArtifactFileName);

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        // ---------------------------------------------------------------- entry points

        /// <summary>
        ///     Arms the sampler for <paramref name="seconds"/> and returns immediately. Read the result from
        ///     <see cref="ReportPath"/>; nothing is returned through the MCP call.
        /// </summary>
        public static string Sample(string label, int seconds)
        {
            if (_armed)
                return "REFUSED: a sample is already running (" + _label + ")";

            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "REFUSED: exit play mode first - play-mode frame time is a different measurement";

            if (EditorJobQueue.IsRunning)
                return "REFUSED: editor job '" + EditorJobQueue.RunningJobName + "' is running and would dominate the frame";

            var clamped = Mathf.Clamp(seconds, MinSeconds, MaxSeconds);
            _label = string.IsNullOrEmpty(label) ? "sample" : label;
            _deltas = new List<double>(clamped * 200);
            _ticks = 0;
            _lastTick = EditorApplication.timeSinceStartup;
            _endAt = _lastTick + clamped;
            // The profiler IS enabled for the duration of the sample and its previous state restored at the
            // end. The earlier note here said enabling it "bought nothing" because the counters stayed 0 -
            // but that was a DIFFERENT probe (`render-budget`), which created the recorders and read them
            // inside one synchronous editor job, so not a single frame elapsed in between. This sampler runs
            // across real frames on EditorApplication.update, which is the whole point: the recorders must
            // exist BEFORE the frames happen, and be read AFTER them.
            _profilerWasEnabled = UnityEngine.Profiling.Profiler.enabled;
            UnityEngine.Profiling.Profiler.enabled = true;
            _recorders = new List<ProfilerRecorder>(RenderCounters.Length);
            _recorderLast = new long[RenderCounters.Length];
            _recorderMax = new long[RenderCounters.Length];
            for (var i = 0; i < RenderCounters.Length; i++)
                _recorders.Add(ProfilerRecorder.StartNew(ProfilerCategory.Render, RenderCounters[i]));

            _armed = true;
            _subsystemsAtArm = SubsystemStates();
            EditorApplication.update += Tick;
            return "SAMPLING '" + _label + "' for " + clamped + "s (Scene View repaint forced; profiler ON for the " +
                   "sample, was " + (_profilerWasEnabled ? "ON" : "off") + "). Read " + ReportPath;
        }

        /// <summary>Disarms the sampler early. The partial sample is still written.</summary>
        public static string Stop()
        {
            if (!_armed)
                return "not sampling";

            Finish("stopped early");
            return "stopped; report: " + ReportPath;
        }

        /// <summary>
        ///     Whether the sampler forces a Scene View repaint every tick. ON is the default and measures
        ///     what a repaint costs; OFF measures the editor's IDLE frame, which separates "the editor is
        ///     busy regardless of the world" from "rendering on demand is what costs".
        /// </summary>
        public static string SetForceRepaint(bool on)
        {
            _forceRepaint = on;
            return "forceRepaint=" + (on ? "ON" : "OFF") +
                   (on ? " (measures repaint cost)" : " (measures idle editor frame)");
        }

        /// <summary>
        ///     Turns one subsystem root on or off for the next sample, and reports the resulting state.
        ///     Restore with the same call and <c>enabled: true</c>.
        /// </summary>
        public static string SetSubsystemEnabled(string what, bool enabled)
        {
            if (!Subsystems.TryGetValue(what ?? string.Empty, out var paths))
                return "unknown subsystem '" + what + "'. Known: " + string.Join(", ", Subsystems.Keys);

            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
                return "no CityPrefabRoadNetworkBuilder in the open scene(s)";

            var report = new StringBuilder();
            for (var i = 0; i < paths.Length; i++)
            {
                var target = ResolveSubsystem(builder, paths[i]);
                if (target == null)
                {
                    report.Append(paths[i]).Append("=MISSING ");
                    continue;
                }

                target.gameObject.SetActive(enabled);
                report.Append(paths[i]).Append('=').Append(enabled ? "on" : "off")
                    .Append("(resolved:").Append(target.name).Append(") ");
            }

            return "subsystem " + what + ": " + report;
        }

        /// <summary>Current on/off state of every A/B-able subsystem.</summary>
        public static string SubsystemStates()
        {
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
                return "no CityPrefabRoadNetworkBuilder in the open scene(s)";

            var report = new StringBuilder();
            foreach (var entry in Subsystems)
            {
                report.Append(entry.Key).Append('=');
                var anyOff = false;
                var anyPresent = false;
                for (var i = 0; i < entry.Value.Length; i++)
                {
                    var target = ResolveSubsystem(builder, entry.Value[i]);
                    if (target == null)
                        continue;

                    anyPresent = true;
                    if (!target.gameObject.activeSelf)
                        anyOff = true;
                }

                // A MISSING root must not read as "on": for a whole build that reports every subsystem
                // present and enabled while the scene is in fact empty, which is exactly how an empty world
                // was briefly mistaken for a fast one.
                report.Append(!anyPresent ? "MISSING" : anyOff ? "PART-OFF" : "on").Append(' ');
            }

            return report.ToString();
        }

        // ---------------------------------------------------------------- the sampler

        private static void Tick()
        {
            if (!_armed)
                return;

            var now = EditorApplication.timeSinceStartup;
            var delta = now - _lastTick;
            _lastTick = now;
            _ticks++;

            // Force the cost being measured to actually happen this frame, otherwise an idle editor reports
            // sub-millisecond ticks that say nothing about the Scene View. Turning this OFF is what measures
            // the editor's idle frame instead.
            if (_forceRepaint)
                SceneView.RepaintAll();

            if (_ticks > WarmupFrames && delta > 0d)
                _deltas.Add(delta * 1000d);

            // Sample the render counters every tick. The recorder must be alive while frames happen and be
            // read after them; keeping the worst frame as well as the last one avoids reporting a single
            // unrepresentative frame.
            if (_recorders != null)
            {
                for (var i = 0; i < _recorders.Count; i++)
                {
                    if (!_recorders[i].Valid)
                        continue;

                    var value = _recorders[i].LastValue;
                    _recorderLast[i] = value;
                    if (value > _recorderMax[i])
                        _recorderMax[i] = value;
                }
            }

            if (now >= _endAt)
                Finish("complete");
        }

        private static void Finish(string outcome)
        {
            EditorApplication.update -= Tick;
            _armed = false;

            var counters = new StringBuilder();
            try
            {
                for (var i = 0; i < _recorders.Count; i++)
                {
                    var recorder = _recorders[i];
                    counters.Append(RenderCounters[i]).Append('=')
                        .Append(recorder.Valid
                            ? "last " + _recorderLast[i].ToString(CultureInfo.InvariantCulture) +
                              " peak " + _recorderMax[i].ToString(CultureInfo.InvariantCulture)
                            : "unavailable")
                        .Append("  ");
                }

                if (_recorders.Count == 0 || !AnyRecorderValid())
                {
                    counters.Append(
                        "(no render counter produced a value - the editor's Scene View rendering does not " +
                        "emit player-loop render stats; run this in Play Mode instead)");
                }
            }
            catch (Exception exception)
            {
                counters.Append("(counter read failed: ").Append(exception.GetType().Name).Append(") ");
            }
            finally
            {
                if (_recorders != null)
                    for (var i = 0; i < _recorders.Count; i++)
                        _recorders[i].Dispose();
                _recorders = null;
                UnityEngine.Profiling.Profiler.enabled = _profilerWasEnabled;
            }

            try
            {
                WriteReport(outcome, counters.ToString());
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[EditorFrameProbe] could not write report: " + exception.Message);
            }
        }

        private static void WriteReport(string outcome, string counters)
        {
            var deltas = _deltas ?? new List<double>();
            deltas.Sort();
            var builder = new StringBuilder();
            builder.AppendLine("=== sample label=" + _label + " outcome=" + outcome +
                               " frames=" + deltas.Count + " skippedWarmup=" + WarmupFrames + " ===");
            if (deltas.Count == 0)
            {
                builder.AppendLine("frameMs: no samples (editor never ticked)");
            }
            else
            {
                builder.AppendLine("frameMs mean=" + Mean(deltas).ToString("F2", CultureInfo.InvariantCulture) +
                                   " median=" + Percentile(deltas, 0.50).ToString("F2", CultureInfo.InvariantCulture) +
                                   " p95=" + Percentile(deltas, 0.95).ToString("F2", CultureInfo.InvariantCulture) +
                                   " max=" + deltas[deltas.Count - 1].ToString("F2", CultureInfo.InvariantCulture));
                builder.AppendLine("fps median=" + (1000d / Math.Max(0.01d, Percentile(deltas, 0.50)))
                    .ToString("F1", CultureInfo.InvariantCulture));
            }

            builder.AppendLine("counters " + counters);
            builder.AppendLine("subsystemsAtArm " + (_subsystemsAtArm ?? SubsystemStates()));
            builder.AppendLine("windows " + WindowState());
            builder.AppendLine();

            var path = ReportPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ProjectRoot);
            File.AppendAllText(path, builder.ToString(), new UTF8Encoding(false));
            Debug.Log("[EditorFrameProbe] wrote " + path);
        }

        /// <summary>True when at least one render counter produced a real value.</summary>
        private static bool AnyRecorderValid()
        {
            if (_recorderMax == null)
                return false;

            for (var i = 0; i < _recorderMax.Length; i++)
            {
                if (_recorderMax[i] > 0)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Resolves a subsystem path robustly: relative to the builder, then from the ROOT it lives in, then
        ///     by a bounded name search.
        /// </summary>
        /// <remarks>
        ///     A relative-only <c>Find</c> silently reports MISSING whenever <c>FindFirstObjectByType</c>
        ///     happens to return a DIFFERENT builder than the one owning the content - which is exactly how a
        ///     fully populated world (199,293 renderers) was mistaken for an empty one and briefly reported as a
        ///     38x speed-up.
        /// </remarks>
        private static Transform ResolveSubsystem(CityPrefabRoadNetworkBuilder builder, string path)
        {
            var direct = builder.transform.Find(path);
            if (direct != null)
                return direct;

            var root = builder.transform.root;
            if (root != null)
            {
                var fromRoot = root.Find(path);
                if (fromRoot != null)
                    return fromRoot;
            }

            var leaf = path.Substring(path.LastIndexOf('/') + 1);
            var all = Resources.FindObjectsOfTypeAll<Transform>();
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].name, leaf, StringComparison.Ordinal))
                    return all[i];
            }

            return null;
        }

        /// <summary>
        ///     Which editor windows are open. Recorded with every sample because window configuration changes
        ///     what a frame costs - the Profiler window captures continuously and the Game View renders
        ///     alongside the Scene View - so two samples taken in different configurations are not comparable,
        ///     and without this line there is no way to tell afterwards that they were not.
        /// </summary>
        private static string WindowState()
        {
            var windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
            var sceneViews = 0;
            var gameViews = 0;
            var profilerWindows = 0;
            for (var i = 0; i < windows.Length; i++)
            {
                var typeName = windows[i].GetType().Name;
                if (typeName == "SceneView")
                    sceneViews++;
                else if (typeName == "GameView")
                    gameViews++;
                else if (typeName == "ProfilerWindow")
                    profilerWindows++;
            }

            return "sceneViews=" + sceneViews + " gameViews=" + gameViews +
                   " profilerWindows=" + profilerWindows +
                   " profilerEnabled=" + UnityEngine.Profiling.Profiler.enabled;
        }

        private static double Mean(List<double> sorted)
        {
            double total = 0d;
            for (var i = 0; i < sorted.Count; i++)
                total += sorted[i];
            return total / sorted.Count;
        }

        private static double Percentile(List<double> sorted, double fraction)
        {
            if (sorted.Count == 0)
                return 0d;

            var index = Mathf.Clamp((int)Math.Round(fraction * (sorted.Count - 1)), 0, sorted.Count - 1);
            return sorted[index];
        }

        // ---------------------------------------------------------------- menu

        [MenuItem("Tools/World/Probes \u2014 Sample Editor Frame Time (15s)", priority = 90)]
        private static void MenuSample()
        {
            var status = Sample("menu-15s", 15);
            if (status.StartsWith("REFUSED", StringComparison.Ordinal))
                Debug.LogError("[EditorFrameProbe] " + status);
            else
                Debug.Log("[EditorFrameProbe] " + status);
        }
    }
}
#endif
