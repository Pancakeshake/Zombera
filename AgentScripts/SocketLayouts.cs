// Builds FIVE different modular layouts in the socket test scene, side by side, every joint made through
// PropSnapSockets — so each one is both something to look at and a set of measured seams.
//
// They are built directly rather than drawn from the placer, because the placer cannot reach a corner-bearing
// shape in a room this size: the reach cap rules out every wall-backed shape and the free-standing one has no
// corner branch. A scene that only ever shows straight runs cannot test the joints that were wrong.
//
// Writes artifacts/socket-layouts.txt. Leaves them under 'SocketTest_Layouts'.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class SocketLayouts
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private const string RootName = "SocketTest_Layouts";

    private static readonly string[] KitKinds =
    {
        "Left_End", "Right_End", "RunPiece", "Left_Corner", "Right_Corner", "Ottoman",
    };

    public static string Run()
    {
        var existing = GameObject.Find(RootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var renamed = RenameBrownCorner();

        var root = new GameObject(RootName).transform;
        var report = new StringBuilder(4096);
        if (renamed != null)
            report.AppendLine(renamed).AppendLine();

        // One row, spaced far enough apart to read each shape on its own.
        var white = "_White";
        var brown = "_Orange";

        Layout(root, report, 0, "1_run_2seat", white,
            Step.EndLeft, Step.Run, Step.EndRight);

        Layout(root, report, 1, "2_run_4seat", brown,
            Step.EndLeft, Step.Run, Step.Run, Step.Run, Step.EndRight);

        Layout(root, report, 2, "3_chaise_left", white,
            Step.EndLeft, Step.Run, Step.CornerLeft, Step.Return, Step.EndRight);

        Layout(root, report, 3, "4_long_chaise_left", brown,
            Step.EndLeft, Step.Run, Step.Run, Step.CornerLeft, Step.Return, Step.EndRight);

        Layout(root, report, 4, "5_island_ottomans", white,
            Step.EndLeft, Step.Run, Step.EndRight, Step.OttomanInFront, Step.OttomanInFront);

        // THE SIXTH USES THE LEFT CORNER TOO. A corner of the wrong hand still CLOSES - the sockets bring it
        // together whatever the piece is - so a wrong-hand corner reads as "flipped" rather than as a failed
        // joint, which is exactly how it presented. The right corner belongs at the other end of a run, where
        // the back rail turns north and EAST; here the back turns north and WEST, so it must be a left.
        Layout(root, report, 5, "6_long_chaise_left", brown,
            Step.EndLeft, Step.Run, Step.Run, Step.CornerLeft, Step.Return, Step.EndRight);

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/socket-layouts.txt", report.ToString());
        return $"built 5 layout(s) under '{RootName}'\n{report}";
    }

    /// <summary>
    ///     Renames the brown corner, because the brown set ships only a LEFT one and two layouts need a right.
    /// </summary>
    /// <remarks>
    ///     RENAMED RATHER THAN SUBSTITUTED FROM THE WHITE SET. Borrowing the white corner would put two colours in
    ///     one lounge, which is the rule this kit is meant to keep. <c>AssetDatabase.RenameAsset</c> preserves the
    ///     GUID, so the palette entry and anything else holding a reference follow the file.
    /// </remarks>
    private static string RenameBrownCorner()
    {
        const string from = "Left_Corner_070x069x080_Orange_b";
        const string to = "Right_Corner_070x069x080_Orange_b";

        var path = $"{Folder}/{from}.prefab";
        if (!File.Exists(path))
            return null;

        var error = AssetDatabase.RenameAsset(path, to);
        if (!string.IsNullOrEmpty(error))
            return $"  !! rename failed: {error}";

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return $"  renamed '{from}' -> '{to}' (the brown set's only corner, and layouts 3 and 4 need a right one)";
    }

    /// <summary>
    ///     Turns every CORNER prefab's sockets by a fixed yaw, to correct an orientation error in the authoring.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     ONLY THE ROTATIONS ARE TOUCHED, NEVER THE POSITIONS. A socket's local rotation is what the mate turns
    ///     the incoming piece by, so a corner whose sockets are a quarter turn out places itself a quarter turn
    ///     out — and correcting that is a rotation on the socket, not a move of it. If the positions turn out to
    ///     be wrong as well, the rebuild will show it and that is a separate, larger change.
    ///     </para>
    ///     <para>
    ///     SIGNED AND REVERSIBLE: the same entry with +90 puts them back. The signs are reported per prefab so a
    ///     change that did not take is visible rather than assumed.
    ///     </para>
    /// </remarks>
    private static string TurnCorners(float yaw)
    {
        var turned = 0;
        var report = new StringBuilder(512);
        report.AppendLine($"  corner sockets turned {yaw:+0;-0} degrees about Y:");

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (!name.Contains("Corner"))
                continue;

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null)
                continue;

            try
            {
                var count = 0;

                for (var i = 0; i < contents.transform.childCount; i++)
                {
                    var socket = contents.transform.GetChild(i);
                    if (!socket.name.StartsWith("SnapSocket_", System.StringComparison.Ordinal))
                        continue;

                    socket.localRotation = Quaternion.Euler(0f, yaw, 0f) * socket.localRotation;
                    count++;
                }

                PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
                if (ok)
                {
                    turned++;
                    report.AppendLine($"      {name,-42} {count} socket(s)");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // THE PLACER CACHES JOINT POSES BY GUID, so it has to be told the sockets moved.
        Zombera.Editor.RoomPropPlacer.ForgetJoints();

        return report.Append($"      {turned} corner prefab(s) turned.").ToString();
    }

    private enum Step
    {        EndLeft,
        EndRight,
        Run,
        CornerLeft,
        CornerRight,
        Return,
        OttomanInFront,
    }

    private static void Layout(
        Transform root, StringBuilder report, int index, string label, string colour, params Step[] steps)
    {
        var group = new GameObject($"L{index + 1}_{label}").transform;
        group.SetParent(root, true);
        group.position = new Vector3(index * 4.5f, 0f, 34f);

        report.AppendLine($"=== {group.name}");

        var pieces = new List<Transform>(8);
        var joints = new List<float>(8);

        for (var i = 0; i < steps.Length; i++)
            Add(group, pieces, joints, steps[i], colour, report, i);

        report.AppendLine($"    {pieces.Count} piece(s), worst joint " +
                          $"{(joints.Count == 0 ? 0f : Max(joints)) * 1000f:F3} mm");
        report.AppendLine($"    footprint {Box(group)}");
        report.AppendLine();
    }

    private static void Add(
        Transform group, List<Transform> pieces, List<float> joints, Step step, string colour,
        StringBuilder report, int index)
    {
        switch (step)
        {
            case Step.EndLeft:
                First(group, pieces, joints, "Left_End", colour, report, index);
                break;

            case Step.EndRight:
                Next(group, pieces, joints, "Right_End", colour, PropSnapSockets.SocketLeft,
                    PropSnapSockets.SocketRight, report, index);
                break;

            case Step.Run:
                Next(group, pieces, joints, "RunPiece", colour, PropSnapSockets.SocketLeft,
                    PropSnapSockets.SocketRight, report, index);
                break;

            case Step.CornerLeft:
                Next(group, pieces, joints, "Left_Corner", colour, PropSnapSockets.SocketLeft,
                    PropSnapSockets.SocketRight, report, index);
                break;

            case Step.CornerRight:
                Next(group, pieces, joints, "Right_Corner", colour, PropSnapSockets.SocketLeft,
                    PropSnapSockets.SocketRight, report, index);
                break;

            // THE RETURN JOINS BY THE OPPOSITE HAND — a corner's FrontRight takes the return's LEFT.
            case Step.Return:
                Next(group, pieces, joints, "RunPiece", colour, PropSnapSockets.SocketLeft,
                    PropSnapSockets.SocketFrontRight, report, index);
                break;

            case Step.OttomanInFront:
                Ottoman(group, pieces, colour, report);
                break;
        }
    }

    private static void First(
        Transform group, List<Transform> pieces, List<float> joints, string kind, string colour,
        StringBuilder report, int index)
    {
        var prefab = Find(kind, colour);
        if (prefab == null)
        {
            report.AppendLine($"    !! no {kind}{colour}");
            return;
        }

        var instance = Spawn(prefab, group);
        pieces.Add(instance.transform);
        report.AppendLine($"    [0] {instance.name}  (head, anchored)");
        _ = index;
    }

    private static void Next(
        Transform group, List<Transform> pieces, List<float> joints, string kind, string colour,
        string moverSocket, string hostSocket, StringBuilder report, int index)
    {
        if (pieces.Count == 0)
        {
            report.AppendLine($"    !! {kind} has nothing to attach to");
            return;
        }

        var prefab = Find(kind, colour);
        if (prefab == null)
        {
            report.AppendLine($"    !! no {kind}{colour}");
            return;
        }

        var host = pieces[pieces.Count - 1];
        var hostAt = PropSnapSockets.FindSocket(host, hostSocket);
        if (hostAt == null)
        {
            report.AppendLine($"    !! {host.name} has no {hostSocket}");
            return;
        }

        var instance = Spawn(prefab, group);
        if (!PropSnapSockets.TryMateTo(instance.transform, moverSocket, hostAt))
        {
            report.AppendLine($"    !! {instance.name} has no {moverSocket}");
            Object.DestroyImmediate(instance);
            return;
        }

        var gap = Vector3.Distance(PropSnapSockets.FindSocket(instance.transform, moverSocket).position,
            hostAt.position);

        pieces.Add(instance.transform);
        joints.Add(gap);
        report.AppendLine($"    [{pieces.Count - 1}] {instance.name,-40} {moverSocket.Replace("SnapSocket_", "")}" +
                          $" onto {host.name}.{hostSocket.Replace("SnapSocket_", "")}   gap {gap * 1000f:F3} mm");
        _ = index;
    }

    /// <summary>An ottoman pulled up in front of the run — it has no run sockets, by design.</summary>
    /// <remarks>
    ///     EACH OTTOMAN TAKES ITS OWN STATION ALONG THE RUN. Placing every one of them against the host's own
    ///     centre put two of them in EXACTLY the same spot — measured coincident at X[16.285,16.933]
    ///     Z[33.359,34.015], which is the "ottomans needed different positions" the layouts were showing.
    ///     The stations are taken across the assembled run rather than the host piece, so they spread under the
    ///     whole sofa instead of piling onto its last seat.
    /// </remarks>
    private static void Ottoman(
        Transform group, List<Transform> pieces, string colour, StringBuilder report)
    {
        var prefab = Find("Ottoman", colour);
        if (prefab == null || pieces.Count == 0)
            return;

        var instance = Spawn(prefab, group);

        // Everything under the group is either a mated piece or an ottoman, so this counts the ones already down.
        var slot = group.childCount - pieces.Count - 1;
        var run = BoxOf(pieces);
        var own = BoxOf(new List<Transform> { instance.transform });

        var lo = run.min.x + own.size.x * 0.5f;
        var hi = run.max.x - own.size.x * 0.5f;
        var along = Mathf.Lerp(lo, hi, slot == 0 ? 0.25f : 0.75f);
        var forward = run.min.z - own.size.z * 0.5f - 0.30f;

        instance.transform.position = new Vector3(along, 0f, forward);

        report.AppendLine($"    [--] {instance.name,-40} pulled up in front at x{along:F3}, " +
                          $"{(slot == 0 ? "1st" : "2nd")} station (no socket, by design)");
    }

    /// <summary>The world XZ box of a set of pieces, from their renderers.</summary>
    private static Bounds BoxOf(List<Transform> pieces)
    {
        var bounds = new Bounds(pieces[0].position, Vector3.zero);
        var seeded = false;

        foreach (var piece in pieces)
        {
            foreach (var renderer in piece.GetComponentsInChildren<Renderer>())
            {
                if (!seeded)
                {
                    bounds = renderer.bounds;
                    seeded = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }
        }

        return bounds;
    }

    private static float Max(List<float> values)
    {
        var max = 0f;
        for (var i = 0; i < values.Count; i++)
            max = Mathf.Max(max, values[i]);

        return max;
    }

    private static string Box(Transform group)
    {
        var renderers = group.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return "no geometry";

        var b = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);

        return $"{b.size.x:F2} x {b.size.z:F2} m";
    }

    private static GameObject Spawn(GameObject prefab, Transform parent)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.transform.SetPositionAndRotation(parent.position, Quaternion.identity);
        instance.name = prefab.name;
        return instance;
    }

    private static GameObject Find(string kind, string colour)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (!name.StartsWith(kind, System.StringComparison.Ordinal) || !name.Contains(colour))
                continue;

            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }
}
