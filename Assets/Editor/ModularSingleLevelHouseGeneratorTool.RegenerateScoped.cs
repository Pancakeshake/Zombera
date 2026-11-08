// Folder-scoped regenerate entry points: rebuild only the houses under one path segment (e.g. "/Residential/"),
// so a house-program batch leaves hospitals, CityCore, Commercial and Industrial prefabs untouched.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>Regenerates only prefabs whose path contains <paramref name="pathSegment"/> (e.g. "/Residential/").</summary>
        public static string RegenerateInPlaceUnder(string pathSegment) =>
            string.IsNullOrWhiteSpace(pathSegment)
                ? "REFUSED: empty path segment"
                : RunRegeneration(false, pathSegment);

        public static string DryRunRegenerateInPlaceUnder(string pathSegment) =>
            string.IsNullOrWhiteSpace(pathSegment)
                ? "REFUSED: empty path segment"
                : RunRegeneration(true, pathSegment);

        public static string QueueRegenerateInPlaceUnder(string pathSegment) =>
            string.IsNullOrWhiteSpace(pathSegment)
                ? "REFUSED: empty path segment"
                : EditorJobQueue.TryBegin("house regenerate in place " + pathSegment,
                    () => EvaluateRegenerateSummary(RegenerateInPlaceUnder(pathSegment)), out var error)
                    ? "QUEUED -> " + RegenerateReportRelativePath
                    : "REFUSED: " + error;

        private static List<string> FilterBySegment(List<string> paths, string pathSegment)
        {
            if (string.IsNullOrEmpty(pathSegment))
                return paths;
            var filtered = new List<string>(paths.Count);
            for (var i = 0; i < paths.Count; i++)
            {
                if (NormalizePath(paths[i]).Contains(pathSegment, StringComparison.Ordinal))
                    filtered.Add(paths[i]);
            }
            return filtered;
        }

        private static EditorJobResult EvaluateRegenerateSummary(string summary)
        {
            if (summary.StartsWith("REFUSED", StringComparison.Ordinal))
                return EditorJobResult.Failure(summary, summary);
            // R1: the job verdict names the exact house whose failure stopped the batch.
            if (TryReadMarker(summary, "stopped=", out var stoppedAt))
                return EditorJobResult.Failure("STOPPED at " + stoppedAt, summary);
            if (!TryReadCount(summary, "failed=", out var failed) ||
                !TryReadCount(summary, "unmatched=", out var unmatched))
                return EditorJobResult.Failure("house regenerate in place: " + summary, summary);
            if (failed > 0 || unmatched > 0)
                return EditorJobResult.Failure(
                    "house regenerate in place: failed=" + failed + " unmatched=" + unmatched, summary);
            return EditorJobResult.Success(summary);
        }
    }
}
#endif
