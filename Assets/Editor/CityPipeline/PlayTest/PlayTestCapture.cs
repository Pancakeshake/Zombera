#if UNITY_EDITOR
// PlayTestCapture.cs
// Console capture, console-wastage folding, loading-stage parsing and the player-visible loading timeline
// for one play-test run.
//
// WHY STREAM TO DISK INSTEAD OF CACHING. Exiting play mode reloads the script domain, so anything held in a
// static list is destroyed at exactly the moment it would be written. Every line is appended and flushed as
// it arrives, which also means a run that crashes the editor still leaves the console up to the crash, and
// that is usually the most interesting console there is.
//
// WHY FOLD MESSAGES AT ALL. "Reduce console log wastage" is a goal of this loop, and a scrolling console
// cannot answer it. Counting by exact message says which single message is spamming; counting by SHAPE (the
// message up to its first digit) groups the ones that differ only by an object name or an id, which is the
// difference between "1107 identical warnings" and "140 distinct warnings that each look unique in the
// console". Both tables are reported because either one alone misleads.
//
// THE CAP IS NOT OPTIONAL. The MCP plugin's own log cache is capped at 512 MB and becomes useless when a
// stray process holds it open (AGENTS.md). A load that spams warnings per tile can produce hundreds of MB,
// so the file is capped and the cap is stated in the artifact rather than silently reached.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.UI.Menus;

namespace Zombera.Editor.PlayTest
{
    /// <summary>One loading stage as actually observed in the console.</summary>
    internal sealed class PlayTestStageRecord
    {
        public string Name;
        public double StartMs = -1d;
        public double EndMs = -1d;
        public bool Seen;
        public bool TimedOut;
        public bool Warning;
        public string Detail = string.Empty;
    }

    /// <summary>One PerfTrace scope accumulated across however many times it fired.</summary>
    internal sealed class PlayTestScopeRecord
    {
        public string Name;
        public int Count;
        public double TotalMs;
        public double MaxMs;
        public double LastMs;
    }

    internal static class PlayTestCapture
    {
        private const int MaxDistinctKeys = 5000;
        private const long MaxConsoleLogBytes = 32L * 1024L * 1024L;
        private const int MaxStackChars = 4000;

        /// <summary>Stack traces written per distinct message before they are suppressed.</summary>
        private const int MaxStacksPerMessage = 3;
        private const string StageMarker = "[GameManager] Loading stage '";

        /// <summary>Matches the line PerfTrace.Scope emits: <c>[PerfTrace] &lt;label&gt; took &lt;ms&gt; ms</c>.</summary>
        private const string PerfTraceMarker = "[PerfTrace] ";

        private const string PerfTraceVerb = " took ";
        private const string PerfTraceUnit = " ms";

        /// <summary>
        ///     The stage labels GameManager.GetLoadingStageLabel emits, in pipeline order. Pre-seeding them is
        ///     what makes a stage that never ran show as <c>seen=false</c> instead of vanishing from the report.
        /// </summary>
        private static readonly string[] ExpectedStageOrder =
        {
            "Terrain Generation",
            "Nav Mesh",
            "Buildings",
            "Players",
            "Zombies"
        };

        private static readonly Dictionary<string, PlayTestStageRecord> Stages =
            new(StringComparer.Ordinal);

        private static readonly Dictionary<string, PlayTestScopeRecord> Scopes =
            new(StringComparer.Ordinal);

        private static readonly Dictionary<string, int> ExactCounts = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> ShapeCounts = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, double> ExactFirstMs = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, double> ExactLastMs = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> ExactLevel = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> ExactText = new(StringComparer.Ordinal);

        /// <summary>Stack traces already written per message key, so repeats stop filling the artifact.</summary>
        private static readonly Dictionary<string, int> _stackWrites = new(StringComparer.Ordinal);

        /// <summary>Keys whose suppression has already been noted once.</summary>
        private static readonly HashSet<string> _suppressNoted = new(StringComparer.Ordinal);

        private static readonly List<string> Timeline = new();
        private static readonly List<string> Errors = new();

        private static StreamWriter _writer;
        private static long _bytesWritten;
        private static bool _truncated;
        private static bool _foldingOverflow;
        private static double _playStart;

        // Timeline change detection. Cached as components, never as a built string - see SampleTimeline.
        private static GameState _lastState = GameState.Booting;
        private static bool _lastVisible;
        private static int _lastProgress = -1;
        private static string _lastStatus;

        private static int _total;
        private static readonly int[] LevelCounts = new int[5];

        /// <summary>Anything capture itself failed to do; surfaced into the run report's harnessErrors.</summary>
        public static IReadOnlyList<string> HarnessErrors => Errors;

        // ---------------------------------------------------------------- lifecycle

        /// <summary>
        ///     Opens the console artifact and starts folding. Called when play mode is entered.
        /// </summary>
        /// <remarks>
        ///     This does NOT subscribe to <c>Application.logMessageReceived</c> itself. Subscription is owned by
        ///     <see cref="PlayTestRecorder"/>'s static constructor, which runs the instant the play-mode domain
        ///     reload completes - earlier than the play-mode state callback - so the first frames of the load are
        ///     captured. Two owners would double-count every message.
        /// </remarks>
        public static void OpenConsole(string path, double playStartTime)
        {
            Reset();
            _playStart = playStartTime;

            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                _writer = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
                _writer.WriteLine("# play-test console capture; t= is ms since play-mode entry");
            }
            catch (Exception exception)
            {
                Errors.Add("console capture could not open " + path + ": " + exception.Message);
                _writer = null;
            }
        }

        /// <summary>Accept one engine log message. Called by the recorder for every message while capturing.</summary>
        public static void AcceptLog(string condition, string stackTrace, LogType type)
        {
            _total++;
            LevelCounts[LevelIndex(type)]++;

            var key = Fold(condition, type, out _);
            ObserveStage(condition);
            ObservePerfScope(condition);
            Append(condition, stackTrace, type, key);
        }

        /// <summary>Flushes and closes the console artifact. Safe to call twice.</summary>
        public static void CloseConsole()
        {
            try
            {
                if (_truncated && _writer != null)
                    _writer.WriteLine("# TRUNCATED at " + MaxConsoleLogBytes + " bytes; folding continued.");

                _writer?.Flush();
                _writer?.Dispose();
            }
            catch (Exception exception)
            {
                Errors.Add("console capture could not close cleanly: " + exception.Message);
            }

            _writer = null;
        }

        private static void Reset()
        {
            Stages.Clear();
            for (var i = 0; i < ExpectedStageOrder.Length; i++)
                Stages[ExpectedStageOrder[i]] = new PlayTestStageRecord { Name = ExpectedStageOrder[i] };

            ExactCounts.Clear();
            ShapeCounts.Clear();
            Scopes.Clear();
            ExactFirstMs.Clear();
            ExactLastMs.Clear();
            ExactLevel.Clear();
            ExactText.Clear();
            _stackWrites.Clear();
            _suppressNoted.Clear();
            Timeline.Clear();
            Errors.Clear();
            _bytesWritten = 0L;
            _truncated = false;
            _foldingOverflow = false;
            _total = 0;
            _lastState = GameState.Booting;
            _lastVisible = false;
            _lastProgress = -1;
            _lastStatus = null;
            Array.Clear(LevelCounts, 0, LevelCounts.Length);
        }

        // ---------------------------------------------------------------- console

        /// <summary>
        ///     Writes one console line, counting the bytes ACTUALLY written.
        /// </summary>
        /// <remarks>
        ///     The earlier version counted only the message line and ignored stack traces, so a run whose file
        ///     was 332 KB reported 33 KB - a 10x undercount that would have let the 32 MB cap be reached at
        ///     roughly 320 MB on disk. A cap that does not measure what it caps is not a cap.
        /// </remarks>
        private static void Append(string condition, string stackTrace, LogType type, string key)
        {
            if (_writer == null)
                return;

            if (_bytesWritten >= MaxConsoleLogBytes)
            {
                _truncated = true;
                return;
            }

            try
            {
                WriteLineCounted(ElapsedMs().ToString("F0", CultureInfo.InvariantCulture) + "ms " +
                                 LevelTag(type) + " " + condition);

                if (type is not (LogType.Error or LogType.Exception or LogType.Assert))
                    return;

                if (string.IsNullOrEmpty(stackTrace))
                    return;

                if (!TryClaimStackSlot(key))
                {
                    if (_suppressNoted.Add(key))
                        WriteLineCounted("# further stack traces for this message are suppressed; see the first one");
                    return;
                }

                var trimmed = stackTrace.Length > MaxStackChars
                    ? stackTrace.Substring(0, MaxStackChars) + "\n# stack trace truncated"
                    : stackTrace;
                WriteLineCounted("# stack: " + trimmed.Replace("\n", "\n#   "));
            }
            catch (Exception)
            {
                _writer = null;
            }
        }

        private static void WriteLineCounted(string text)
        {
            _writer.WriteLine(text);
            _bytesWritten += text.Length + 1L;
        }

        /// <summary>
        ///     True while this message key has not yet used up its stack-trace budget. Measured on iteration 0:
        ///     250 copies of one error and its ~1.2 KB stack trace filled 90% of the console artifact, which
        ///     makes the file harder to read than the console it replaces.
        /// </summary>
        private static bool TryClaimStackSlot(string key)
        {
            if (string.IsNullOrEmpty(key))
                return true;

            if (_stackWrites.TryGetValue(key, out var written))
            {
                if (written >= MaxStacksPerMessage)
                    return false;

                _stackWrites[key] = written + 1;
                return true;
            }

            _stackWrites[key] = 1;
            return true;
        }

        /// <summary>Folds one message and returns the exact-count key it was filed under.</summary>
        private static string Fold(string condition, LogType type, out string key)
        {
            var text = condition ?? string.Empty;
            var level = LevelTag(type);
            key = level + "|" + text;

            if (ExactCounts.TryGetValue(key, out var count))
            {
                ExactCounts[key] = count + 1;
                ExactLastMs[key] = ElapsedMs();
            }
            else if (ExactCounts.Count < MaxDistinctKeys)
            {
                ExactCounts[key] = 1;
                ExactFirstMs[key] = ElapsedMs();
                ExactLastMs[key] = ElapsedMs();
                ExactLevel[key] = level;
                ExactText[key] = text;
            }
            else
            {
                _foldingOverflow = true;
            }

            var shapeKey = level + "|" + ShapeOf(text);
            if (ShapeCounts.TryGetValue(shapeKey, out var shapeCount))
                ShapeCounts[shapeKey] = shapeCount + 1;
            else if (ShapeCounts.Count < MaxDistinctKeys)
                ShapeCounts[shapeKey] = 1;

            return key;
        }

        /// <summary>
        ///     The message up to its first digit. Two messages that differ only by a count, a coordinate or an
        ///     instance id collapse to the same shape, which is how per-object spam is identified.
        /// </summary>
        internal static string ShapeOf(string message)
        {
            if (string.IsNullOrEmpty(message))
                return string.Empty;

            var cut = message.Length;
            for (var i = 0; i < message.Length; i++)
            {
                if (char.IsDigit(message[i]))
                {
                    cut = i;
                    break;
                }
            }

            var shape = message.Substring(0, cut).TrimEnd();
            if (shape.Length == 0)
                shape = message.Substring(0, Math.Min(message.Length, 48));

            if (cut < message.Length)
                shape += " <n>";
            return shape.Length > 160 ? shape.Substring(0, 160) + "…" : shape;
        }

        /// <summary>Top messages by exact count, worst first.</summary>
        public static List<PlayTestMessageCount> BuildTopMessages(int max)
        {
            var all = new List<PlayTestMessageCount>(ExactCounts.Count);
            foreach (var entry in ExactCounts)
            {
                all.Add(new PlayTestMessageCount
                {
                    count = entry.Value,
                    level = ExactLevel.TryGetValue(entry.Key, out var level) ? level : "Log",
                    text = Trim(ExactText.TryGetValue(entry.Key, out var text) ? text : entry.Key, 300),
                    firstAtMs = FormatMs(ExactFirstMs, entry.Key),
                    lastAtMs = FormatMs(ExactLastMs, entry.Key)
                });
            }

            all.Sort((left, right) => right.count.CompareTo(left.count));
            if (all.Count > max)
                all.RemoveRange(max, all.Count - max);
            return all;
        }

        /// <summary>Shape table as text lines, worst first. This is the console-wastage artifact.</summary>
        public static List<string> BuildShapeLines(int max)
        {
            var all = new List<KeyValuePair<string, int>>(ShapeCounts);
            all.Sort((left, right) => right.Value.CompareTo(left.Value));

            var lines = new List<string>(Math.Min(max, all.Count));
            var limit = Math.Min(max, all.Count);
            for (var i = 0; i < limit; i++)
                lines.Add(all[i].Value.ToString(CultureInfo.InvariantCulture) + "  " + all[i].Key);
            return lines;
        }

        /// <summary>Counts and cap state for the run report.</summary>
        public static PlayTestConsoleBlock BuildConsoleBlock() => new()
        {
            total = _total,
            log = LevelCounts[LevelIndex(LogType.Log)],
            warning = LevelCounts[LevelIndex(LogType.Warning)],
            error = LevelCounts[LevelIndex(LogType.Error)],
            exception = LevelCounts[LevelIndex(LogType.Exception)],
            assert = LevelCounts[LevelIndex(LogType.Assert)],
            distinctExact = ExactCounts.Count,
            distinctShape = ShapeCounts.Count,
            truncated = _truncated,
            foldingOverflow = _foldingOverflow,
            consoleLogBytes = _bytesWritten
        };

        // ---------------------------------------------------------------- stages

        /// <summary>
        ///     Parses a GameManager loading-stage line. Both <c>completed in</c> and <c>timed out in</c> are
        ///     accepted, and the trailing detail is kept because it carries the bottleneck summary.
        /// </summary>
        internal static bool TryParseStage(
            string message,
            out string label,
            out bool timedOut,
            out double seconds,
            out string detail)
        {
            label = null;
            timedOut = false;
            seconds = 0d;
            detail = string.Empty;

            if (string.IsNullOrEmpty(message))
                return false;

            var marker = message.IndexOf(StageMarker, StringComparison.Ordinal);
            if (marker < 0)
                return false;

            var labelStart = marker + StageMarker.Length;
            var labelEnd = message.IndexOf('\'', labelStart);
            if (labelEnd < 0)
                return false;

            label = message.Substring(labelStart, labelEnd - labelStart);
            var rest = message.Substring(labelEnd + 1);

            const string completed = " completed in ";
            const string timedOutAt = " timed out in ";

            string afterVerb;
            if (rest.StartsWith(timedOutAt, StringComparison.Ordinal))
            {
                timedOut = true;
                afterVerb = rest.Substring(timedOutAt.Length);
            }
            else if (rest.StartsWith(completed, StringComparison.Ordinal))
            {
                afterVerb = rest.Substring(completed.Length);
            }
            else if (rest.StartsWith(" started", StringComparison.Ordinal))
            {
                // A start line: reported with seconds=-1 so the caller can record the start time only.
                seconds = -1d;
                detail = rest.Substring(" started".Length).Trim();
                return true;
            }
            else
            {
                return false;
            }

            var sIndex = afterVerb.IndexOf('s');
            if (sIndex <= 0)
                return false;

            if (!double.TryParse(
                    afterVerb.Substring(0, sIndex),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out seconds))
                return false;

            detail = afterVerb.Substring(sIndex + 1).Trim();
            return true;
        }

        private static void ObserveStage(string message)
        {
            if (!TryParseStage(message, out var label, out var timedOut, out var seconds, out var detail))
                return;

            if (!Stages.TryGetValue(label, out var record))
            {
                record = new PlayTestStageRecord { Name = label };
                Stages[label] = record;
            }

            if (seconds < 0d)
            {
                if (record.StartMs < 0d)
                    record.StartMs = ElapsedMs();
                return;
            }

            record.Seen = true;
            record.TimedOut = timedOut;
            record.EndMs = ElapsedMs();
            record.Detail = detail;
        }

        /// <summary>
        ///     True once the named stage has reported completion. A cheap dictionary lookup, so the recorder's
        ///     per-frame join check can use it without building the stage list every tick.
        /// </summary>
        public static bool HasSeenStage(string label) =>
            !string.IsNullOrEmpty(label)
            && Stages.TryGetValue(label, out var record)
            && record.Seen;

        /// <summary>
        ///     Elapsed milliseconds at which the named stage reported completion, or -1 if it has not. Used to
        ///     hold the join fallback back until the primary signal has had its chance.
        /// </summary>
        public static double StageCompletedAtMs(string label) =>
            !string.IsNullOrEmpty(label)
            && Stages.TryGetValue(label, out var record)
            && record.Seen
                ? record.EndMs
                : -1d;

        /// <summary>Stage entries in pipeline order, then any unexpected label, so nothing is dropped.</summary>
        public static List<PlayTestStageEntry> BuildStages()        {
            var entries = new List<PlayTestStageEntry>(Stages.Count);
            var emitted = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < ExpectedStageOrder.Length; i++)
                EmitStage(entries, emitted, ExpectedStageOrder[i]);

            foreach (var pair in Stages)
                EmitStage(entries, emitted, pair.Key);

            return entries;
        }

        private static void EmitStage(
            List<PlayTestStageEntry> entries,
            HashSet<string> emitted,
            string name)
        {
            if (!emitted.Add(name) || !Stages.TryGetValue(name, out var record))
                return;

            entries.Add(new PlayTestStageEntry
            {
                name = name,
                seen = record.Seen,
                timedOut = record.TimedOut,
                ms = record.Seen && record.EndMs >= 0d ? record.EndMs - (record.StartMs >= 0d ? record.StartMs : 0d) : 0d,
                warning = record.TimedOut || record.Seen && record.EndMs - (record.StartMs >= 0d ? record.StartMs : 0d) >= 8000d,
                detail = Trim(record.Detail, 240)
            });
        }

        // ---------------------------------------------------------------- perf trace scopes

        /// <summary>
        ///     Parses a <c>PerfTrace.Scope</c> line: <c>[PerfTrace] &lt;label&gt; took &lt;ms&gt; ms</c>.
        /// </summary>
        /// <remarks>
        ///     The decimal separator is normalised because PerfTrace formats with <c>{ms:0.0}</c> against the
        ///     CURRENT culture, so on a comma-decimal locale the line reads "took 12,3 ms" and an
        ///     InvariantCulture parse would silently fail - leaving the scope table empty and looking like the
        ///     scopes never ran.
        /// </remarks>
        internal static bool TryParsePerfScope(string message, out string label, out double milliseconds)
        {
            label = null;
            milliseconds = 0d;

            if (string.IsNullOrEmpty(message) || !message.StartsWith(PerfTraceMarker, StringComparison.Ordinal))
                return false;

            var body = message.Substring(PerfTraceMarker.Length);
            var verbIndex = body.LastIndexOf(PerfTraceVerb, StringComparison.Ordinal);
            if (verbIndex <= 0)
                return false;

            var numberStart = verbIndex + PerfTraceVerb.Length;
            var unitIndex = body.IndexOf(PerfTraceUnit, numberStart, StringComparison.Ordinal);
            if (unitIndex <= numberStart)
                return false;

            var number = body.Substring(numberStart, unitIndex - numberStart).Replace(',', '.');
            if (!double.TryParse(
                    number, NumberStyles.Float, CultureInfo.InvariantCulture, out milliseconds))
                return false;

            label = body.Substring(0, verbIndex).Trim();
            return label.Length > 0;
        }

        private static void ObservePerfScope(string message)
        {
            // Cheap ordinal guard first: this runs for every console line and almost none of them are scopes.
            if (string.IsNullOrEmpty(message) ||
                !message.StartsWith(PerfTraceMarker, StringComparison.Ordinal))
                return;

            if (!TryParsePerfScope(message, out var label, out var milliseconds))
                return;

            if (!Scopes.TryGetValue(label, out var record))
            {
                record = new PlayTestScopeRecord { Name = label };
                Scopes[label] = record;
            }

            record.Count++;
            record.TotalMs += milliseconds;
            record.LastMs = milliseconds;
            if (milliseconds > record.MaxMs)
                record.MaxMs = milliseconds;
        }

        /// <summary>PerfTrace scopes sorted by total time, worst first. Empty when PerfTrace logging was off.</summary>
        public static List<PlayTestScopeEntry> BuildPerfScopes()
        {
            var entries = new List<PlayTestScopeEntry>(Scopes.Count);
            foreach (var pair in Scopes)
            {
                entries.Add(new PlayTestScopeEntry
                {
                    name = pair.Value.Name,
                    count = pair.Value.Count,
                    totalMs = pair.Value.TotalMs,
                    maxMs = pair.Value.MaxMs,
                    lastMs = pair.Value.LastMs
                });
            }

            entries.Sort((left, right) => right.totalMs.CompareTo(left.totalMs));
            return entries;
        }

        // ---------------------------------------------------------------- loading timeline

        /// <summary>
        ///     Samples the player-visible loading state. Called every tick; only CHANGES are recorded, so the
        ///     artifact is the sequence of things the player actually saw, timestamped, rather than a dump.
        /// </summary>
        /// <remarks>
        ///     This method runs on EVERY frame of the settle window, and that window measures GC allocated per
        ///     frame, so it must not allocate when nothing changed. Building the description string first and
        ///     comparing it would allocate a string per frame and would be measured as the game's own churn -
        ///     the harness polluting the number it is reporting. Components are compared first instead, and the
        ///     string is only built on a real transition.
        /// </remarks>
        public static void SampleTimeline()
        {
            var manager = GameManager.HasInstance ? GameManager.Instance : null;
            var state = manager == null ? GameState.Booting : manager.CurrentState;
            var visible = LoadingScreenOverlay.IsVisible;
            var progress = visible ? Mathf.RoundToInt(LoadingScreenOverlay.VisibleProgress01 * 100f) : 0;
            var status = visible ? LoadingScreenOverlay.VisibleStatus : null;

            if (state == _lastState &&
                visible == _lastVisible &&
                progress == _lastProgress &&
                string.Equals(status, _lastStatus, StringComparison.Ordinal))
                return;

            _lastState = state;
            _lastVisible = visible;
            _lastProgress = progress;
            _lastStatus = status;

            Timeline.Add(
                "+" + ElapsedMs().ToString("F0", CultureInfo.InvariantCulture) +
                "ms gameState=" + state +
                " overlayVisible=" + (visible ? "True" : "False") +
                " progress=" + (progress / 100f).ToString("F2", CultureInfo.InvariantCulture) +
                " status='" + (status ?? string.Empty) + "'");
        }

        /// <summary>The loading timeline as text, oldest first.</summary>
        public static string BuildTimelineText()
        {
            var builder = new StringBuilder();
            builder.AppendLine("# player-visible loading timeline (t = ms since play-mode entry)");
            if (Timeline.Count == 0)
            {
                builder.AppendLine("(no state changes observed)");
                return builder.ToString();
            }

            for (var i = 0; i < Timeline.Count; i++)
                builder.AppendLine(Timeline[i]);
            return builder.ToString();
        }

        /// <summary>Milliseconds since play-mode entry, or 0 when the clock was never started.</summary>
        private static double ElapsedMs() =>
            _playStart <= 0d ? 0d : (EditorApplication.timeSinceStartup - _playStart) * 1000d;

        // ---------------------------------------------------------------- helpers

        private static int LevelIndex(LogType type) => type switch
        {
            LogType.Error => 0,
            LogType.Assert => 1,
            LogType.Warning => 2,
            LogType.Log => 3,
            LogType.Exception => 4,
            _ => 3
        };

        private static string LevelTag(LogType type) => type switch
        {
            LogType.Error => "ERROR",
            LogType.Assert => "ASSERT",
            LogType.Warning => "WARN",
            LogType.Exception => "EXCEPTION",
            _ => "LOG"
        };

        private static string FormatMs(Dictionary<string, double> source, string key) =>
            source.TryGetValue(key, out var value)
                ? value.ToString("F0", CultureInfo.InvariantCulture) + "ms"
                : string.Empty;

        private static string Trim(string value, int max) =>
            string.IsNullOrEmpty(value) || value.Length <= max ? value : value.Substring(0, max) + "…";
    }
}
#endif
