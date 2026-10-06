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
    /// <summary>Queues the weapon-to-hand attachment sample and writes its results to disk.</summary>
    public static class WeaponHandAttachmentProbeJob
    {
        private const string JobName = "weapon-hand-attachment";
        private const string ResultPath = "artifacts/diagnostics/weapon-hand-attachment.txt";

        [MenuItem("Tools ▸ Diagnostics ▸ Weapon Hand Attachment Probe")]
        public static void RunFromMenu()
        {
            var queued = EditorJobQueue.TryBegin(JobName, Work, out var error);
            Debug.Log("[WeaponHandAttachmentProbeJob] " + (queued ? "queued" : "refused: " + error));
        }

        private static EditorJobResult Work()
        {
            if (!Application.isPlaying)
                return EditorJobResult.Failure("must be run in play mode", "isPlaying=false");

            var host = new GameObject("~WeaponHandProbeHost") { hideFlags = HideFlags.HideAndDontSave };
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
                report.AppendLine("Weapon hand-attachment probe");
                report.AppendLine("===========================");
                yield return WeaponHandAttachmentProbe.Run(report);

                var absolute = Path.GetFullPath(ResultPath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? ".");
                File.WriteAllText(absolute, report.ToString());
                Debug.Log("[WeaponHandAttachmentProbeJob] wrote " + absolute + System.Environment.NewLine + report);

                Destroy(gameObject);
            }
        }
    }
}
