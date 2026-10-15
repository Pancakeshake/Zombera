// Checks that a PROXY prefab and its combined mesh asset are intact on disk.
//
// The proxy's whole geometry lives in ONE mesh asset beside the prefab (…_ProxyMeshes.asset), written by
// StreamedCityProxyGeometryHelper.WriteMeshAsset. That method ends with
// AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate) — a full forced reimport, measured at
// 1267 ms of a 1296 ms step — which may be redundant on top of CreateAsset and DeleteAsset.
//
// Removing it is only safe if the mesh asset still lands on disk with its data, is still found by the
// prefab's MeshFilter, and still has one submesh per material on the renderer. That is what this measures.
//
// Run BEFORE and AFTER the change; every line must match.
//
// Read-only. Writes artifacts/proxy-integrity.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeProxyIntegrity
{
    private const string ProxyRoot = "Assets/02_Shared/Proxies/Buildings_Complete";

    public static string Run()
    {
        var path = NewestProxy();
        if (path == null)
            return "no proxy prefab under " + ProxyRoot;

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return "proxy prefab did not load: " + path;

        var expectedMeshAsset = path[..^".prefab".Length] + "_ProxyMeshes.asset";

        var sb = new StringBuilder(2048);
        sb.AppendLine("proxy prefab   : " + path);
        sb.AppendLine("expected mesh  : " + expectedMeshAsset);
        sb.AppendLine($"mesh asset exists on disk : {File.Exists(expectedMeshAsset)}");
        sb.AppendLine();

        var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
        var nullMesh = 0;
        var emptyMesh = 0;
        var wrongAsset = 0;
        var submeshMismatch = 0;
        var totalVerts = 0;
        var totalTris = 0;

        for (var i = 0; i < filters.Length; i++)
        {
            var mesh = filters[i].sharedMesh;
            if (mesh == null)
            {
                nullMesh++;
                sb.AppendLine($"  !! {filters[i].name}: mesh NULL");
                continue;
            }

            totalVerts += mesh.vertexCount;
            totalTris += mesh.triangles.Length / 3;

            if (mesh.vertexCount == 0)
            {
                emptyMesh++;
                sb.AppendLine($"  !! {filters[i].name}: mesh has 0 vertices");
            }

            var meshPath = AssetDatabase.GetAssetPath(mesh);
            if (meshPath != expectedMeshAsset)
            {
                wrongAsset++;
                sb.AppendLine($"  !! {filters[i].name}: mesh lives at '{meshPath}'");
            }

            var renderer = filters[i].GetComponent<MeshRenderer>();
            var materialCount = renderer == null ? -1 : renderer.sharedMaterials.Length;
            if (materialCount != mesh.subMeshCount)
            {
                submeshMismatch++;
                sb.AppendLine($"  !! {filters[i].name}: {mesh.subMeshCount} submesh(es) but " +
                              $"{materialCount} material(s)");
            }

            sb.AppendLine($"  {filters[i].name,-22} submeshes {mesh.subMeshCount}  " +
                          $"verts {mesh.vertexCount,7}  tris {mesh.triangles.Length / 3,7}  " +
                          $"materials {materialCount}  bounds {mesh.bounds.size.x:F1}x{mesh.bounds.size.y:F1}x{mesh.bounds.size.z:F1}");
        }

        sb.AppendLine();
        sb.AppendLine($"MeshFilters {filters.Length}   total verts {totalVerts}   total tris {totalTris}");
        sb.AppendLine($"NULL {nullMesh}   empty {emptyMesh}   wrong asset {wrongAsset}   submesh mismatch {submeshMismatch}");
        sb.AppendLine();

        var ok = filters.Length > 0 && nullMesh == 0 && emptyMesh == 0 &&
                 wrongAsset == 0 && submeshMismatch == 0 && File.Exists(expectedMeshAsset);

        sb.AppendLine(ok
            ? "PASS: proxy mesh asset is on disk, referenced by the prefab, and matches its renderer."
            : "FAIL: the proxy mesh asset is not intact.");

        var text = sb.ToString();
        File.WriteAllText("artifacts/proxy-integrity.txt", text);
        return text;
    }

    private static string NewestProxy()
    {
        if (!AssetDatabase.IsValidFolder(ProxyRoot))
            return null;

        var best = (string)null;
        var bestTime = System.DateTime.MinValue;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { ProxyRoot }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var written = File.GetLastWriteTime(path);
            if (written <= bestTime)
                continue;

            bestTime = written;
            best = path;
        }

        return best;
    }
}
