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
    /// <summary>Queues the run-attachment sample and writes its timeline to disk.</summary>
    public static class WeaponRunAttachmentProbeJob
    {
        private const string JobName = "weapon-run-attachment";
        private const string ResultPath = "artifacts/diagnostics/weapon-run-attachment.txt";

        [MenuItem("Tools ▸ Diagnostics ▸ Weapon Run Attachment Probe")]
        public static void RunFromMenu()
        {
            var queued = EditorJobQueue.TryBegin(JobName, Work, out var error);
            Debug.Log("[WeaponRunAttachmentProbeJob] " + (queued ? "queued" : "refused: " + error));
        }

        private static EditorJobResult Work()
        {
            if (!Application.isPlaying)
                return EditorJobResult.Failure("must be run in play mode", "isPlaying=false");

            var host = new GameObject("~WeaponRunProbeHost") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(host);
            host.AddComponent<ProbeRunner>().Begin();

            return EditorJobResult.Success("probe started; move around, results go to " + ResultPath);
        }

        private sealed class ProbeRunner : MonoBehaviour
        {
            public void Begin() => StartCoroutine(RunAndWrite());

            private IEnumerator RunAndWrite()
            {
                var report = new StringBuilder();
                report.AppendLine("Weapon run-attachment timeline");
                report.AppendLine("==============================");
                yield return WeaponRunAttachmentProbe.Run(report);

                var absolute = Path.GetFullPath(ResultPath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? ".");
                File.WriteAllText(absolute, report.ToString());
                Debug.Log("[WeaponRunAttachmentProbeJob] wrote " + absolute + System.Environment.NewLine + report);

                Destroy(gameObject);
            }
        }
    }
}
