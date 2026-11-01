// Read-only diagnosis of the c5b parity miss on tile (0,1): the world build baked 12,581 sources, the post-build bake 12,577.
// Lists layer-7 colliders near that tile's padded bake bounds whose MESH AABB (what the registry bins and tests) and
// COLLIDER AABB (nearest stand-in for what the pipeline's physics query saw) disagree about intersecting the bounds.
// Also compares the triangle counts of the snapshot tile file and the current one.
// Writes artifacts/navmesh-fix/c5-miss-diagnose.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

public static class C5MissDiagnose
{
    public static string Run()
    {
        var root = Directory.GetParent(Application.dataPath).FullName;
        var bake = new Bounds(new Vector3(500f, 600f, 1500f), new Vector3(1032f, 1608f, 1032f));
        var sb = new StringBuilder();
        var total = 0; var meshOnly = 0; var colliderOnly = 0; var both = 0; var disabled = 0;

        foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c == null || c.gameObject.layer != 7 || c.isTrigger) continue;
            total++;
            var filter = c.GetComponent<MeshFilter>();
            var hasMesh = filter != null && filter.sharedMesh != null;
            var meshHit = hasMesh && World(filter.sharedMesh.bounds, c.transform.localToWorldMatrix).Intersects(bake);
            var colliderHit = TryColliderBounds(c, out var cb) && cb.Intersects(bake);
            if (!hasMesh) meshHit = colliderHit;
            if (meshHit && colliderHit) both++;
            if (meshHit && colliderHit && !c.enabled) disabled++;
            if (meshHit == colliderHit) continue;
            if (meshHit) meshOnly++; else colliderOnly++;
            if (meshOnly + colliderOnly <= 40)
                sb.AppendLine((meshHit ? "MESH-ONLY " : "COLLIDER-ONLY ") + Path(c.transform) + " pos=" + c.transform.position +
                              " active=" + c.gameObject.activeInHierarchy + " enabled=" + c.enabled + " type=" + c.GetType().Name);
        }

        var a = TileTris("Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles/tile_0_1_a0_6a1f04f9.asset");
        var head = "layer7=" + total + " bothHit=" + both + " bothHitDisabled=" + disabled + " meshOnly=" + meshOnly +
                   " colliderOnly=" + colliderOnly + " currentFileTris=" + a;
        sb.Insert(0, head + "\n");
        File.WriteAllText(System.IO.Path.Combine(root, "artifacts", "navmesh-fix", "c5-miss-diagnose.txt"), sb.ToString());
        return head;
    }

    private static int TileTris(string assetPath)
    {
        var baseTris = NavMesh.CalculateTriangulation().indices.Length / 3;
        var data = AssetDatabase.LoadAssetAtPath<NavMeshData>(assetPath);
        if (data == null) return -1;
        var instance = NavMesh.AddNavMeshData(data, new Vector3(0f, 20000f, 0f), Quaternion.identity);
        var tris = NavMesh.CalculateTriangulation().indices.Length / 3 - baseTris;
        NavMesh.RemoveNavMeshData(instance);
        return tris;
    }

    private static bool TryColliderBounds(Collider c, out Bounds b)
    {
        b = default;
        if (c is BoxCollider box) { b = World(new Bounds(box.center, box.size), c.transform.localToWorldMatrix); return true; }
        if (c is MeshCollider mc && mc.sharedMesh != null) { b = World(mc.sharedMesh.bounds, c.transform.localToWorldMatrix); return true; }
        return false;
    }

    private static Bounds World(Bounds local, Matrix4x4 m)
    {
        var e = local.extents; var ctr = local.center;
        var first = m.MultiplyPoint3x4(ctr + new Vector3(-e.x, -e.y, -e.z));
        var w = new Bounds(first, Vector3.zero);
        for (var x = -1; x <= 1; x += 2) for (var y = -1; y <= 1; y += 2) for (var z = -1; z <= 1; z += 2)
            w.Encapsulate(m.MultiplyPoint3x4(ctr + new Vector3(x * e.x, y * e.y, z * e.z)));
        return w;
    }

    private static string Path(Transform t)
    {
        var s = t.name;
        for (var depth = 0; t.parent != null && depth < 3; depth++) { t = t.parent; s = t.name + "/" + s; }
        return s;
    }
}
