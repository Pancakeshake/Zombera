#if UNITY_EDITOR
// TerrainSnapshotCaptureJob.cs
// Captures a terrain snapshot as a QUEUED EDITOR JOB instead of inside an MCP call.
//
// WHY THIS EXISTS. A capture of 144 tiles reads 144 alphamaps and heightmaps. Inside script-execute that
// exceeds the MCP client timeout, and the client then RE-EXECUTES the call about ten times (see AGENTS.md
// section 9). That happened twice and wedged the editor's main thread both times. Combining Begin with
// Chunk made it worse rather than better, because Begin RESETS the snapshot folder - so every retry
// restarted the capture from zero, it could never reach 144/144, and the retries never stopped.
//
// A queued job runs on EditorApplication.update with no MCP request in flight, so it may block the editor
// for as long as it likes and cannot be retried into a storm. That is the same contract the ~65 s world
// build already relies on.

using System;
using System.IO;
using Zombera.Editor.CityPipeline;

namespace Zombera.Editor.TerrainSnapshot
{
    /// <summary>Queues a full snapshot capture without doing the capture inside an MCP call.</summary>
    public static class TerrainSnapshotCaptureJob
    {
        /// <summary>Job-name prefix, so a queued capture is recognisable in the status file.</summary>
        public const string StepPrefix = "SnapshotCapture:";

        /// <summary>Tiles per chunk inside the job. Larger than the MCP-chunked size because nothing times out.</summary>
        public const int TilesPerChunk = 24;

        /// <summary>Queues the capture and returns a status string in one call.</summary>
        public static string Queue(string label)
        {
            if (string.IsNullOrEmpty(label))
                return "REFUSED: no snapshot label";
            var jobName = StepPrefix + label;
            if (EditorJobQueue.TryBegin(jobName, () => Run(label), out var error))
                return "QUEUED '" + jobName + "' - watch artifacts/jobs/last-job.txt";
            return "REFUSED: " + error;
        }

        private static EditorJobResult Run(string label)
        {
            try
            {
                var log = TerrainSnapshotCapture.CaptureAll(label, TilesPerChunk);
                var dir = TerrainSnapshotIO.SnapshotDir(label);
                var manifest = TerrainSnapshotCapture.ReadManifest(dir);
                var total = manifest?.terrainCount ?? 0;
                // Counted from the payloads rather than the manifest, which Begin resets and an interrupted
                // chunk can leave stale - the payload on disk is the thing the scan actually reads.
                var captured = CountPayloads(dir);
                var ok = total > 0 && captured >= total * 2;
                var details = log + $"payloads={captured} (expect {total * 2})";
                return new EditorJobResult(ok, details, ok ? null : $"incomplete capture: {captured} payloads");
            }
            catch (Exception exception)
            {
                return new EditorJobResult(false, null, exception.ToString());
            }
        }

        /// <summary>Each captured tile writes one alphamap and one heightmap payload.</summary>
        private static int CountPayloads(string dir)
        {
            if (!Directory.Exists(dir))
                return 0;
            return Directory.GetFiles(dir, "*.alpha.gz").Length +
                   Directory.GetFiles(dir, "*.height.gz").Length;
        }
    }
}
#endif
