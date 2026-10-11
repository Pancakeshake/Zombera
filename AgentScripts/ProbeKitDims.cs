using System.Text;
using UnityEditor;
using UnityEngine;

// Probe: what are the ACTUAL dimensions and pivots of the modular kit wall pieces?
//
// Interior walls are placed on a 3 m grid at the cell boundary, but nothing in the
// generator states the piece's thickness, its length, or where its pivot sits inside
// the mesh. Corner/T junctions can only be made seamless once those three numbers are
// known rather than inferred from WallInset = 0.049.
internal static class ProbeKitDims
{
    private const string Kit = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/";
    private static readonly string[] Parts = { "Wall.prefab", "Doorway.prefab", "Floor.prefab", "Half_Wall.prefab" };

    public static string Run()
    {
        var sb = new StringBuilder();
        foreach (var part in Parts)
            Dump(sb, Kit + part);
        return sb.ToString();
    }

    private static void Dump(StringBuilder sb, string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            sb.Append("MISSING ").Append(path).Append('\n');
            return;
        }

        sb.Append("=== ").Append(prefab.name).Append('\n');
        var foundAny = false;

        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = mf.sharedMesh;
            if (mesh == null) continue;
            foundAny = true;

            // Local bounds of the mesh, expressed in the PREFAB ROOT's space.
            var toRoot = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            var b = mesh.bounds;
            var c = toRoot.MultiplyPoint3x4(b.center);
            var e = b.extents;
            var ex = toRoot.MultiplyVector(new Vector3(e.x, 0f, 0f));
            var ey = toRoot.MultiplyVector(new Vector3(0f, e.y, 0f));
            var ez = toRoot.MultiplyVector(new Vector3(0f, 0f, e.z));
            var rootSpaceExtents = new Vector3(
                Mathf.Abs(ex.x) + Mathf.Abs(ey.x) + Mathf.Abs(ez.x),
                Mathf.Abs(ex.y) + Mathf.Abs(ey.y) + Mathf.Abs(ez.y),
                Mathf.Abs(ex.z) + Mathf.Abs(ey.z) + Mathf.Abs(ez.z));

            sb.Append("  node=").Append(Path(mf.transform, prefab.transform))
              .Append(" mesh=").Append(mesh.name)
              .Append(" verts=").Append(mesh.vertexCount).Append('\n');
            sb.Append("    localScale=").Append(mf.transform.localScale.ToString("F3"))
              .Append(" localPos=").Append(mf.transform.localPosition.ToString("F4"))
              .Append(" localRotEuler=").Append(mf.transform.localRotation.eulerAngles.ToString("F2")).Append('\n');
            sb.Append("    rootSpace center=").Append(c.ToString("F4"))
              .Append(" extents=").Append(rootSpaceExtents.ToString("F4"))
              .Append(" min=").Append((c - rootSpaceExtents).ToString("F4"))
              .Append(" max=").Append((c + rootSpaceExtents).ToString("F4")).Append('\n');
        }

        if (!foundAny) sb.Append("  (no MeshFilter)\n");

        foreach (var col in prefab.GetComponentsInChildren<Collider>(true))
        {
            if (col is MeshCollider) continue;
            var bc = col as BoxCollider;
            if (bc == null) continue;
            sb.Append("  collider ").Append(Path(col.transform, prefab.transform))
              .Append(" center=").Append(bc.center.ToString("F4"))
              .Append(" size=").Append(bc.size.ToString("F4")).Append('\n');
        }
    }

    private static string Path(Transform t, Transform root)
    {
        if (t == root) return "(root)";
        var s = t.name;
        while (t.parent != null && t.parent != root)
        {
            t = t.parent;
            s = t.name + "/" + s;
        }
        return s;
    }
}
