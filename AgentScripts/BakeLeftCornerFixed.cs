// CORRECTED re-bake of the brown range's missing LEFT CORNER. Two defects in AgentScripts/BakeLeftCorner.cs:
//
// 1. IT MIRRORED THE WRONG AXIS. Bake() negated vertices[i].x in MESH-LOCAL space, but the mesh child carries
//    localRot (270, 90, 0), so mesh-local X is not the prefab's X. Measured on the piece: mesh-local X is 0.690
//    wide and lands on prefab Z (0.694), while mesh-local Y is 0.700 and lands on prefab X (0.699). The mesh was
//    therefore flipped FRONT-TO-BACK; the width was untouched, which is why the sockets moved 14.6 mm away from
//    the geometry and why the near-square footprint hid it.
//
// 2. RotationFor() HAD THE SIDE SOCKETS BACKWARDS. It returned LookRotation(left) for SnapSocket_Left, i.e.
//    facing -X. All three healthy corners in the kit have Left on the +X face facing +X and Right on the -X
//    face facing -X. With both side sockets pointing inward, TryMateTo saw two PARALLEL forwards where it
//    expects OPPOSED ones and swung the piece 180 degrees about the joint - displacing its body by
//    2 x (0.3569, 0.3502) = (+0.714, +0.700) m, which is exactly what artifacts/layout-align.txt measured.
//
// THE MIRROR IS NOW TAKEN ABOUT THE PREFAB'S OWN X AXIS. The mesh child's basis is a signed axis permutation,
// so mirroring about root X is exactly "negate the one mesh-local component whose image is +/- root X" - which
// is found from the matrix rather than assumed. That is correct for positions, normals AND tangents at once,
// and the winding is reversed as before.
//
// Writes artifacts/bake-left-corner-2.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Editor;

public static class BakeLeftCornerFixed
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private const string MeshFolder = "Assets/02_Shared/Meshes/Sofa";

    private const string SourcePrefab = "Right_Corner_070x069x080_Orange_b";
    private const string NewPrefab = "Left_Corner_070x069x080_Orange";

    private const string RunName = "RunPiece_059x069x080_Orange_b";
    private const string HeadName = "Left_End_080x070x080_Orange";
    private const string Scratch = "BakeLeftCornerFixed_Scratch";

    public static string Run()
    {
        var report = new StringBuilder(3072);

        var sourcePath = $"{Folder}/{SourcePrefab}.prefab";
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
        if (source == null)
            return $"missing {sourcePath}";

        var path = Build(source, sourcePath, report);
        if (path == null)
            return report.ToString();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        RoomPropPlacer.ForgetJoints();

        Verify(report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/bake-left-corner-2.txt", report.ToString());
        return report.ToString();
    }

    // ---------------------------------------------------------------- the mirror

    /// <summary>
    ///     Returns the mesh-local axis index whose image in the prefab is +/- the prefab's X, or -1 when the
    ///     child's basis is not an axis permutation (in which case mirroring component-wise would be wrong).
    /// </summary>
    private static int MirrorAxis(Transform meshChild, StringBuilder report)
    {
        var m = meshChild.localToWorldMatrix;
        var found = -1;

        for (var k = 0; k < 3; k++)
        {
            var axis = m.MultiplyVector(k == 0 ? Vector3.right : k == 1 ? Vector3.up : Vector3.forward);
            var rest = axis.sqrMagnitude - axis.x * axis.x;
            var alongX = Mathf.Abs(axis.x) / Mathf.Max(axis.magnitude, 1e-6f) > 0.9999f;

            report.AppendLine($"  mesh-local {(k == 0 ? "X" : k == 1 ? "Y" : "Z")} -> prefab " +
                              $"({axis.x:F2}, {axis.y:F2}, {axis.z:F2})  {(alongX ? "<-- ALONG PREFAB X" : "")}");

            if (alongX && rest / Mathf.Max(axis.sqrMagnitude, 1e-6f) < 1e-4f)
                found = k;
        }

        return found;
    }

    private static Mesh Bake(Mesh source, string name, int axis, StringBuilder report)
    {
        var mesh = new Mesh { name = name };
        mesh.indexFormat = source.indexFormat;

        var vertices = source.vertices;
        for (var i = 0; i < vertices.Length; i++)
            vertices[i][axis] = -vertices[i][axis];
        mesh.vertices = vertices;

        var normals = source.normals;
        if (normals.Length == vertices.Length)
        {
            for (var i = 0; i < normals.Length; i++)
                normals[i][axis] = -normals[i][axis];
            mesh.normals = normals;
        }

        // A TANGENT'S HANDEDNESS IS ITS W, and mirroring swaps it - leaving it alone makes normal-mapped
        // surfaces light from the wrong side, the classic symptom of a mirrored model that looks "nearly right".
        var tangents = source.tangents;
        if (tangents.Length == vertices.Length)
        {
            for (var i = 0; i < tangents.Length; i++)
            {
                var t = tangents[i];
                t[axis] = -t[axis];
                t.w = -t.w;
                tangents[i] = t;
            }

            mesh.tangents = tangents;
        }

        mesh.uv = source.uv;
        if (source.uv2.Length == source.uv.Length)
            mesh.uv2 = source.uv2;
        if (source.colors.Length == source.uv.Length)
            mesh.colors = source.colors;

        mesh.subMeshCount = source.subMeshCount;
        var flipped = 0;
        for (var s = 0; s < source.subMeshCount; s++)
        {
            var triangles = source.GetTriangles(s);
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var swap = triangles[t];
                triangles[t] = triangles[t + 2];
                triangles[t + 2] = swap;
                flipped++;
            }

            mesh.SetTriangles(triangles, s);
        }

        mesh.RecalculateBounds();
        report.AppendLine($"  baked {vertices.Length} verts, {flipped} tris re-wound, axis '{axis}'");

        Directory.CreateDirectory(MeshFolder);
        var path = $"{MeshFolder}/{name}.asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);

        return AssetDatabase.LoadAssetAtPath<Mesh>(path);
    }

    // ---------------------------------------------------------------- the prefab

    private static string Build(GameObject source, string sourcePath, StringBuilder report)
    {
        var probe = (GameObject)PrefabUtility.InstantiatePrefab(source);
        GameObject instance = null;
        try
        {
            var probeFilter = probe.GetComponentInChildren<MeshFilter>(true);
            if (probeFilter == null)
            {
                report.AppendLine($"{SourcePrefab} has no mesh");
                return null;
            }

            report.AppendLine($"{SourcePrefab}: mesh child '{probeFilter.name}' " +
                              $"localPos {probeFilter.transform.localPosition.ToString("F4")} " +
                              $"localRot {probeFilter.transform.localEulerAngles.ToString("F2")}");

            var axis = MirrorAxis(probeFilter.transform, report);
            if (axis < 0)
            {
                report.AppendLine("  ABORT: the mesh child's basis is not an axis permutation");
                return null;
            }

            var mesh = Bake(probeFilter.sharedMesh, $"{NewPrefab}_model", axis, report);
            if (mesh == null)
            {
                report.AppendLine("  ABORT: the mirror bake produced no mesh");
                return null;
            }

            instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            instance.GetComponentInChildren<MeshFilter>(true).sharedMesh = mesh;
            MirrorSockets(instance.transform, report);

            var path = $"{Folder}/{NewPrefab}.prefab";
            var saved = PrefabUtility.SaveAsPrefabAsset(instance, path);
            return saved == null ? null : path;
        }
        finally
        {
            Object.DestroyImmediate(probe);
            if (instance != null)
                Object.DestroyImmediate(instance);
        }
    }

    /// <summary>
    ///     Mirrors the socket set: each X-side socket moves to the other side, swaps its NAME with its opposite,
    ///     and takes the rotation its new name implies.
    /// </summary>
    private static void MirrorSockets(Transform root, StringBuilder report)
    {
        var pairs = new Dictionary<string, string>(4)
        {
            { PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight },
            { PropSnapSockets.SocketRight, PropSnapSockets.SocketLeft },
            { PropSnapSockets.SocketFrontLeft, PropSnapSockets.SocketFrontRight },
            { PropSnapSockets.SocketFrontRight, PropSnapSockets.SocketFrontLeft },
        };

        report.AppendLine("  sockets:");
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
            report.AppendLine($"    {socket.name,-22} ({socket.localPosition.x:F4},{socket.localPosition.z:F4}) " +
                              $"fwd {socket.forward.ToString("F2")}");
        }
    }

    /// <summary>
    ///     THE CONVENTION, MEASURED OFF THE THREE HEALTHY CORNERS: Left sits on the +X face FACING +X, Right on
    ///     the -X face facing -X, the front pair faces -Z. The previous version had Left and Right exchanged,
    ///     which is what swung the piece 180 degrees at every joint.
    /// </summary>
    private static Quaternion RotationFor(string socketName)
    {
        if (socketName == PropSnapSockets.SocketLeft)
            return Quaternion.LookRotation(Vector3.right, Vector3.up);

        if (socketName == PropSnapSockets.SocketRight)
            return Quaternion.LookRotation(Vector3.left, Vector3.up);

        if (socketName == PropSnapSockets.SocketBack)
            return Quaternion.LookRotation(Vector3.forward, Vector3.up);

        return Quaternion.LookRotation(Vector3.back, Vector3.up);
    }

    // ---------------------------------------------------------------- verification

    /// <summary>
    ///     Assembles head -> run -> corner and reports the seam. The seam is measured against the SOCKETS, not
    ///     just closed, because a closed joint proves nothing if the geometry hangs off its own sockets.
    /// </summary>
    private static void Verify(StringBuilder report)
    {
        var old = GameObject.Find(Scratch);
        if (old != null)
            Object.DestroyImmediate(old);

        var group = new GameObject(Scratch).transform;
        var head = Spawn(HeadName, group);
        var run = Spawn(RunName, group);
        Mate(run.transform, PropSnapSockets.SocketLeft, head.transform, PropSnapSockets.SocketRight);
        var corner = Spawn(NewPrefab, group);
        Mate(corner.transform, PropSnapSockets.SocketLeft, run.transform, PropSnapSockets.SocketRight);

        var runBox = BoxOf(run.transform);
        var cornerBox = BoxOf(corner.transform);

        report.AppendLine();
        report.AppendLine("VERIFY  head -> run -> LEFT CORNER:");
        report.AppendLine($"  corner yaw {corner.transform.localEulerAngles.y:F2} deg  (0 = in line with the run)");
        report.AppendLine($"  run    x[{runBox.min.x:F4},{runBox.max.x:F4}] z[{runBox.min.z:F4},{runBox.max.z:F4}]");
        report.AppendLine($"  corner x[{cornerBox.min.x:F4},{cornerBox.max.x:F4}] " +
                          $"z[{cornerBox.min.z:F4},{cornerBox.max.z:F4}]");
        report.AppendLine($"  SEAM gap at the run's west face: {(runBox.min.x - cornerBox.max.x) * 1000f:F2} mm " +
                          "(0 = the corner's geometry continues the run)");
        report.AppendLine($"  corner depth vs run depth: {(cornerBox.min.z - runBox.min.z) * 1000f:F2} / " +
                          $"{(cornerBox.max.z - runBox.max.z) * 1000f:F2} mm");

        Object.DestroyImmediate(group.gameObject);
    }

    private static Bounds BoxOf(Transform piece)
    {
        var renderers = piece.GetComponentsInChildren<Renderer>();
        var b = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);

        return b;
    }

    private static void Mate(Transform mover, string moverSocket, Transform host, string hostSocket)
    {
        var target = PropSnapSockets.FindSocket(host, hostSocket);
        if (target != null)
            PropSnapSockets.TryMateTo(mover, moverSocket, target);
    }

    private static GameObject Spawn(string name, Transform parent)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{name}.prefab");
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.transform.SetPositionAndRotation(new Vector3(0f, 0f, 20f), Quaternion.identity);
        instance.name = name;
        return instance;
    }
}
