// Job face of HousePlanBaker: queues the existing BakeAll through EditorJobQueue and mirrors its summary to
// artifacts/house-interior/apply/bake-plans.txt, so an agent loop reads a file instead of polling Unity.
// A BakeAll that reports failed>0 (or returns no summary shape at all) becomes EditorJobResult.Failure.

#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.World.City.Editor.Interiors
{
    public static partial class HousePlanBaker
    {
        private const string ApplyRelativeDir = "artifacts/house-interior/apply";
        private const string BakeSummaryFileName = "bake-plans.txt";
        private const string FailedMarker = "failed=";

        /// <summary>Queues <see cref="BakeAll"/> as the "house plan bake" job; returns the queue verdict.</summary>
        public static string Queue() =>
            EditorJobQueue.TryBegin("house plan bake", RunQueuedBake, out var error)
                ? "QUEUED -> " + ApplyRelativeDir + "/" + BakeSummaryFileName
                : "REFUSED: " + error;

        private static EditorJobResult RunQueuedBake()
        {
            var summary = BakeAll();
            var wrote = TryWriteSummary(summary, out var path);
            if (!TryReadFailureCount(summary, out var failed))
                return EditorJobResult.Failure("house plan bake: " + summary, summary);

            if (failed > 0)
                return EditorJobResult.Failure("house plan bake: " + failed + " prefab(s) failed", summary);

            if (!wrote)
                return EditorJobResult.Failure("could not write " + path, summary);

            return EditorJobResult.Success(summary);
        }

        /// <summary>Parses the "failed=N" token BakeAll's summary always carries; false means it has no summary shape.</summary>
        private static bool TryReadFailureCount(string summary, out int failed)
        {
            failed = 0;
            if (string.IsNullOrEmpty(summary)) return false;

            var marker = summary.IndexOf(FailedMarker, StringComparison.Ordinal);
            if (marker < 0) return false;

            var start = marker + FailedMarker.Length;
            var end = start;
            while (end < summary.Length && char.IsDigit(summary[end])) end++;
            if (end == start) return false;

            return int.TryParse(summary.Substring(start, end - start), out failed);
        }

        private static bool TryWriteSummary(string summary, out string path)
        {
            path = ResolveApplyPath(BakeSummaryFileName);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, (summary ?? string.Empty) + "\n");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[HousePlanBaker] could not write " + path + ": " + exception.Message);
                return false;
            }
        }

        /// <summary>Project root from Application.dataPath's parent, so the drive is never hard-coded.</summary>
        private static string ResolveApplyPath(string fileName)
        {
            var parent = Directory.GetParent(Application.dataPath);
            var root = parent != null ? parent.FullName : Application.dataPath;
            return Path.Combine(root, ApplyRelativeDir, fileName);
        }
    }
}
#endif
