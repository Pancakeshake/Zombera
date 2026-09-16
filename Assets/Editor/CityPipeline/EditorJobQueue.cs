#if UNITY_EDITOR
// EditorJobQueue.cs
// THE ONLY SANCTIONED WAY for an agent to make Unity do real work.
//
// WHY THIS EXISTS: any mcp__unity__* call that runs longer than the MCP client timeout is RE-QUEUED
// and RE-EXECUTED roughly ten times. For a 20 s world build that is ~4 minutes of repeated work. For
// an unbounded script-execute scan it wedges the editor outright - measured: 10+ minutes at 100%
// main-thread CPU, with every later MCP call failing after 10 retries. The storm is not a bug in the
// client that can be configured away, so the rule is structural: NO MCP CALL MAY DO REAL WORK.
//
// CONTRACT
//  - TryBegin never blocks. It queues the job and returns in milliseconds, so the client cannot time
//    out and the job cannot be re-queued.
//  - The job runs later on EditorApplication.update, with no MCP request in flight.
//  - One job at a time. A second request is REFUSED, never queued.
//  - The job and the console problems it logged land in artifacts/jobs/last-job.txt, which the agent
//    reads with local file tools instead of polling Unity.
//  - A job MUST be idempotent. A client retry can enqueue a second copy after a domain reload.
//  - A job MUST be bounded. Use TerrainGridSampler (or an equivalent declared budget) so an
//    over-ambitious job aborts with a report instead of running long.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Outcome of a queued editor job. <see cref="Details"/> is written to the status file.</summary>
    public readonly struct EditorJobResult
    {
        public readonly bool Ok;
        public readonly string Error;
        public readonly string Details;

        public EditorJobResult(bool ok, string details, string error)
        {
            Ok = ok;
            Details = details;
            Error = error;
        }

        public static EditorJobResult Success(string details = null) => new(true, details, null);

        public static EditorJobResult Failure(string error, string details = null) =>
            new(false, details, error);
    }

    /// <summary>Queued, non-blocking, one-at-a-time execution for editor jobs.</summary>
    public static class EditorJobQueue
    {
        private const string ArtifactRelativeDir = "artifacts/jobs";
        private const string StatusFileName = "last-job.txt";

        /// <summary>
        /// Gap between queueing and running. The MCP tool result must reach the client BEFORE the main
        /// thread blocks, otherwise the queued call times out and the retry storm returns by the back
        /// door - which is the exact failure this class exists to prevent.
        /// </summary>
        private const double StartDelaySeconds = 1.5d;

        private const int MaxCapturedLogLines = 80;

        private static readonly List<string> _capturedLog = new(128);
        private static Func<EditorJobResult> _work;
        private static string _jobName;
        private static DateTime _startedUtc;
        private static double _earliestStart;
        private static bool _capturing;

        /// <summary>True while a job is queued or executing.</summary>
        public static bool IsRunning => _work != null;

        /// <summary>Name of the queued/running job, or null.</summary>
        public static string RunningJobName => _jobName;

        /// <summary>Absolute path of the handshake file.</summary>
        public static string StatusPath => Path.Combine(ProjectRoot, ArtifactRelativeDir, StatusFileName);

        /// <summary>Absolute path of the artifact directory.</summary>
        public static string ArtifactDirectory => Path.Combine(ProjectRoot, ArtifactRelativeDir);

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        /// <summary>
        /// Queues <paramref name="work"/> and returns immediately. <paramref name="error"/> is only set
        /// when the job was refused, never because the job failed - read the status file for that.
        /// </summary>
        public static bool TryBegin(string jobName, Func<EditorJobResult> work, out string error) =>
            TryBegin(jobName, work, out error, StartDelaySeconds);

        /// <summary>
        ///     Queues work to start on the NEXT editor update, with no settling delay. <b>UI callers only.</b>
        ///     <para>
        ///     The delay in the other overload exists to let a tool result reach the MCP client before the main
        ///     thread blocks on the job - without it the client times out and re-queues the call about ten times,
        ///     which is the whole reason this class exists. A job queued from a BUTTON has no client waiting, so
        ///     that same delay is pure dead time on every click. Measured: a section the replay refused outright,
        ///     doing no work at all, still reported <c>totalMs=1509</c>.
        ///     </para>
        ///     <para>
        ///     Still deferred rather than run inline: <see cref="Tick"/> is a separate update callback, so the
        ///     job begins after the button's OnGUI has returned and never inside it.
        ///     </para>
        /// </summary>
        public static bool TryBeginImmediate(string jobName, Func<EditorJobResult> work, out string error) =>
            TryBegin(jobName, work, out error, 0d);

        private static bool TryBegin(
            string jobName,
            Func<EditorJobResult> work,
            out string error,
            double startDelaySeconds)
        {
            error = null;
            if (work == null)
            {
                error = "No work supplied.";
                return false;
            }

            if (_work != null)
            {
                error = "An editor job is already queued or running (" + _jobName + ").";
                return false;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                error = "Unity is compiling or updating; retry once it is idle.";
                return false;
            }

            _jobName = jobName;
            _work = work;
            _startedUtc = DateTime.UtcNow;
            _earliestStart = EditorApplication.timeSinceStartup + startDelaySeconds;
            _capturedLog.Clear();
            BeginLogCapture();
            EditorApplication.update += Tick;
            WriteStatus(jobName, EditorJobResult.Success("queued"), 0L, running: true);
            Debug.Log("[EditorJobQueue] queued '" + jobName + "'" +
                      (startDelaySeconds > 0d
                          ? " (runs in ~" + startDelaySeconds.ToString("F1", CultureInfo.InvariantCulture) + "s)."
                          : " (starting now)."));
            return true;
        }

        /// <summary>Clears a stuck queue (e.g. after a domain reload killed a queued job).</summary>
        public static void ForceReset(string reason)
        {
            EditorApplication.update -= Tick;
            EndLogCapture();
            var name = _jobName;
            _work = null;
            _jobName = null;
            WriteStatus(
                name ?? "force-reset",
                EditorJobResult.Failure(reason ?? "force reset"),
                0L,
                running: false);
            Debug.Log("[EditorJobQueue] force reset: " + reason);
        }

        private static void Tick()
        {
            if (EditorApplication.timeSinceStartup < _earliestStart)
                return;

            EditorApplication.update -= Tick;
            RunQueuedJob();
        }

        private static void RunQueuedJob()
        {
            var name = _jobName;
            var work = _work;
            EditorJobResult result;
            try
            {
                result = work();
            }
            catch (Exception exception)
            {
                result = EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                _work = null;
                _jobName = null;
                EndLogCapture();
            }

            var elapsedMs = (long)(DateTime.UtcNow - _startedUtc).TotalMilliseconds;
            WriteStatus(name, result, elapsedMs, running: false);

            var summary = "[EditorJobQueue] job=" + name + " ok=" + result.Ok + " totalMs=" + elapsedMs;
            if (result.Ok)
                Debug.Log(summary);
            else
                Debug.LogError(summary + " error=" + (result.Error ?? "unknown"));
        }

        // ---------------------------------------------------------------- console capture

        private static void BeginLogCapture()
        {
            if (_capturing)
                return;

            _capturing = true;
            Application.logMessageReceived += OnLogMessage;
        }

        private static void EndLogCapture()
        {
            if (!_capturing)
                return;

            _capturing = false;
            Application.logMessageReceived -= OnLogMessage;
        }

        /// <summary>
        /// Mirrors console problems into the handshake file so an agent never needs an MCP log call.
        /// Info logs are ignored; the job's own Details cover progress.
        /// </summary>
        private static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (!IsProblem(type) || _capturedLog.Count >= MaxCapturedLogLines)
                return;

            _capturedLog.Add(type + ": " + condition);
        }

        private static bool IsProblem(LogType type) =>
            type is LogType.Error or LogType.Exception or LogType.Assert or LogType.Warning;

        // ---------------------------------------------------------------- handshake file

        private static void WriteStatus(string jobName, EditorJobResult result, long elapsedMs, bool running)
        {
            try
            {
                var path = StatusPath;
                var directory = Path.GetDirectoryName(path);
                if (directory != null)
                    Directory.CreateDirectory(directory);

                var builder = new StringBuilder();
                builder.AppendLine("job=" + (jobName ?? "unknown"));
                builder.AppendLine("running=" + (running ? "true" : "false"));
                builder.AppendLine("ok=" + (result.Ok ? "true" : "false"));
                builder.AppendLine("totalMs=" + elapsedMs.ToString(CultureInfo.InvariantCulture));
                builder.AppendLine("startedUtc=" + _startedUtc.ToString("o", CultureInfo.InvariantCulture));
                builder.AppendLine("finishedUtc=" + (running
                    ? string.Empty
                    : DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)));
                builder.AppendLine("error=" + (result.Error ?? string.Empty));
                builder.AppendLine("--- details ---");
                builder.AppendLine(result.Details ?? string.Empty);
                AppendCapturedLog(builder);

                File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[EditorJobQueue] could not write job status: " + exception.Message);
            }
        }

        private static void AppendCapturedLog(StringBuilder builder)
        {
            builder.AppendLine("--- console problems ---");
            if (_capturedLog.Count == 0)
            {
                builder.AppendLine("(none)");
                return;
            }

            for (var i = 0; i < _capturedLog.Count; i++)
                builder.AppendLine(_capturedLog[i]);
        }

        // ---------------------------------------------------------------- menu

        [MenuItem("Tools/World/Editor Job Queue — Reveal Status File", priority = 60)]
        private static void MenuRevealStatus()
        {
            if (File.Exists(StatusPath))
                EditorUtility.RevealInFinder(StatusPath);
            else
                Debug.Log("[EditorJobQueue] no job status yet at " + StatusPath);
        }

        [MenuItem("Tools/World/Editor Job Queue — Force Reset", priority = 61)]
        private static void MenuForceReset() => ForceReset("force reset from the menu");
    }
}
#endif
