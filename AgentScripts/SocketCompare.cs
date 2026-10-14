// Builds the SAME corner assembly TWICE in the test scene, differing only in how the return is attached, so the
// two can be compared by eye instead of by argument.
//
// VARIANT A is what the placer does today: the return's RIGHT socket onto the corner's FRONTRIGHT.
// VARIANT B is the same joint, with the return turned through 180 degrees about the joint itself — so the joint
// stays CLOSED and only the piece's facing changes. That is the only other answer the geometry allows, and the
// one I could not settle by arithmetic.
//
// Writes artifacts/socket-compare.txt and leaves the two assemblies in the scene for rendering.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.BuildingSystem;

public static class SocketCompare
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private const string RootName = "SocketTest_Compare";

    public static string Run()
    {
        var existing = GameObject.Find(RootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var root = new GameObject(RootName).transform;
        var report = new StringBuilder(2048);

        var head = Find("Left_End_082x148x069_White");
        var run = Find("RunPiece_065x082x071_White_b");
        var corner = Find("Left_Corner_082x082x071_White_d");
        var ret = Find("RunPiece_065x082x071_White_b");

        if (head == null || run == null || corner == null || ret == null)
            return "a kit prefab could not be resolved";

        Build(root, "A_placer", head, run, corner, ret, false, report);
        Build(root, "B_flipped", head, run, corner, ret, true, report);

        var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        marker.name = "FRONT_marker_(-Z)";
        marker.transform.SetParent(root, true);
        marker.transform.position = new Vector3(2f, 0.05f, -1.2f);
        marker.transform.localScale = new Vector3(1.4f, 0.1f, 0.1f);

        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/socket-compare.txt", report.ToString());
        return $"built A and B under '{RootName}'\n{report}";
    }

    private static void Build(
        Transform root, string label, GameObject head, GameObject run, GameObject corner, GameObject ret,
        bool flip, StringBuilder report)
    {
        var origin = new Vector3(flip ? 6f : 0f, 0f, 20f);
        var group = new GameObject(label).transform;
        group.SetParent(root, true);

        var a = Spawn(head, group, origin);
        var b = Spawn(run, group, origin);
        Mate(b.transform, PropSnapSockets.SocketLeft, a.transform, PropSnapSockets.SocketRight);

        var c = Spawn(corner, group, origin);
        Mate(c.transform, PropSnapSockets.SocketLeft, b.transform, PropSnapSockets.SocketRight);

        var d = Spawn(ret, group, origin);
        var joint = Mate(d.transform, flip ? PropSnapSockets.SocketRight : PropSnapSockets.SocketLeft,
            c.transform, PropSnapSockets.SocketFrontRight);

        if (flip)
        {
            // TURNED ABOUT THE JOINT, so the sockets stay coincident and only the facing changes.
            d.transform.RotateAround(joint, Vector3.up, 180f);
        }

        var backSocket = PropSnapSockets.FindSocket(d.transform, PropSnapSockets.SocketBack);
        var gap = Vector3.Distance(
            PropSnapSockets.FindSocket(d.transform, PropSnapSockets.SocketLeft).position, joint);

        report.AppendLine($"{label}: {a.name} -> {b.name} -> {c.name} -> [front] {d.name}" +
                          (flip ? "   (return's RIGHT socket)" : "   (return's LEFT socket)"));
        report.AppendLine($"    joint gap {gap * 1000f:F3} mm; the return's back socket forward is " +
                          $"{Axis(backSocket == null ? Vector3.zero : backSocket.forward)}");

        // THE FOOTPRINTS ARE THE VERDICT. A return belongs INBOARD of the corner's far face and SOUTH of its
        // front face; printing both boxes against the corner's says which candidate does that without an eye.
        report.AppendLine($"    corner x{Box(c.transform)}");
        report.AppendLine($"    return x{Box(d.transform)}");
    }

    /// <summary>The world XZ box of a piece, from its renderers.</summary>
    private static string Box(Transform piece)
    {
        var renderers = piece.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return "[no geometry]";

        var b = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);

        return $"[{b.min.x:F3},{b.max.x:F3}] z[{b.min.z:F3},{b.max.z:F3}]";
    }

    private static string Axis(Vector3 v)
    {
        if (v.sqrMagnitude < 0.01f)
            return "unknown";

        return Mathf.Abs(v.x) > Mathf.Abs(v.z)
            ? (v.x > 0f ? "+X (toward the run's far end)" : "-X (back toward the run)")
            : (v.z > 0f ? "+Z (into the wall)" : "-Z (out into the room)");
    }

    private static Vector3 Mate(Transform mover, string moverSocket, Transform host, string hostSocket)
    {
        var target = PropSnapSockets.FindSocket(host, hostSocket);
        PropSnapSockets.TryMateTo(mover, moverSocket, target);
        return target.position;
    }

    private static GameObject Spawn(GameObject prefab, Transform parent, Vector3 at)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.transform.SetPositionAndRotation(at, Quaternion.identity);
        instance.name = prefab.name;
        return instance;
    }

    private static GameObject Find(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == name)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }
}
