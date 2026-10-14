// Fixes the ONE defect in the baked brown LEFT corner: its SnapSocket_Left / SnapSocket_Right yaws are
// exchanged, so both side sockets face INWARD. Every correct corner in the kit (white left, white right,
// brown right) has Left on the +X face facing +X and Right on the -X face facing -X.
//
// The positions were already right - mirroring produced Left(+0.3569) / Right(-0.3423), which is correct.
// Only the two rotations need exchanging: Left 270 -> 90, Right 90 -> 270.
//
// Why it mattered: TryMateTo makes the two socket forwards OPPOSE. The run's Right faces -X, and the baked
// Left also faced -X, so the mate rotated the corner 180 degrees about the joint - displacing its body by
// 2 x (0.3569, 0.3502) = (+0.714, +0.700) m, exactly the offset measured in artifacts/layout-align.txt.
//
// Also builds a scratch 3-piece chain and reports the boxes, so the fix is confirmed by measurement rather
// than by the socket read-back alone. The scratch root is REMOVED again at the end.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Editor;

public static class FixBakedCorner
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private const string CornerName = "Left_Corner_070x069x080_Orange";
    private const string RunName = "RunPiece_059x069x080_Orange_b";
    private const string HeadName = "Left_End_080x070x080_Orange";
    private const string Scratch = "FixBakedCorner_Scratch";

    public static string Run()
    {
        var report = new StringBuilder(2048);

        if (!Fix(report))
            return report.ToString();

        RoomPropPlacer.ForgetJoints();
        Measure(report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/fix-baked-corner.txt", report.ToString());
        return report.ToString();
    }

    private static bool Fix(StringBuilder report)
    {
        var path = PathOf(CornerName);
        if (path == null)
        {
            report.AppendLine($"{CornerName}: NOT FOUND");
            return false;
        }

        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            SetYaw(root.transform, "SnapSocket_Left", 90f, report);
            SetYaw(root.transform, "SnapSocket_Right", 270f, report);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        report.AppendLine($"saved {path}");
        return true;
    }

    private static void SetYaw(Transform root, string socketName, float yaw, StringBuilder report)
    {
        var socket = root.Find(socketName);
        if (socket == null)
        {
            report.AppendLine($"  {socketName}: MISSING");
            return;
        }

        report.AppendLine($"  {socketName}: euler {socket.localEulerAngles.ToString("F1")} " +
                          $"fwd {socket.forward.ToString("F3")}  ->  yaw {yaw:F0}");
        socket.localRotation = Quaternion.Euler(0f, yaw, 0f);
    }

    /// <summary>Assembles head -> run -> corner and reports the boxes, mirroring the L4 layout.</summary>
    private static void Measure(StringBuilder report)
    {
        var old = GameObject.Find(Scratch);
        if (old != null)
            Object.DestroyImmediate(old);

        var group = new GameObject(Scratch).transform;
        var head = Spawn(HeadName, group, new Vector3(0f, 0f, 20f));
        var run = Spawn(RunName, group, new Vector3(0f, 0f, 20f));
        Mate(run.transform, PropSnapSockets.SocketLeft, head.transform, PropSnapSockets.SocketRight);
        var corner = Spawn(CornerName, group, new Vector3(0f, 0f, 20f));
        Mate(corner.transform, PropSnapSockets.SocketLeft, run.transform, PropSnapSockets.SocketRight);

        report.AppendLine();
        report.AppendLine("assembled head -> run -> LEFT CORNER (brown, baked):");
        report.AppendLine($"   corner yaw {corner.transform.localEulerAngles.y:F2} deg   (0 = in line with the run)");
        report.AppendLine($"   head   {Box(head.transform)}");
        report.AppendLine($"   run    {Box(run.transform)}");
        report.AppendLine($"   corner {Box(corner.transform)}");

        var runBox = BoxOf(run.transform);
        var cornerBox = BoxOf(corner.transform);
        report.AppendLine($"   corner Z band vs run Z band: {cornerBox.min.z - runBox.min.z:F4} / " +
                          $"{cornerBox.max.z - runBox.max.z:F4} m   (0 / 0 = shares the run's band)");
        report.AppendLine($"   corner extends west of the run by {runBox.min.x - cornerBox.max.x:F4} m " +
                          "(~0.699 = it continues the run)");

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

    private static string Box(Transform piece)
    {
        var b = BoxOf(piece);
        return $"x[{b.min.x:F4},{b.max.x:F4}] y[{b.min.y:F4},{b.max.y:F4}] z[{b.min.z:F4},{b.max.z:F4}]";
    }

    private static void Mate(Transform mover, string moverSocket, Transform host, string hostSocket)
    {
        var target = PropSnapSockets.FindSocket(host, hostSocket);
        if (target == null)
            return;

        PropSnapSockets.TryMateTo(mover, moverSocket, target);
    }

    private static GameObject Spawn(string name, Transform parent, Vector3 at)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PathOf(name));
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.transform.SetPositionAndRotation(at, Quaternion.identity);
        instance.name = name;
        return instance;
    }

    private static string PathOf(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == name)
                return path;
        }

        return null;
    }
}
