// Creates the brown range's missing LEFT CORNER by BAKING A MIRRORED MESH, rather than by flipping a transform.
//
// WHY BAKED AND NOT A NEGATIVE SCALE. Setting the model child's scale.x to -1 gives the right silhouette in one
// line, but a negative scale reverses triangle winding, so every face renders inside-out unless the material is
// double-sided. Baking negates the vertices AND flips the winding, so the result is a normal mesh that any
// renderer, any shadow pass and any future LOD can use — and it is a real asset the white range can reuse.
//
// THE RECIPE IS THE PACK'S OWN. Sofa38 and Sofa42 are both 2502 vertices and became this kit's right and left
// white corners, so mirroring X is how this sofa set makes a left from a right. This does the same thing to
// Sofa49, the brown range's only corner, which has no mirror partner in the FBX (no other leather mesh is 3992
// vertices, and none other is square).
//
// Writes artifacts/bake-left-corner.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

public static class BakeLeftCorner
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private const string MeshFolder = "Assets/02_Shared/Meshes/Sofa";

    private const string SourcePrefab = "Right_Corner_070x069x080_Orange_b";
    private const string NewPrefab = "Left_Corner_070x069x080_Orange";

    public static string Run()
    {
        var report = new StringBuilder(2048);

        var sourcePath = $"{Folder}/{SourcePrefab}.prefab";
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
        if (source == null)
            return $"missing {sourcePath}";

        var filter = FirstMeshFilter(source);
        if (filter == null)
            return $"{SourcePrefab} has no mesh";

        var mesh = Bake(filter.sharedMesh, $"{NewPrefab}_model");
        if (mesh == null)
            return "the mirror bake produced no mesh";

        var newPrefab = Build(source, sourcePath, filter, mesh, report);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.AppendLine();
        report.AppendLine($"  {NewPrefab}: {newPrefab}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/bake-left-corner.txt", report.ToString());
        return $"baked {NewPrefab}\n{report}";
    }

    /// <summary>
    ///     Mirrors a mesh in X: vertices and normals negated on X, tangents negated on X with their W flipped, and
    ///     every triangle wound the other way so the faces still point outward.
    /// </summary>
    private static Mesh Bake(Mesh source, string name)
    {
        if (source == null)
            return null;

        var mesh = Object.Instantiate(source);
        mesh.name = name;

        var vertices = mesh.vertices;
        for (var i = 0; i < vertices.Length; i++)
            vertices[i].x = -vertices[i].x;
        mesh.vertices = vertices;

        var normals = mesh.normals;
        for (var i = 0; i < normals.Length; i++)
            normals[i].x = -normals[i].x;
        mesh.normals = normals;

        // A TANGENT'S HANDEDNESS IS ITS W, and mirroring swaps it — leaving it alone makes normal-mapped surfaces
        // light from the wrong side, which is the classic symptom of a mirrored model that looks "nearly right".
        var tangents = mesh.tangents;
        for (var i = 0; i < tangents.Length; i++)
        {
            tangents[i].x = -tangents[i].x;
            tangents[i].w = -tangents[i].w;
        }

        if (tangents.Length == vertices.Length)
            mesh.tangents = tangents;

        // THE WINDING FLIP IS WHAT MAKES IT VISIBLE. Negating an axis turns every front face into a back face;
        // without this the piece is inside-out and the negative-scale trick would have been no worse.
        for (var s = 0; s < mesh.subMeshCount; s++)
        {
            var triangles = mesh.GetTriangles(s);
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var swap = triangles[t];
                triangles[t] = triangles[t + 2];
                triangles[t + 2] = swap;
            }

            mesh.SetTriangles(triangles, s);
        }

        mesh.RecalculateBounds();

        Directory.CreateDirectory(MeshFolder);
        var path = $"{MeshFolder}/{name}.asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);

        return AssetDatabase.LoadAssetAtPath<Mesh>(path);
    }

    /// <summary>Duplicates the source prefab, swaps in the mirrored mesh, and mirrors its sockets.</summary>
    private static string Build(
        GameObject source, string sourcePath, MeshFilter filter, Mesh mesh, StringBuilder report)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
        try
        {
            var target = FirstMeshFilter(instance);
            target.sharedMesh = mesh;

            report.AppendLine($"  mesh  {filter.sharedMesh.name} ({filter.sharedMesh.vertexCount} verts) " +
                              $"-> {mesh.name} ({mesh.vertexCount} verts, {mesh.triangles.Length / 3} tris)");

            MirrorSockets(instance.transform, report);

            var path = $"{Folder}/{NewPrefab}.prefab";
            var saved = PrefabUtility.SaveAsPrefabAsset(instance, path);
            return saved == null ? "SAVE FAILED" : path;
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    /// <summary>
    ///     Mirrors the socket set: each X-side socket moves to the other side, swaps its NAME with its opposite,
    ///     and takes the rotation its new name implies.
    /// </summary>
    /// <remarks>
    ///     THE ROTATION IS RE-DERIVED FROM THE NAME rather than mirrored as a quaternion. The convention is fixed —
    ///     Left looks along local -X, Right along +X, the front pair along -Z — so rebuilding it from the name
    ///     cannot drift, where negating a quaternion by hand is the kind of arithmetic this joint has already been
    ///     got wrong on twice.
    /// </remarks>
    private static void MirrorSockets(Transform root, StringBuilder report)
    {
        var pairs = new Dictionary<string, string>(4)
        {
            { PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight },
            { PropSnapSockets.SocketRight, PropSnapSockets.SocketLeft },
            { PropSnapSockets.SocketFrontLeft, PropSnapSockets.SocketFrontRight },
            { PropSnapSockets.SocketFrontRight, PropSnapSockets.SocketFrontLeft },
        };

        for (var i = 0; i < root.childCount; i++)
        {
            var socket = root.GetChild(i);
            if (!socket.name.StartsWith("SnapSocket_", System.StringComparison.Ordinal))
                continue;

            var position = socket.localPosition;
            position.x = -position.x;
            socket.localPosition = position;

            if (pairs.TryGetValue(socket.name, out var mirrored))
                socket.name = mirrored;

            socket.localRotation = RotationFor(socket.name);
            report.AppendLine($"      {socket.name,-24} ({socket.localPosition.x:F4},{socket.localPosition.z:F4})");
        }
    }

    private static Quaternion RotationFor(string socketName)
    {
        if (socketName == PropSnapSockets.SocketLeft)
            return Quaternion.LookRotation(Vector3.left, Vector3.up);
        if (socketName == PropSnapSockets.SocketRight)
            return Quaternion.LookRotation(Vector3.right, Vector3.up);
        if (socketName == PropSnapSockets.SocketBack)
            return Quaternion.LookRotation(Vector3.forward, Vector3.up);

        return Quaternion.LookRotation(Vector3.back, Vector3.up);
    }

    private static MeshFilter FirstMeshFilter(GameObject root) =>
        root.GetComponentInChildren<MeshFilter>(true);
}
