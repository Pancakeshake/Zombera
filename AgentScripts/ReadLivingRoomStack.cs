// Reads the stack of living-room prefabs the user placed in the active scene, so their FAMILY grouping can be
// read off the arrangement rather than guessed from sizes.
//
// WHY THE SCENE AND NOT THE FOLDER. Which sofas are armchairs, which are two-seaters and which are modular corner
// units is a judgement about what the models ARE, and the folder says nothing about it: every one of the 58 is
// called "SofaNN Variant" and their measured runs alone do not separate a wide armchair from a narrow two-seater.
// The user has grouped them by hand and said where the groups start, so the scene is the only source of truth.
//
// Read-only. Writes artifacts/livingroom-stack.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ReadLivingRoomStack
{
    private static readonly string[] FamilyWords =
    {
        "armchair", "seater", "ottoman", "modular", "sofa", "chair", "pouf", "bench",
    };

    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        var sb = new StringBuilder(16384);

        sb.AppendLine($"scene '{scene.name}' path='{scene.path}' rootCount={scene.rootCount}");

        var roots = scene.GetRootGameObjects();
        foreach (var root in roots)
        {
            var lower = root.name.ToLowerInvariant();
            var interesting = false;
            foreach (var word in FamilyWords)
                if (lower.Contains(word)) { interesting = true; break; }

            if (!interesting) continue;

            sb.AppendLine($"ROOT '{root.name}' at y={root.transform.position.y:F2} " +
                          $"children={root.transform.childCount}");

            for (var i = 0; i < root.transform.childCount && i < 80; i++)
            {
                var child = root.transform.GetChild(i);
                var prefab = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
                var source = prefab != null ? prefab.name : "(no prefab)";
                sb.AppendLine($"    [{i,2}] '{child.name}'  <- {source}  y={child.transform.position.y:F2}");
            }
        }

        // Anything else in the scene that carries a living-room prefab, found the other way round: by walking
        // every root's whole tree and reporting the prefab asset each instance came from.
        sb.AppendLine();
        sb.AppendLine("all instances of living-room prefabs in the scene:");

        var bySource = new Dictionary<string, List<string>>();
        foreach (var root in roots)
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var prefab = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
            if (prefab == null) continue;

            var path = AssetDatabase.GetAssetPath(prefab);
            if (path == null || !path.Contains("Props_Per_Room/LivingRoom")) continue;

            var key = System.IO.Path.GetFileNameWithoutExtension(path);
            if (!bySource.TryGetValue(key, out var list))
            {
                list = new List<string>();
                bySource[key] = list;
            }

            list.Add($"{root.name}/{t.name}@y{t.position.y:F2}");
        }

        foreach (var pair in bySource)
            sb.AppendLine($"  {pair.Key,-26} {pair.Value.Count,2} instance(s)  {string.Join(" | ", pair.Value)}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/livingroom-stack.txt", sb.ToString());
        return $"wrote artifacts/livingroom-stack.txt ({sb.Length} chars, {bySource.Count} distinct prefabs)";
    }
}
