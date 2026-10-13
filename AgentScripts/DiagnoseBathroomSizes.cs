using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace AgentScripts
{
    /// <summary>
    /// Tallies the actual XZ rectangle of every Bathroom RoomVolume across the generated buildings, so the
    /// layout prefabs can be authored for the shapes the generator really produces rather than assumed ones.
    /// </summary>
    public static class DiagnoseBathroomSizes
    {
        private const string Root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

        public static void Run()
        {
            var sb = new StringBuilder();
            var counts = new Dictionary<string, int>();
            var samples = new List<string>();
            var total = 0;

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                foreach (var volume in prefab.GetComponentsInChildren<RoomVolume>(true))
                {
                    if (!string.Equals(volume.roomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                        continue;

                    var size = volume.boundsMax - volume.boundsMin;
                    var cellsX = Mathf.RoundToInt(size.x / 3f);
                    var cellsZ = Mathf.RoundToInt(size.z / 3f);
                    var key = $"{size.x:F1} x {size.z:F1} m  ({cellsX}x{cellsZ} cells)";

                    counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
                    total++;

                    if (samples.Count < 40)
                        samples.Add($"  {System.IO.Path.GetFileNameWithoutExtension(path)} L{volume.floorIndex} " +
                                    $"-> {size.x:F2} x {size.z:F2} m  square={Mathf.Abs(size.x - size.z) <= 0.01f}");
                }
            }

            sb.AppendLine($"BATHROOM ROOM-VOLUME SHAPES across generated buildings ({total} total)");
            sb.AppendLine();

            var sorted = new List<KeyValuePair<string, int>>(counts);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            foreach (var kv in sorted)
                sb.AppendLine($"  {kv.Key,-28} x{kv.Value}");

            sb.AppendLine();
            sb.AppendLine("samples:");
            foreach (var s in samples)
                sb.AppendLine(s);

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "bathroom-sizes.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[DiagnoseBathroomSizes] wrote " + outPath + " (" + total + " bathrooms)");
        }
    }
}
