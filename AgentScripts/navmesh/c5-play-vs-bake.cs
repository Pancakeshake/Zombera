// Read-only, play mode: what layer-7 colliders does the PLAY scene hold, grouped by root under WorldBuilder and by name stem?
// Compared with the World_Gen scene the tile cache was baked from (252,843 registry colliders).
// Writes artifacts/navmesh-fix/c5-play-vs-bake.txt.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class C5PlayVsBake
{
    public static string Run()
    {
        var byRoot = new Dictionary<string, int>();
        var byStem = new Dictionary<string, int>();
        var byTile = new Dictionary<string, int>();
        var total = 0;
        foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c == null || c.gameObject.layer != 7 || c.isTrigger) continue;
            total++;
            Bump(byRoot, c.gameObject.scene.name + "/" + RootPath(c.transform));
            Bump(byStem, Stem(c.name) + ":" + c.GetType().Name);
            var p = c.transform.position;
            Bump(byTile, "(" + Mathf.FloorToInt(p.x / 1000f) + "," + Mathf.FloorToInt(p.z / 1000f) + ")");
        }

        var sb = new StringBuilder();
        sb.AppendLine("total=" + total + " isPlaying=" + Application.isPlaying);
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            sb.AppendLine("scene " + s.name + " path=" + s.path + " loaded=" + s.isLoaded + " roots=" + s.rootCount);
        }
        Dump(sb, "byRoot", byRoot, 30);
        Dump(sb, "byStem", byStem, 30);
        Dump(sb, "byTile", byTile, 200);
        var root = Directory.GetParent(Application.dataPath).FullName;
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-play-vs-bake.txt"), sb.ToString());
        return "total=" + total + " roots=" + byRoot.Count + " stems=" + byStem.Count;
    }

    private static void Bump(Dictionary<string, int> d, string k) { d.TryGetValue(k, out var n); d[k] = n + 1; }

    private static void Dump(StringBuilder sb, string title, Dictionary<string, int> d, int top)
    {
        sb.AppendLine("--- " + title + " (" + d.Count + ")");
        foreach (var kv in d.OrderByDescending(kv => kv.Value).Take(top)) sb.AppendLine(kv.Value + " " + kv.Key);
    }

    private static string RootPath(Transform t)
    {
        var chain = new List<string>();
        for (; t != null; t = t.parent) chain.Add(t.name);
        chain.Reverse();
        return string.Join("/", chain.Take(2));
    }

    private static string Stem(string name)
    {
        var cut = name.IndexOfAny(new[] { '_', ' ', '(' });
        return cut > 0 ? name.Substring(0, cut) : name;
    }
}
