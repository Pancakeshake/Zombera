#region

using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor.Diagnostics;

#endregion

namespace Zombera.Editor
{
    /// <summary>
    ///     Entry point for <see cref="PausedCameraProbe" />.
    /// </summary>
    /// <remarks>
    ///     QUEUES THE WORK AND RETURNS IMMEDIATELY. The measurement needs real frames to elapse, and
    ///     <c>EditorJobQueue</c> takes a synchronous delegate — blocking inside it to wait for those frames
    ///     would stall the very frames being sampled and trip the MCP retry storm (AGENTS.md §9). So the job
    ///     only STARTS a coroutine and reports that it started; the probe writes its own results file when it
    ///     finishes, and the run is read from disk rather than polled through Unity.
    ///
    ///     The coroutine runs on a hidden <c>DontDestroyOnLoad</c> host so it survives scene churn during the
    ///     measurement, and destroys itself when done.
    /// </remarks>
    public static class PausedCameraProbeJob
    {
        private const string JobName = "paused-camera-probe";
        private const string ResultPath = "artifacts/diagnostics/paused-camera-probe.txt";

        [MenuItem("Tools ▸ Diagnostics ▸ Paused Camera Probe")]
        public static void RunFromMenu()
        {
            var queued = EditorJobQueue.TryBegin(JobName, Work, out var error);
            Debug.Log("[PausedCameraProbeJob] " + (queued ? "queued" : "refused: " + error));
        }

        private static EditorJobResult Work()
        {
            if (!Application.isPlaying)
                return EditorJobResult.Failure("must be run in play mode", "isPlaying=false");

            var host = new GameObject("~PausedCameraProbeHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);

            var runner = host.AddComponent<ProbeRunner>();
            runner.Begin();

            return EditorJobResult.Success(
                "probe started; results will be written to " + ResultPath +
                " after roughly " + (PausedCameraProbe.EstimatedSeconds) + "s of real time");
        }

        /// <summary>Hosts the coroutine so the job itself can return without waiting.</summary>
        private sealed class ProbeRunner : MonoBehaviour
        {
            public void Begin() => StartCoroutine(RunAndWrite());

            private IEnumerator RunAndWrite()
            {
                var report = new StringBuilder();
                report.AppendLine("Paused camera probe");
                report.AppendLine("===================");

                yield return PausedCameraProbe.Run(report);

                var absolute = Path.GetFullPath(ResultPath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? ".");
                File.WriteAllText(absolute, report.ToString());

                Debug.Log("[PausedCameraProbeJob] wrote " + absolute + System.Environment.NewLine + report);

                Destroy(gameObject);
            }
        }
    }
}
