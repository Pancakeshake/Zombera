#region

using System.Collections;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor.Diagnostics;

#endregion

namespace Zombera.Editor
{
    /// <summary>Queues the sheath-stability sample and writes its timeline to disk.</summary>
    public static class SheathStabilityProbeJob
    {
        private const string JobName = "sheath-stability";
        private const string ResultPath = "artifacts/diagnostics/sheath-stability.txt";

        [MenuItem("Tools ▸ Diagnostics ▸ Sheath Stability Probe")]
        public static void RunFromMenu()
        {
            var queued = EditorJobQueue.TryBegin(JobName, Work, out var error);
            Debug.Log("[SheathStabilityProbeJob] " + (queued ? "queued" : "refused: " + error));
        }

        private static EditorJobResult Work()
        {
            if (!Application.isPlaying)
                return EditorJobResult.Failure("must be run in play mode", "isPlaying=false");

            var host = new GameObject("~SheathStabilityProbeHost") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(host);
            host.AddComponent<ProbeRunner>().Begin();

            return EditorJobResult.Success("probe started; results go to " + ResultPath);
        }

        private sealed class ProbeRunner : MonoBehaviour
        {
            public void Begin() => StartCoroutine(RunAndWrite());

            private IEnumerator RunAndWrite()
            {
                var report = new StringBuilder();
                report.AppendLine("Sheath stability timeline");
                report.AppendLine("=========================");
                yield return SheathStabilityProbe.Run(report);

                var absolute = Path.GetFullPath(ResultPath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? ".");
                File.WriteAllText(absolute, report.ToString());
                Debug.Log("[SheathStabilityProbeJob] wrote " + absolute + System.Environment.NewLine + report);

                Destroy(gameObject);
            }
        }
    }
}
