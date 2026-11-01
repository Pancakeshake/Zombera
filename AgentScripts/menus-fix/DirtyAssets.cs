using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Slot helper: lists project assets carrying a dirty flag, one line per path, into artifacts/menus.
// After compares against the Before list and names only what is new. Reads assets, writes only those lists.
public static class DirtyAssets
{
    public static string Before()
    {
        var paths = Collect();
        File.WriteAllLines(ListPath("dirty-before.txt"), paths);
        return "dirtyPaths=" + paths.Count + " written to dirty-before.txt";
    }

    public static string After()
    {
        var paths = Collect();
        File.WriteAllLines(ListPath("dirty-after.txt"), paths);
        var known = new HashSet<string>(File.ReadAllLines(ListPath("dirty-before.txt")));
        var added = paths.FindAll(path => !known.Contains(path));
        return "dirtyPaths=" + paths.Count + " new=" + added.Count + " " + string.Join(" | ", added);
    }

    private static List<string> Collect()
    {
        var all = Resources.FindObjectsOfTypeAll<Object>();
        var paths = new SortedSet<string>();
        for (var i = 0; i < all.Length; i++)
        {
            var item = all[i];
            if (item == null || !EditorUtility.IsPersistent(item) || !EditorUtility.IsDirty(item)) continue;
            var path = AssetDatabase.GetAssetPath(item);
            if (path.StartsWith("Assets/") || path.StartsWith("Packages/")) paths.Add(path);
        }

        return new List<string>(paths);
    }

    private static string ListPath(string name)
    {
        var folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "menus"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }
}
