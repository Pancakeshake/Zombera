using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Data;

namespace AgentScripts
{
    /// <summary>
    /// Measures the rooms the generator actually produces — the grid the arrangements have to fit into — plus
    /// what the existing RoomVolume components report. A layout prefab can only be placed if this says the
    /// rooms are big enough.
    /// </summary>
    public static class InspectRoomSizes
    {
        private const string Root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

        public static void Run()
        {
            var sb = new StringBuilder();

            var paths = new List<string>();
            foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (p.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase)) paths.Add(p);
            }

            paths.Sort(System.StringComparer.OrdinalIgnoreCase);

            var sizeCounts = new Dictionary<string, int>();
            var typeCounts = new Dictionary<string, int>();
            var samplesShown = 0;

            foreach (var path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                var volumes = prefab.GetComponentsInChildren<RoomVolume>(true);
                if (volumes.Length == 0) continue;

                if (samplesShown++ < 4)
                    sb.AppendLine("=== " + System.IO.Path.GetFileName(path) + " (" + volumes.Length + " rooms) ===");

                foreach (var v in volumes)
                {
                    var size = v.boundsMax - v.boundsMin;
                    var key = size.x.ToString("F1") + " x " + size.z.ToString("F1");
                    sizeCounts[key] = sizeCounts.TryGetValue(key, out var n) ? n + 1 : 1;

                    var t = v.roomName ?? "(unnamed)";
                    typeCounts[t] = typeCounts.TryGetValue(t, out var m) ? m + 1 : 1;

                    if (samplesShown <= 4)
                        sb.AppendLine("    " + t.PadRight(16) + " size=" + key
                                      + "  min=" + v.boundsMin.ToString("F1")
                                      + "  max=" + v.boundsMax.ToString("F1"));
                }
            }

            sb.AppendLine();
            sb.AppendLine("=== ROOM SIZES across all 26 buildings (interior XZ) ===");
            foreach (var kv in SortedDesc(sizeCounts))
                sb.AppendLine("  " + kv.Key.PadRight(16) + " x" + kv.Value);

            sb.AppendLine();
            sb.AppendLine("=== ROOM NAMES (maps to RoomType for prop lookup) ===");
            foreach (var kv in SortedDesc(typeCounts))
                sb.AppendLine("  " + kv.Key.PadRight(20) + " x" + kv.Value);

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "room-sizes.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[InspectRoomSizes] wrote " + outPath);
        }

        private static List<KeyValuePair<string, int>> SortedDesc(Dictionary<string, int> d)
        {
            var list = new List<KeyValuePair<string, int>>(d);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            return list;
        }
    }
}
