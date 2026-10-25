// Probe: does EditorUtility.CopySerialized actually carry a Mesh's geometry into an existing
// Mesh asset, preserving that asset's GUID? Finding #99's fix depends on it.
//
// Run: unity command run_script --file AgentScripts/ProbeCopySerializedMesh.cs --entry ProbeCopySerializedMesh.Run
// Writes its result to artifacts/fixes/copyserialized-probe.txt (outside Assets/, no recompile).
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeCopySerializedMesh
{
    private const string ProbeAsset = "Assets/__probe_copyserialized_mesh.asset";
    private const string OutPath = @"A:\Zombera\artifacts\fixes\copyserialized-probe.txt";

    public static void Run()
    {
        var sb = new StringBuilder();
        try
        {
            AssetDatabase.DeleteAsset(ProbeAsset);

            // Destination: a 3-vertex triangle, as an asset on disk.
            var dst = new Mesh { name = "probe_dst" };
            dst.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            dst.triangles = new[] { 0, 1, 2 };
            dst.RecalculateNormals();
            AssetDatabase.CreateAsset(dst, ProbeAsset);
            AssetDatabase.SaveAssets();

            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(ProbeAsset);
            var guidBefore = AssetDatabase.AssetPathToGUID(ProbeAsset);
            sb.AppendLine("guid_before=" + guidBefore);
            sb.AppendLine("before verts=" + existing.vertexCount +
                          " tris=" + existing.triangles.Length +
                          " normals=" + existing.normals.Length +
                          " submeshes=" + existing.subMeshCount);

            // Source: 7 vertices, 3 triangles, 2 submeshes - different in every channel.
            var src = new Mesh { name = "probe_src" };
            var verts = new Vector3[7];
            for (var i = 0; i < verts.Length; i++) verts[i] = new Vector3(i, i * 2f, 0f);
            src.vertices = verts;
            src.subMeshCount = 2;
            src.SetTriangles(new[] { 0, 1, 2, 2, 3, 4 }, 0);
            src.SetTriangles(new[] { 4, 5, 6 }, 1);
            src.RecalculateNormals();
            sb.AppendLine("src verts=" + src.vertexCount +
                          " tris=" + src.triangles.Length +
                          " normals=" + src.normals.Length +
                          " submeshes=" + src.subMeshCount);

            EditorUtility.CopySerialized(src, existing);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(ProbeAsset, ImportAssetOptions.ForceUpdate);

            // Reload from disk - this is what the mesh IN THE ASSET actually is.
            var reloaded = AssetDatabase.LoadAssetAtPath<Mesh>(ProbeAsset);
            var guidAfter = AssetDatabase.AssetPathToGUID(ProbeAsset);
            sb.AppendLine("guid_after=" + guidAfter);
            sb.AppendLine("guid_preserved=" + (guidBefore == guidAfter));
            sb.AppendLine("after verts=" + reloaded.vertexCount +
                          " tris=" + reloaded.triangles.Length +
                          " normals=" + reloaded.normals.Length +
                          " submeshes=" + reloaded.subMeshCount);
            sb.AppendLine("geometry_carried=" +
                          (reloaded.vertexCount == 7 && reloaded.triangles.Length == 9 &&
                           reloaded.subMeshCount == 2));
            if (reloaded.vertexCount == 7)
                sb.AppendLine("vert3=" + reloaded.vertices[3]);
        }
        catch (System.Exception ex)
        {
            sb.AppendLine("EXCEPTION " + ex);
        }
        finally
        {
            AssetDatabase.DeleteAsset(ProbeAsset);
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory(Path.GetDirectoryName(OutPath));
            File.WriteAllText(OutPath, sb.ToString());
        }
    }
}
