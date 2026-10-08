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
    /// <summary>
    ///     Runs the combat wiring audit, and in play mode also records the attack/damage timing timeline.
    /// </summary>
    /// <remarks>
    ///     THE WIRING HALF NEEDS NO PLAY MODE and is the one that catches the "looks correct, does nothing" faults,
    ///     so it always runs. The timing half needs a live encounter and is therefore play-mode only.
    /// </remarks>
    public static class CombatProbeJob
    {
        private const string JobName = "combat-probe";
        private const string ResultPath = "artifacts/diagnostics/combat-timing.txt";

        [MenuItem("Tools/Diagnostics/Combat Probe (wiring + timing)")]
        public static void RunFromMenu()
        {
            var queued = EditorJobQueue.TryBegin(JobName, Work, out var error);
            Debug.Log("[CombatProbeJob] " + (queued ? "queued" : "refused: " + error));
        }

        private static EditorJobResult Work()
        {
            // Always do the static audit; it needs nothing running.
            var wiring = CombatWiringProbe.Run();

            if (!Application.isPlaying)
            {
                return EditorJobResult.Success(
                    "wiring audit written to " + CombatWiringProbe.ReportPath
                    + " (timing half needs play mode)");
            }

            var host = new GameObject("~CombatProbeHost") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(host);
            host.AddComponent<ProbeRunner>().Begin();

            return EditorJobResult.Success("timing probe started; results go to " + ResultPath
                + " (wiring audit already at " + CombatWiringProbe.ReportPath + ", length " + wiring.Length + ")");
        }

        /// <summary>Queues the same work as the menu item, for callers that are not the menu.</summary>
        public static void Queue()
        {
            var queued = EditorJobQueue.TryBegin(JobName, Work, out var error);
            Debug.Log("[CombatProbeJob] " + (queued ? "queued" : "refused: " + error));
        }

        private sealed class ProbeRunner : MonoBehaviour
        {
            public void Begin() => StartCoroutine(RunAndWrite());

            private IEnumerator RunAndWrite()
            {
                var report = new StringBuilder();
                report.AppendLine("Combat timing timeline");
                report.AppendLine("======================");
                report.AppendLine("Records where the damage lands inside the swing, which is the number needed to");
                report.AppendLine("place a hit window. See combat-wiring.txt for the static chain audit.");
                report.AppendLine();

                yield return CombatTimingProbe.Run(report, 900);

                report.AppendLine();
                report.AppendLine();
                report.AppendLine("Multi-attack capability");
                report.AppendLine("=======================");
                yield return MultiAttackProbe.Run(report);

                var absolute = Path.GetFullPath(ResultPath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? ".");
                File.WriteAllText(absolute, report.ToString());
                Debug.Log("[CombatProbeJob] wrote " + absolute + System.Environment.NewLine + report);

                Destroy(gameObject);
            }
        }
    }
}
