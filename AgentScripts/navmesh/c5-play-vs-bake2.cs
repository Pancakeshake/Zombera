// Read-only, play mode: all colliders by layer and stem; what stands at a house the World_Gen bake knows about; NavMesh there.
// Writes artifacts/navmesh-fix/c5-play-vs-bake2.txt.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

public static class C5PlayVsBake2
{
    private static readonly Vector3 House = new(1017.5f, 130.39f, 1586.92f);

    public static string Run()
    {
        var byLayer = new Dictionary<string, int>();
        var near = new List<string>();
        var nearCount = 0;
        foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c == null) continue;
            Bump(byLayer, LayerMask.LayerToName(c.gameObject.layer) + "/" + Stem(c.name) + ":" + c.GetType().Name + (c.isTrigger ? ":trigger" : ""));
            var p = c.transform.position;
            if (Mathf.Abs(p.x - House.x) > 40f || Mathf.Abs(p.z - House.z) > 40f) continue;
            nearCount++;
            if (near.Count < 25) near.Add(c.name + " layer=" + LayerMask.LayerToName(c.gameObject.layer) + " active=" + c.gameObject.activeInHierarchy + " pos=" + p);
        }

        var renderersNear = new Dictionary<string, int>();
        var houseIds = 0;
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t == null) continue;
            if (t.name.StartsWith("PlanEdge")) Bump(renderersNear, "ALL-PlanEdge");
            if (t.name.IndexOf("House", System.StringComparison.OrdinalIgnoreCase) >= 0) houseIds++;
            var p = t.position;
            if (Mathf.Abs(p.x - House.x) > 40f || Mathf.Abs(p.z - House.z) > 40f) continue;
            Bump(renderersNear, Stem(t.name));
        }

        var sb = new StringBuilder();
        sb.AppendLine("nearColliders=" + nearCount + " namedHouse=" + houseIds);
        Dump(sb, "byLayerStem", byLayer, 40);
        sb.AppendLine("--- colliders within 40 m of the house");
        foreach (var n in near) sb.AppendLine(n);
        Dump(sb, "transforms within 40 m", renderersNear, 25);
        var hit = NavMesh.SamplePosition(House, out var nh, 3f, NavMesh.AllAreas);
        sb.AppendLine("sample house centre 3m hit=" + hit + (hit ? " at " + nh.position : ""));
        var root = Directory.GetParent(Application.dataPath).FullName;
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-play-vs-bake2.txt"), sb.ToString());
        return "ok";
    }

    private static void Bump(Dictionary<string, int> d, string k) { d.TryGetValue(k, out var n); d[k] = n + 1; }

    private static void Dump(StringBuilder sb, string title, Dictionary<string, int> d, int top)
    {
        sb.AppendLine("--- " + title + " (" + d.Count + ")");
        foreach (var kv in d.OrderByDescending(kv => kv.Value).Take(top)) sb.AppendLine(kv.Value + " " + kv.Key);
    }

    private static string Stem(string name)
    {
        var cut = name.IndexOfAny(new[] { '_', ' ', '(' });
        return cut > 0 ? name.Substring(0, cut) : name;
    }
}
