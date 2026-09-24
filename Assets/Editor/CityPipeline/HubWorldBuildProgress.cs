#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    /// <summary>
    ///     Forwards hub pipeline progress messages to the Unity Console.
    ///     Reports arrive from tight per-tile / per-batch loops, so lines are throttled to
    ///     stage changes, 5% progress buckets, and the first distinct message inside a bucket.
    ///     <para>
    ///     The same throttled lines can optionally be MIRRORED to a file, so a multi-minute run is
    ///     readable by an agent with local file tools. The console cannot be relied on for that: the
    ///     MCP log cache is capped and develops gaps when a stray process holds it open, while Unity's
    ///     own Editor.log is complete but awkward to locate and parse. Recording is off by default and
    ///     the throttle above is what keeps the writes rare.
    ///     </para>
    /// </summary>
    internal sealed class HubWorldBuildProgress : IWorldBuildProgress
    {
        private const int PercentBucketSize = 5;

        /// <summary>Cap on warning lines mirrored to a file, so a warning storm cannot fill the disk.</summary>
        private const int MaxRecordedWarnings = 200;

        public static readonly HubWorldBuildProgress Instance = new();

        private static bool _recordArmed;
        private static string _recordPath;
        private static int _recordedWarnings;

        private WorldBuildStageId _lastStage;
        private int _lastBucket = int.MinValue;
        private string _lastMessage;
        private bool _loggedMessageInBucket;

        /// <summary>
        ///     Mirrors subsequent throttled progress lines to <paramref name="path"/>, creating the
        ///     directory if needed. Off until called; <see cref="StopRecording"/> turns it back off.
        /// </summary>
        public static void RecordTo(string path)
        {
            _recordPath = path;
            _recordedWarnings = 0;
            if (string.IsNullOrEmpty(path))
            {
                _recordArmed = false;
                return;
            }

            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                File.AppendAllText(
                    path,
                    "--- run started " + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " ---" +
                    System.Environment.NewLine);
                _recordArmed = true;
            }
            catch (Exception exception)
            {
                // A progress file is a convenience, never a reason to fail a build.
                _recordArmed = false;
                Debug.LogWarning("[WorldBuilderHub] progress recording disabled: " + exception.Message);
            }
        }

        public static void StopRecording()
        {
            _recordArmed = false;
            _recordPath = null;
        }

        private static void AppendRecord(string line, bool isWarning)
        {
            if (!_recordArmed)
                return;

            if (isWarning)
            {
                if (_recordedWarnings >= MaxRecordedWarnings)
                    return;

                _recordedWarnings++;
            }

            try
            {
                File.AppendAllText(_recordPath, line + System.Environment.NewLine);
            }
            catch (Exception)
            {
                // Disarm rather than throw from a per-tile loop: the run matters more than the mirror.
                _recordArmed = false;
            }
        }

        public void Report(WorldBuildStageId stage, float normalized01, string message)
        {
            if (string.IsNullOrEmpty(message))
                return;

            var clamped01 = Mathf.Clamp01(normalized01);
            var bucket = Mathf.FloorToInt(clamped01 * 100f) / PercentBucketSize;
            var stageChanged = stage != _lastStage;
            var bucketChanged = bucket != _lastBucket;
            var messageChanged = !string.Equals(message, _lastMessage, StringComparison.Ordinal);
            var firstMessageInBucket = messageChanged && !_loggedMessageInBucket;

            // Gate before formatting — the interpolated string is only built on the way out.
            if (!stageChanged && !bucketChanged && !firstMessageInBucket)
                return;

            _loggedMessageInBucket = firstMessageInBucket && !stageChanged && !bucketChanged;
            _lastStage = stage;
            _lastBucket = bucket;
            _lastMessage = message;

            Debug.Log($"[WorldBuilderHub] stage={stage} progress={clamped01:0.00} {message}");
            AppendRecord(
                DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) +
                " stage=" + stage +
                " progress=" + clamped01.ToString("0.00", CultureInfo.InvariantCulture) +
                " " + message,
                isWarning: false);
        }

        public void ReportWarning(WorldBuildStageId stage, string message)
        {
            if (string.IsNullOrEmpty(message))
                return;

            Debug.LogWarning($"[WorldBuilderHub] stage={stage} {message}");
            AppendRecord(
                DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) +
                " WARN stage=" + stage + " " + message,
                isWarning: true);
        }
    }
}
#endif
