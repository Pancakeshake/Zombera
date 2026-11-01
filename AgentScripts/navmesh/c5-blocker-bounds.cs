// Read-only, queued: dump every layer-7 non-trigger collider's computed world AABB, active or not, so an offline gate can tell ground lost to a real
// blocker from ground that disagrees with the terrain. Writes artifacts/navmesh-fix/blocker-bounds-<scene>.csv: minX,minZ,maxX,maxZ,minY,maxY,name.
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class C5BlockerBounds
{
    public static string Queue()
    {
        if (EditorJobQueue.TryBegin("navmesh: blocker bounds", Run, out var error))
            return "QUEUED 'navmesh: blocker bounds' -> " + EditorJobQueue.StatusPath;
        return "REFUSED: " + error;
    }

    public static EditorJobResult Run()
    {
        var sb = new StringBuilder("minX,minZ,maxX,maxZ,minY,maxY,name\n");
        var count = 0;
        foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c == null || c.gameObject.layer != 7 || c.isTrigger) continue;
            Bounds local;
            if (c is BoxCollider box) local = new Bounds(box.center, box.size);
            else if (c is MeshCollider mesh && mesh.sharedMesh != null) local = mesh.sharedMesh.bounds;
            else continue;
            var w = World(local, c.transform.localToWorldMatrix);
            sb.Append(w.min.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(w.min.z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(w.max.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(w.max.z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
              .Append(',').Append(w.min.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(w.max.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(c.name.Replace(',', '_')).Append('\n');
            count++;
        }

        var root = Directory.GetParent(Application.dataPath).FullName;
        var path = Path.Combine(root, "artifacts", "navmesh-fix", "blocker-bounds-" + SceneManager.GetActiveScene().name + ".csv");
        File.WriteAllText(path, sb.ToString());
        return EditorJobResult.Success("colliders=" + count + " path=" + path);
    }

    private static Bounds World(Bounds local, Matrix4x4 m)
    {
        var e = local.extents; var ctr = local.center;
        var w = new Bounds(m.MultiplyPoint3x4(ctr - e), Vector3.zero);
        for (var x = -1; x <= 1; x += 2) for (var y = -1; y <= 1; y += 2) for (var z = -1; z <= 1; z += 2)
            w.Encapsulate(m.MultiplyPoint3x4(ctr + new Vector3(x * e.x, y * e.y, z * e.z)));
        return w;
    }
}
