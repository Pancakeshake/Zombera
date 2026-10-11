using System;
using System.Text;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Proves whether the assemblies actually contain the new door/window types. A missing type surfaces as a
    /// Roslyn CS0246 at compile time, which is a definitive answer that no DLL timestamp can give.
    /// </summary>
    public static class ProbeTypes
    {
        /// <summary>
        ///     Forces one AssetDatabase rescan. Needed because the editor's own file watcher has been
        ///     observed to stop noticing script edits entirely after a failed compile, which leaves the
        ///     pipeline compiling a stale copy of a file that is already fixed on disk.
        /// </summary>
        public static void ForceRefresh()
        {
            var before = DateTime.UtcNow;
            UnityEditor.AssetDatabase.Refresh(UnityEditor.ImportAssetOptions.ForceUpdate);
            Debug.Log("[ProbeTypes] ForceRefresh completed in "
                      + (DateTime.UtcNow - before).TotalMilliseconds.ToString("F0") + " ms");
        }

        public static void Run()
        {
            var sb = new StringBuilder();
            sb.AppendLine("editor utc: " + DateTime.UtcNow.ToString("O"));

            Probe(sb, "Zombera.BuildingSystem.DoorController");
            Probe(sb, "Zombera.BuildingSystem.DoorBlocker");
            Probe(sb, "Zombera.BuildingSystem.DoorHealth");
            Probe(sb, "Zombera.BuildingSystem.DoorInteractor");
            Probe(sb, "Zombera.BuildingSystem.BreakableWindow");
            Probe(sb, "Zombera.BuildingSystem.BreakableWindowSettings");
            Probe(sb, "Zombera.BuildingSystem.BreakableWindowConfig");
            Probe(sb, "Zombera.BuildingSystem.ThirdPartyDoorBridge");

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-types.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[ProbeTypes] wrote " + outPath);
        }

        private static void Probe(StringBuilder sb, string fullName)
        {
            var type = FindType(fullName);
            sb.Append(fullName).Append(" -> ");

            if (type == null)
            {
                sb.AppendLine("ABSENT");
                return;
            }

            sb.Append("present, assembly=").Append(type.Assembly.GetName().Name).AppendLine();
        }

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName);
                if (type != null) return type;
            }

            return null;
        }
    }
}
