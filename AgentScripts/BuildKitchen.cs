// A KITCHEN, built from what currently works.
//
// Everything here is driven by the socket system that has been verified over this session: run sockets for
// straight sections, the corner's back/wall sockets for the turn, and the four corner registration sockets for
// the basin. Nothing is placed by hand-computed coordinates except the first piece on each wall, which is what a
// socket system is for.
//
// LAYOUT: an L in the (-X, -Z) room corner. Base arm A along wall A carries the sink cabinet with its basin,
// base arm B returns along wall B. A wall layer of upper cupboards sits over both, with a wall corner above the
// base corner and a 600 mm splashback between counter and cupboard.
//
// THE CORNER SITS IN THE CORNER THE ASSIGNMENT RULE ALLOWS. A corner unit's wall faces are its local +Z and +X,
// which fixes which room corners can take one; at (-X, -Z) the back goes on the Z wall. See
// BuildCupboardTurnTest for why two of the four room corners cannot take one at all.
//
// Built in place. See BuildKitchenSocketSnapTest for why saving over a loaded scene path fails.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class BuildKitchen
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Kitchen.unity";
    private const string OutFile = "artifacts/kitchen-build.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private const string BaseCorner = K + "CabinetBase_ACorner01 Variant.prefab";
    private const string WallCorner = K + "CabinetWall_ACorner02 Variant.prefab";
    private const string SinkCabinet = K + "CabinetBase_D_Sink Variant.prefab";
    private const string Basin = K + "Sink04 Variant.prefab";

    private static readonly string[] BaseStraights =
    {
        K + "CabinetBase_A02 Variant.prefab",
        K + "CabinetBase_B03 Variant.prefab",
        K + "CabinetBase_C04 Variant.prefab",
        K + "CabinetBase_E01 Variant.prefab",
        K + "CabinetBase_F02 Variant.prefab",
    };

    private static readonly string[] WallStraights =
    {
        K + "CabinetWall_A05 Variant.prefab",
        K + "CabinetWall_B06 Variant.prefab",
        K + "CabinetWall_C05 Variant.prefab",
        K + "CabinetWall_E06 Variant.prefab",
    };

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;
    private const float Splashback = 0.600f;

    private static readonly Vector3 WallPointA = new(0f, 0f, -RoomHalf);
    private static readonly Vector3 WallPointB = new(-RoomHalf, 0f, 0f);

    private static readonly string[] CornerNames =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;
            if (!open.path.Contains("03_Tooling Scenes"))
                return $"!! '{open.name}' has unsaved changes. Save or close it, then rebuild.";
            Zombera.Editor.SceneDirtiness.ClearForTests($"rebuilding {ScenePath}");
        }

        var report = new StringBuilder(8192);
        var exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
        var scene = exists
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);
        BuildShell(scene);

        var parent = new GameObject("Kitchen");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var joints = new List<string>(32);
        var worstGap = 0f;
        var worstOverlap = 0f;

        // ── BASE ─────────────────────────────────────────────────────────────────────────────────────────
        var baseCorner = Place(BaseCorner, "Base_Corner", parent.transform, scene);
        if (!PropSnapSockets.TrySeatSocketOnPlane(baseCorner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, rotation)) return "!! base corner has no back socket";
        if (!PropSnapSockets.TrySeatSocketOnPlane(baseCorner.transform, PropSnapSockets.SocketWallRight,
                WallPointB, Vector3.right, rotation)) return "!! base corner has no WallRight";

        var armA = new GameObject("Base_ArmA");
        armA.transform.SetParent(parent.transform, false);
        var cursor = PropSnapSockets.FindSocket(baseCorner.transform, PropSnapSockets.SocketLeft);
        GameObject previous = baseCorner;
        GameObject sinkCabinet = null;

        // Straight, straight, SINK, straight, straight — the sink reads as fitted into a run, not bolted on.
        for (var i = 0; i < 5; i++)
        {
            var path = i == 2 ? SinkCabinet : BaseStraights[i];
            var piece = Place(path, $"BaseA_{i}", armA.transform, scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, cursor))
                return $"!! base arm A mate failed at {i}";
            if (i == 2) sinkCabinet = piece;

            // The corner joint is measured after the loop, not here: the corner mates through its FRONT socket,
            // not its Right, and the axis has to come from the arm's own pieces rather than from the corner's
            // pivot, which sits mid-box and makes the corner-to-first line a DIAGONAL.
            if (i > 0)
                Measure(previous, piece, PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight, joints,
                    ref worstGap, ref worstOverlap);
            previous = piece;
            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketLeft);
        }
        MeasureArmCorner("A", baseCorner, PropSnapSockets.SocketLeft, armA.transform,
            PropSnapSockets.SocketRight, joints, ref worstGap, ref worstOverlap);

        var armB = new GameObject("Base_ArmB");
        armB.transform.SetParent(parent.transform, false);
        cursor = PropSnapSockets.FindSocket(baseCorner.transform, PropSnapSockets.SocketFrontRight);
        previous = baseCorner;
        for (var i = 0; i < 4; i++)
        {
            var piece = Place(BaseStraights[i], $"BaseB_{i}", armB.transform, scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketLeft, cursor))
                return $"!! base arm B mate failed at {i}";

            if (i > 0)
                Measure(previous, piece, PropSnapSockets.SocketRight, PropSnapSockets.SocketLeft, joints,
                    ref worstGap, ref worstOverlap);
            previous = piece;
            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketRight);
        }
        MeasureArmCorner("B", baseCorner, PropSnapSockets.SocketFrontRight, armB.transform,
            PropSnapSockets.SocketLeft, joints, ref worstGap, ref worstOverlap);

        var counterY = TopOf(armA.transform);

        // ── BASIN, dropped into the sink cabinet by its four corner sockets ──────────────────────────────
        var basin = Place(Basin, "Basin", parent.transform, scene);
        var holeFrontLeft = PropSnapSockets.FindSocket(sinkCabinet.transform, CornerNames[0]);
        if (holeFrontLeft == null) return "!! sink cabinet has no FrontLeft corner socket";

        if (!PropSnapSockets.TryPlaceSocketAt(basin.transform, CornerNames[0], holeFrontLeft.position, rotation))
            return "!! basin has no FrontLeft corner socket";

        var worstCorner = 0f;
        foreach (var name in CornerNames)
        {
            var a = PropSnapSockets.FindSocket(basin.transform, name);
            var b = PropSnapSockets.FindSocket(sinkCabinet.transform, name);
            if (a == null || b == null) return $"!! missing {name}";
            worstCorner = Mathf.Max(worstCorner, Vector3.Distance(a.position, b.position));
        }

        // ── WALL LAYER ───────────────────────────────────────────────────────────────────────────────────
        var undersideY = counterY + Splashback;

        var wallCorner = Place(WallCorner, "Wall_Corner", parent.transform, scene);
        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, rotation)) return "!! wall corner has no back socket";
        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketWallRight,
                WallPointB, Vector3.right, rotation)) return "!! wall corner has no WallRight";
        if (!PropSnapSockets.TrySetSocketHeight(wallCorner.transform, PropSnapSockets.SocketBack, undersideY))
            return "!! could not set the wall corner height";

        var wallArmA = new GameObject("Wall_ArmA");
        wallArmA.transform.SetParent(parent.transform, false);
        cursor = PropSnapSockets.FindSocket(wallCorner.transform, PropSnapSockets.SocketLeft);
        previous = wallCorner;
        for (var i = 0; i < WallStraights.Length; i++)
        {
            var piece = Place(WallStraights[i], $"WallA_{i}", wallArmA.transform, scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, cursor))
                return $"!! wall arm A mate failed at {i}";

            if (i > 0)
                Measure(previous, piece, PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight, joints,
                    ref worstGap, ref worstOverlap);
            previous = piece;
            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketLeft);
        }
        MeasureArmCorner("WA", wallCorner, PropSnapSockets.SocketLeft, wallArmA.transform,
            PropSnapSockets.SocketRight, joints, ref worstGap, ref worstOverlap);

        var wallArmB = new GameObject("Wall_ArmB");
        wallArmB.transform.SetParent(parent.transform, false);
        cursor = PropSnapSockets.FindSocket(wallCorner.transform, PropSnapSockets.SocketFrontRight);
        previous = wallCorner;
        for (var i = 0; i < 3; i++)
        {
            var piece = Place(WallStraights[i], $"WallB_{i}", wallArmB.transform, scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketLeft, cursor))
                return $"!! wall arm B mate failed at {i}";

            if (i > 0)
                Measure(previous, piece, PropSnapSockets.SocketRight, PropSnapSockets.SocketLeft, joints,
                    ref worstGap, ref worstOverlap);
            previous = piece;
            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketRight);
        }
        MeasureArmCorner("WB", wallCorner, PropSnapSockets.SocketFrontRight, wallArmB.transform,
            PropSnapSockets.SocketLeft, joints, ref worstGap, ref worstOverlap);

        AddCameraAndLight(scene);

        report.AppendLine("══ KITCHEN ══");
        report.AppendLine($"BASE  corner + {armA.transform.childCount} on wall A (incl. the sink) + " +
                          $"{armB.transform.childCount} on wall B");
        report.AppendLine($"WALL  corner + {wallArmA.transform.childCount} + {wallArmB.transform.childCount} " +
                          "upper cupboards");
        report.AppendLine($"  counter top y = {counterY:F4} m");
        report.AppendLine($"  cupboards underside y = {undersideY:F4} m, tops {TopOf(wallArmA.transform):F4} m");
        report.AppendLine($"  splashback {(BottomOf(wallArmA.transform) - counterY) * 1000f:F1} mm");
        report.AppendLine($"BASIN seated on its four corner sockets, worst corner error {worstCorner * 1000f:F4} mm");
        report.AppendLine();
        report.AppendLine($"joints={joints.Count}");
        report.AppendLine($"worst socket gap    = {worstGap * 1000f:F4} mm");
        report.AppendLine($"worst overlap error = {worstOverlap * 1000f:F4} mm  (against 10 mm)");

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = exists ? EditorSceneManager.SaveScene(scene) : EditorSceneManager.SaveScene(scene, ScenePath);
        report.AppendLine();
        report.AppendLine($"scene saved={saved} path={scene.path} objects={scene.rootCount}");

        Selection.activeGameObject = parent;
        SceneView.lastActiveSceneView?.FrameSelected();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static GameObject Place(string path, string name, Transform parent, Scene scene)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.name = name;
        go.transform.SetParent(parent, false);
        return go;
    }

    /// <summary>
    ///     Measures the CORNER-to-first-piece joint of an arm, using that arm's own run axis.
    /// </summary>
    /// <remarks>
    ///     Two things have to differ from an ordinary joint. The corner mates through its FRONT socket, so
    ///     comparing its Right against the cabinet's Left measures a pair that was never joined and reports a gap
    ///     the width of — in the base arm's case — 775 mm. And the axis must come from two of the arm's own
    ///     pieces: a corner's pivot sits mid-box, so the corner-to-first line is a diagonal, and projecting two
    ///     large boxes onto it invents overlaps of 200 mm.
    /// </remarks>
    private static void MeasureArmCorner(string label, GameObject corner, string cornerSocket, Transform arm,
        string pieceSocket, List<string> joints, ref float worstGap, ref float worstOverlap)
    {
        if (arm.childCount < 2) return;

        var axis = (arm.GetChild(1).position - arm.GetChild(0).position).normalized;
        var a = PropSnapSockets.FindSocket(corner.transform, cornerSocket);
        var b = PropSnapSockets.FindSocket(arm.GetChild(0), pieceSocket);
        var gap = a != null && b != null ? Vector3.Distance(a.position, b.position) : float.NaN;

        var overlap = Mathf.Min(Extent(corner, axis, false), Extent(arm.GetChild(0).gameObject, axis, false)) -
                      Mathf.Max(Extent(corner, axis, true), Extent(arm.GetChild(0).gameObject, axis, true));

        worstGap = Mathf.Max(worstGap, gap);
        worstOverlap = Mathf.Max(worstOverlap, Mathf.Abs(overlap - 0.010f));
        joints.Add($"  corner -> {label}0        gap={gap * 1000f:F4} mm  overlap={overlap * 1000f:F3} mm");
    }

    private static void Measure(GameObject first, GameObject second, string firstSocket, string secondSocket,
        List<string> joints, ref float worstGap, ref float worstOverlap)
    {
        var axis = (second.transform.position - first.transform.position).normalized;
        var a = PropSnapSockets.FindSocket(first.transform, firstSocket);
        var b = PropSnapSockets.FindSocket(second.transform, secondSocket);
        var gap = a != null && b != null ? Vector3.Distance(a.position, b.position) : float.NaN;

        var overlap = Mathf.Min(Extent(first, axis, false), Extent(second, axis, false)) -
                      Mathf.Max(Extent(first, axis, true), Extent(second, axis, true));

        worstGap = Mathf.Max(worstGap, gap);
        worstOverlap = Mathf.Max(worstOverlap, Mathf.Abs(overlap - 0.010f));
        joints.Add($"  {first.name,-14} -> {second.name,-14} gap={gap * 1000f:F4} mm  " +
                   $"overlap={overlap * 1000f:F3} mm");
    }

    private static float Extent(GameObject root, Vector3 axis, bool wantMin)
    {
        var best = wantMin ? float.MaxValue : float.MinValue;

        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var local = renderer.localBounds;
            var toWorld = renderer.transform.localToWorldMatrix;

            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var along = Vector3.Dot(toWorld.MultiplyPoint3x4(point), axis);
                best = wantMin ? Mathf.Min(best, along) : Mathf.Max(best, along);
            }
        }

        return best;
    }

    private static float TopOf(Transform arm)
    {
        var top = float.MinValue;
        for (var i = 0; i < arm.childCount; i++)
            foreach (var renderer in arm.GetChild(i).GetComponentsInChildren<Renderer>(true))
                top = Mathf.Max(top, renderer.bounds.max.y);

        return top;
    }

    private static float BottomOf(Transform arm)
    {
        var bottom = float.MaxValue;
        for (var i = 0; i < arm.childCount; i++)
            foreach (var renderer in arm.GetChild(i).GetComponentsInChildren<Renderer>(true))
                bottom = Mathf.Min(bottom, renderer.bounds.min.y);

        return bottom;
    }

    private static void BuildShell(Scene scene)
    {
        var span = RoomHalf * 2f;
        Slab(scene, "Floor", new Vector3(0f, -0.05f, 0f),
            new Vector3(span + WallThickness * 2f, 0.1f, span + WallThickness * 2f));
        Slab(scene, "Wall_A", new Vector3(0f, 1.5f, -RoomHalf - WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_B", new Vector3(-RoomHalf - WallThickness * 0.5f, 1.5f, 0f),
            new Vector3(WallThickness, 3f, span));
        Slab(scene, "Wall_front", new Vector3(0f, 1.5f, RoomHalf + WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_side", new Vector3(RoomHalf + WallThickness * 0.5f, 1.5f, 0f),
            new Vector3(WallThickness, 3f, span));
    }

    private static void Slab(Scene scene, string name, Vector3 position, Vector3 size)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.position = position;
        cube.transform.localScale = size;
        SceneManager.MoveGameObjectToScene(cube, scene);
    }

    private static void AddCameraAndLight(Scene scene)
    {
        var cameraObject = new GameObject("TestCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.tag = "MainCamera";
        camera.transform.SetPositionAndRotation(new Vector3(2.15f, 1.62f, 1.05f), Quaternion.Euler(3f, 222f, 0f));
        camera.fieldOfView = 66f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;

        var key = new GameObject("KeyLight");
        SceneManager.MoveGameObjectToScene(key, scene);
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.1f;
        keyLight.transform.rotation = Quaternion.Euler(52f, 30f, 0f);

        var fill = new GameObject("FillLight");
        SceneManager.MoveGameObjectToScene(fill, scene);
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.4f;
        fillLight.transform.rotation = Quaternion.Euler(26f, 210f, 0f);
    }
}
