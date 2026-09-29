#if UNITY_EDITOR
// WorldProbeRunner.cs
// The MCP-facing entry point for world probes: QUEUE and return, never execute.
//
// An agent calls Start(probeName). That returns in milliseconds - so the MCP client cannot time out and
// cannot re-queue - and the probe runs later on EditorApplication.update via EditorJobQueue. The report
// is written to artifacts/probes/<probe>.txt, which the agent reads with local file tools.
//
// DO NOT add an MCP-callable method here that does the sampling itself. That is precisely the mistake
// this class exists to prevent: an unbounded scan in an MCP call gets re-executed ~10x and wedges the
// editor. Every question is a registered probe in WorldProbeCatalog with a declared sample budget.

using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Queues registered, bounded world probes. Never samples inline.</summary>
    public static class WorldProbeRunner
    {
        private const string ProbeDirRelative = "artifacts/probes";
        private const string MenuRoot = "Tools/World/Probes — ";

        /// <summary>Absolute directory the probe reports are written to.</summary>
        public static string ProbeDirectory => Path.Combine(ProjectRoot, ProbeDirRelative);

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        /// <summary>Absolute path of one probe's report.</summary>
        public static string ReportPath(string probeName) =>
            Path.Combine(ProbeDirectory, (probeName ?? "unknown") + ".txt");

        /// <summary>Queues a probe at its registered budget.</summary>
        public static bool Start(string probeName, out string error) =>
            Start(probeName, ResolveBudget(probeName), out error);

        /// <summary>Queues a probe with an explicit sample budget.</summary>
        public static bool Start(string probeName, int sampleBudget, out string error)
        {
            var name = probeName;
            var budget = Mathf.Max(1, sampleBudget);
            return EditorJobQueue.TryBegin(
                "probe:" + name,
                () => RunWithReport(name, budget),
                out error);
        }

        /// <summary>Registered budget for a probe, or a conservative default for an unknown name.</summary>
        public static int ResolveBudget(string probeName)
        {
            var probes = WorldProbeCatalog.Probes;
            for (var i = 0; i < probes.Length; i++)
            {
                if (string.Equals(probes[i].Name, probeName, StringComparison.Ordinal))
                    return probes[i].Budget;
            }

            return 20000;
        }

        private static EditorJobResult RunWithReport(string probeName, int sampleBudget)
        {
            var result = WorldProbeCatalog.Run(probeName, sampleBudget);
            WriteReport(probeName, sampleBudget, result);
            return result;
        }

        /// <summary>Writes the report last, so a reader never sees a partially written probe.</summary>
        private static void WriteReport(string probeName, int sampleBudget, EditorJobResult result)
        {
            try
            {
                Directory.CreateDirectory(ProbeDirectory);
                var builder = new System.Text.StringBuilder();
                builder.AppendLine("probe=" + probeName);
                builder.AppendLine("sampleBudget=" + sampleBudget);
                builder.AppendLine("ok=" + result.Ok);
                builder.AppendLine("error=" + (result.Error ?? string.Empty));
                builder.AppendLine("--- report ---");
                builder.AppendLine(result.Details ?? string.Empty);
                File.WriteAllText(
                    ReportPath(probeName), builder.ToString(), new System.Text.UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[WorldProbe] could not write report: " + exception.Message);
            }
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuRoot + "List", priority = 70)]
        private static void MenuList() => Queue(WorldProbeCatalog.ListProbe);

        [MenuItem(MenuRoot + "Terrain Summary", priority = 71)]
        private static void MenuTerrainSummary() =>
            Queue(WorldProbeCatalog.TerrainSummaryProbe);

        [MenuItem(MenuRoot + "Shoreline (west edge)", priority = 72)]
        private static void MenuShoreline() =>
            Queue(WorldProbeCatalog.ShorelineProbe);

        [MenuItem(MenuRoot + "Paint Blend (transition shape)", priority = 73)]
        private static void MenuPaintBlend() =>
            Queue(WorldProbeCatalog.PaintBlendProbe);

        [MenuItem(MenuRoot + "MicroSplat Per-Texture Settings", priority = 74)]
        private static void MenuMicroSplatPerTex() =>
            Queue(WorldProbeCatalog.MicroSplatPerTexProbe);

        [MenuItem(MenuRoot + "Surface Sweep (boundary vs alpha)", priority = 75)]
        private static void MenuSurfaceSweep() =>
            Queue(WorldProbeCatalog.SurfaceSweepProbe);

        [MenuItem(MenuRoot + "World Session Load (did it start, what is left)", priority = 76)]
        private static void MenuWorldSessionLoad() =>
            Queue(WorldProbeCatalog.WorldSessionLoadProbe);

        [MenuItem(MenuRoot + "Terrain Collider Audit (MeshCollider-on-terrain spam)", priority = 77)]
        private static void MenuTerrainColliderAudit() =>
            Queue(WorldProbeCatalog.TerrainColliderAuditProbe);

        private static void Queue(string probeName)
        {
            if (Start(probeName, out var error))
                Debug.Log("[WorldProbe] queued '" + probeName + "'.");
            else
                Debug.LogError("[WorldProbe] " + error);
        }

        /// <summary>
        ///     Queues any registered probe and returns a status string in one call.
        ///     <para>
        ///     Exists because the <c>Start</c> overloads take an <c>out string</c>, which cannot be marshalled
        ///     by the reflection tool, and running a probe inline would violate the no-real-work-in-an-MCP-call
        ///     rule. This queues and returns immediately; read the answer from
        ///     <c>artifacts/probes/&lt;probe&gt;.txt</c>.
        ///     </para>
        /// </summary>
        public static string QueueProbe(string probeName) => QueueWithStatus(probeName);

        private static string QueueWithStatus(string probeName)
        {
            var budget = ResolveBudget(probeName);
            if (Start(probeName, budget, out var error))
                return "QUEUED '" + probeName + "' budget=" + budget + " -> " + ReportPath(probeName);
            return "REFUSED: " + error;
        }
    }
}
#endif
