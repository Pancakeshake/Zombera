// c2 slot audit: why does a cache-served bake report afterBake=335179 when the fresh bake of the same tiles reported
// 135653? Adds each cached tile asset ONCE MORE at a far vertical offset, measures the triangulation delta, removes it.
// The scene's own NavMesh instances are left untouched. Writes artifacts/navmesh-fix/c2-tri-audit.txt.
// Bounded: one CalculateTriangulation per tile file (~143).
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

public static class C2TriAudit
{
    public static string Run()
    {
        var folder = "Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles";
        var sb = new StringBuilder();
        var baseTris = NavMesh.CalculateTriangulation().indices.Length / 3;
        sb.AppendLine("sceneTrisNow=" + baseTris);

        var sum = 0L;
        var count = 0;
        var offset = new Vector3(0f, 20000f, 0f);
        foreach (var file in Directory.GetFiles(folder, "tile_*.asset"))
        {
            var data = AssetDatabase.LoadAssetAtPath<NavMeshData>(file.Replace('\\', '/'));
            if (data == null) { sb.AppendLine("null " + Path.GetFileName(file)); continue; }

            var instance = NavMesh.AddNavMeshData(data, offset, Quaternion.identity);
            var tris = NavMesh.CalculateTriangulation().indices.Length / 3 - baseTris;
            NavMesh.RemoveNavMeshData(instance);
            sum += tris;
            count++;
            sb.AppendLine(Path.GetFileName(file) + " tris=" + tris + " bounds=" + data.sourceBounds.size);
        }

        var after = NavMesh.CalculateTriangulation().indices.Length / 3;
        sb.Insert(0, "files=" + count + " sumTileTris=" + sum + " sceneTrisAfterAudit=" + after + "\n");
        var outPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "artifacts", "navmesh-fix", "c2-tri-audit.txt");
        File.WriteAllText(outPath, sb.ToString());
        return "files=" + count + " sumTileTris=" + sum + " sceneTris=" + baseTris + " after=" + after;
    }
}
