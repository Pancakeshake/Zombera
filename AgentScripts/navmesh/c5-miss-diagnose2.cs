// Read-only: which layer-7 colliders inside tile (0,1)'s padded bake bounds are NOT emitted by the registry path?
// Reads the service's private registry by reflection; emits nothing, changes nothing.
// Writes artifacts/navmesh-fix/c5-miss-diagnose2.txt.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.World;

public static class C5MissDiagnose2
{
    public static string Run()
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var root = Directory.GetParent(Application.dataPath).FullName;
        var bake = new Bounds(new Vector3(500f, 600f, 1500f), new Vector3(1032f, 1608f, 1032f));
        var service = Object.FindFirstObjectByType<StreamingNavMeshTileService>(FindObjectsInactive.Include);
        var registry = (IList)typeof(StreamingNavMeshTileService).GetField("_blockerRegistry", F).GetValue(service);
        var bins = (IDictionary)typeof(StreamingNavMeshTileService).GetField("_blockerRegistryBins", F).GetValue(service);

        IList bin = null; string binKey = "none";
        foreach (DictionaryEntry kv in bins)
        {
            var text = kv.Key.ToString().Replace(" ", "");
            if (text.Contains("(0,1)") || text == "0,1") { bin = (IList)kv.Value; binKey = text; break; }
        }

        var inBin = new HashSet<int>();
        FieldInfo colliderField = null; FieldInfo boundsField = null;
        if (registry.Count > 0)
        {
            var t = registry[0].GetType();
            foreach (var f in t.GetFields(F))
            {
                if (f.FieldType == typeof(Collider)) colliderField = f;
                if (f.FieldType == typeof(Bounds)) boundsField = f;
            }
        }

        if (bin != null)
            foreach (var index in bin)
            {
                var c = colliderField.GetValue(registry[(int)index]) as Collider;
                if (c != null) inBin.Add(c.GetInstanceID());
            }

        var sb = new StringBuilder();
        var hit = 0; var missing = 0;
        foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c == null || c.gameObject.layer != 7 || c.isTrigger) continue;
            if (!(c is BoxCollider box)) { if (!(c is MeshCollider)) continue; }
            var world = c is BoxCollider b ? Tf(new Bounds(b.center, b.size), c.transform.localToWorldMatrix)
                : Tf(((MeshCollider)c).sharedMesh.bounds, c.transform.localToWorldMatrix);
            if (!world.Intersects(bake)) continue;
            hit++;
            if (inBin.Contains(c.GetInstanceID())) continue;
            missing++;
            if (missing <= 12)
                sb.AppendLine("NOT-IN-BIN " + c.name + " parent=" + (c.transform.parent != null ? c.transform.parent.name : "-") + " pos=" + c.transform.position +
                              " min=" + world.min + " max=" + world.max + " active=" + c.gameObject.activeInHierarchy + " enabled=" + c.enabled + " type=" + c.GetType().Name);
        }

        var head = "binKey=" + binKey + " binCount=" + (bin != null ? bin.Count : -1) + " inBounds=" + hit + " notInBin=" + missing +
                   " entryHasBounds=" + (boundsField != null);
        sb.Insert(0, head + "\n");
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-miss-diagnose2.txt"), sb.ToString());
        return head;
    }

    private static Bounds Tf(Bounds local, Matrix4x4 m)
    {
        var e = local.extents; var ctr = local.center;
        var w = new Bounds(m.MultiplyPoint3x4(ctr - e), Vector3.zero);
        for (var x = -1; x <= 1; x += 2) for (var y = -1; y <= 1; y += 2) for (var z = -1; z <= 1; z += 2)
            w.Encapsulate(m.MultiplyPoint3x4(ctr + new Vector3(x * e.x, y * e.y, z * e.z)));
        return w;
    }
}
