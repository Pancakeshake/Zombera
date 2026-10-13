using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Dumps the instanced bounds of the specific bathroom fixtures the layout builder references, so every
    /// hard-coded offset is traceable to a measurement rather than guessed.
    /// </summary>
    public static class DumpChosenFixtures
    {
        private const string Root = "Assets/02_Shared/Prefabs/Props/Bathroom";

        public static void Run()
        {
            var chosen = new[]
            {
                "BathroomVanity03", "BathroomVanity05", "WashBasin03", "WashBasin05",
                "Toilet01", "BathTub03", "BathTub06",
                "ShowerSystem01", "ShowerSystem02", "ShowerSystem03", "ShowerSystem04",
                "TowelHanger03", "TowelHanger04", "TissueHanger01",
            };

            var sb = new StringBuilder();
            sb.AppendLine("CHOSEN FIXTURES - instanced bounds, pivot at origin, no rotation");
            sb.AppendLine("Use min to compute the offset that puts a fixture's BACK EDGE on a wall face");
            sb.AppendLine("and again to compute the Y offset that puts its BASE at floor level.");
            sb.AppendLine();

            var holder = new GameObject("__DumpChosenFixtures");
            holder.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                foreach (var name in chosen)
                {
                    var path = Root + "/" + name + ".prefab";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) { sb.AppendLine(name.PadRight(20) + " MISSING"); continue; }

                    var inst = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, holder.transform);
                    var rs = inst.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0) { sb.AppendLine(name.PadRight(20) + " NO RENDERERS"); Object.DestroyImmediate(inst); continue; }

                    var b = rs[0].bounds;
                    for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

                    var farFromOrigin = Mathf.Abs(b.center.x) > 2f || Mathf.Abs(b.center.z) > 2f;

                    sb.AppendLine(name.PadRight(20)
                                  + " min=" + F(b.min) + " max=" + F(b.max)
                                  + "  size=" + F(b.size)
                                  + (farFromOrigin ? "   <<< GEOMETRY FAR FROM ORIGIN - DO NOT USE" : string.Empty));

                    Object.DestroyImmediate(inst);
                }
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "chosen-fixtures.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[DumpChosenFixtures] wrote " + outPath);
        }

        private static string F(Vector3 v) =>
            "(" + v.x.ToString("F2") + ", " + v.y.ToString("F2") + ", " + v.z.ToString("F2") + ")";
    }
}
