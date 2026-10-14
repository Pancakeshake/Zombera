// Lists every instance of a BEDROOM prop in every open scene, with the prefab it came from and where it sits.
//
// Used to find a prop the user has dropped into a scene by hand: an instance in a scene points back at the prefab
// it was made from, and that is the only place the connection exists — the prefab's own file is unchanged and the
// folder listing shows nothing new.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FindBedroomInstances
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/bedroom-instances.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        sb.AppendLine("== OPEN SCENES ==");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            sb.AppendLine($"  [{i}] '{scene.name}' loaded={scene.isLoaded} " +
                          $"roots={(scene.isLoaded ? scene.GetRootGameObjects().Length : -1)}");
        }

        sb.AppendLine();
        sb.AppendLine("== BEDROOM PROP INSTANCES ==");

        var total = 0;
        var byPrefab = new Dictionary<string, int>(64);

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;

            foreach (var root in scene.GetRootGameObjects())
                Walk(root.transform, scene.name, sb, byPrefab, ref total);
        }

        sb.AppendLine();
        sb.AppendLine($"total instances: {total}");
        foreach (var pair in byPrefab)
            sb.AppendLine($"  {pair.Key,-44} x{pair.Value}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static void Walk(Transform t, string sceneName, StringBuilder sb, Dictionary<string, int> byPrefab,
        ref int total)
    {
        var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
        var path = source == null ? null : AssetDatabase.GetAssetPath(source);

        if (path != null && path.StartsWith(Folder, System.StringComparison.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            total++;
            byPrefab.TryGetValue(name, out var n);
            byPrefab[name] = n + 1;

            sb.AppendLine($"  [{sceneName}] {t.name,-32} <- {name,-40} " +
                          $"pos ({t.position.x:F2},{t.position.y:F2},{t.position.z:F2}) " +
                          $"parent '{t.parent?.name ?? "<root>"}'");

            // A prefab instance placed by hand is not inside the tool's room folder, so the parent chain says
            // whether this was dropped loose into the scene or is part of an authored room layout.
        }

        for (var i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), sceneName, sb, byPrefab, ref total);
    }
}
