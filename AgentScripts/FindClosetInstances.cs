// Finds every closet prefab instance loaded anywhere in the Editor, and says which scene and parent it sits under.
//
// The grid scan came back with two instances where it previously found fifty-one, which means the rest are either
// in a scene that is not the studio, or nested under something the scan's outermost-root filter skips. This reports
// which, before anything is renamed.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FindClosetInstances
{
    private static readonly string[] Kinds = { "Wardrobe_", "Cupboard_", "Shelf_" };

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        sb.AppendLine("== OPEN SCENES ==");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);

            // A SCENE IN THE LIST IS NOT NECESSARILY LOADED, and asking an unloaded one for its roots THROWS
            // rather than returning empty.
            var roots = scene.isLoaded ? scene.GetRootGameObjects().Length : -1;
            sb.AppendLine($"  [{i}] '{scene.name}' path='{scene.path}' " +
                          $"rootObjects={roots} loaded={scene.isLoaded}");
        }

        sb.AppendLine();
        sb.AppendLine("== CLOSET PREFAB INSTANCES, ANYWHERE ==");

        // DEDUPED BY SOURCE PREFAB: the question is which prefabs are present and how many times, not which
        // transforms happen to carry a renderer.
        var counts = new Dictionary<string, int>(64);
        var active = new HashSet<string>(64);
        var where = new Dictionary<string, string>(64);
        var total = 0;

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;

            foreach (var root in scene.GetRootGameObjects())
                Walk(root.transform, scene.name, counts, active, where, ref total);
        }

        sb.AppendLine($"total closet instances found: {total}");
        sb.AppendLine();

        var names = new List<string>(counts.Keys);
        names.Sort(System.StringComparer.Ordinal);
        foreach (var name in names)
            sb.AppendLine($"  {name,-40} x{counts[name],-3} active={active.Contains(name),-5} e.g. {where[name]}");

        // ── EVERY PREFAB IN THE FOLDER, so absent ones are visible as absent ──────────────────────────────
        sb.AppendLine();
        sb.AppendLine("== IN THE FOLDER BUT NOT PLACED ==");
        var placedNames = new HashSet<string>(names);
        var missing = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab",
                     new[] { "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var file = Path.GetFileNameWithoutExtension(path);
            if (!IsCloset(file) || placedNames.Contains(file))
                continue;

            missing++;
        }

        sb.AppendLine($"  {missing} of {counts.Count + missing} closet prefab(s) are not placed anywhere");

        return sb.ToString();
    }

    private static void Walk(Transform t, string sceneName, Dictionary<string, int> counts,
        HashSet<string> active, Dictionary<string, string> where, ref int total)
    {
        var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
        var path = source == null ? null : AssetDatabase.GetAssetPath(source);
        if (path != null)
        {
            var file = Path.GetFileNameWithoutExtension(path);
            if (IsCloset(file))
            {
                counts.TryGetValue(file, out var n);
                counts[file] = n + 1;
                total++;
                if (t.gameObject.activeInHierarchy)
                    active.Add(file);
                where[file] = $"{sceneName} :: {PathOf(t)}";
            }
        }

        for (var i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), sceneName, counts, active, where, ref total);
    }

    private static string PathOf(Transform t)
    {
        var text = t.name;
        var walk = t.parent;
        var depth = 0;
        while (walk != null && depth < 4)
        {
            text = walk.name + "/" + text;
            walk = walk.parent;
            depth++;
        }

        return text;
    }

    private static bool IsCloset(string name)
    {
        foreach (var kind in Kinds)
            if (name.StartsWith(kind, System.StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }
}
