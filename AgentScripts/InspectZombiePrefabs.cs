// Report what each Zombie_* prefab's SkinnedMeshRenderer actually renders: mesh source, material, and the
// material's key surface settings. Read-only.
//
// WHY THIS EXISTS. "The retopology is in Unity" and "the retopology is what the prefabs draw" are different
// claims, and this project has already had an asset published, verified and then found referenced by nothing.
// A prefab can hold the new mesh under a renderer that is disabled, hold the old mesh entirely, or point at
// a stale material - and every one of those reads as success from the publishing side.
//
// Entry point: InspectZombiePrefabs.Report
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class InspectZombiePrefabs
    {
        internal static string Report()
        {
            var log = new StringBuilder();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/01_Game/04_Zombies" });
            var seen = new HashSet<string>();

            foreach (var guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string name = Path.GetFileNameWithoutExtension(path);
                if (!name.StartsWith("Zombie_") || !seen.Add(path)) continue;

                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null) { log.AppendLine($"{name}: could not load"); continue; }

                log.AppendLine($"== {name}   ({path})");
                var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (renderers.Length == 0) log.AppendLine("    no SkinnedMeshRenderer");

                foreach (var r in renderers)
                {
                    var mesh = r.sharedMesh;
                    string meshSrc = "null";
                    if (mesh != null)
                    {
                        string mp = AssetDatabase.GetAssetPath(mesh);
                        meshSrc = string.IsNullOrEmpty(mp) ? $"{mesh.name} (built-in/instance)" : mp;
                    }
                    var mats = new List<string>();
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null) { mats.Add("null"); continue; }
                        string mp = AssetDatabase.GetAssetPath(m);
                        var tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
                        mats.Add($"{Path.GetFileName(mp)}[_BaseMap={(tex != null ? tex.name : "null")}, " +
                                 $"Smooth={(m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness").ToString("0.###") : "-")}, " +
                                 $"SpecHigh={(m.HasProperty("_SpecularHighlights") ? m.GetFloat("_SpecularHighlights").ToString("0") : "-")}, " +
                                 $"Gloss={(m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") != null ? "yes" : "no")}]");
                    }
                    log.AppendLine($"    renderer '{r.name}' enabled={r.enabled} mesh={meshSrc}");
                    log.AppendLine($"        tris={(mesh != null ? mesh.triangles.Length / 3 : 0)}  " +
                                   $"bones={r.bones?.Length ?? 0}  rootBone={(r.rootBone != null ? r.rootBone.name : "null")}");
                    log.AppendLine($"        material(s): {string.Join(" | ", mats)}");
                }
            }

            log.AppendLine($"prefabs reported: {seen.Count}");
            return log.ToString();
        }
    }
}
