// CUPBOARD TURN TEST: a corner turn in each of the four room corners.
//
// WHY TWO OF THE FOUR CAME OUT WRONG THE FIRST TIME. A corner unit's WALL faces are its local +Z and +X — that
// is fixed by the mesh, and the plan notch is what proves it (the notch is cut from the (X-, Z-) corner, so the
// two faces opposite it are the wall faces). The only freedom is therefore WHICH room wall each of those two
// faces goes on, and for a rotation to exist at all only one assignment is possible:
//
//     R * right  =  -(up x backNormal)      <- forced by putting the back on that wall
//     and that must equal  -(otherWallNormal)
//
// Two of the four room corners satisfy it with the back on the Z wall. The other two satisfy it ONLY with the
// back on the X wall. Forcing the back onto the Z wall every time left those two rotated 180 degrees: seated
// flush on both walls, sockets coincident, joints at 10 mm, turn at 90 degrees — and facing the wrong way. No
// socket, overlap or wall-clearance measurement can see that, because every one of them only asks whether the
// piece is FLUSH, never which of its faces ended up against the plaster.
//
// So the notch is checked directly: it must point into the room.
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

public static class BuildCupboardTurnTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/CupboardTurnTest.unity";
    private const string OutFile = "artifacts/cupboard-turn-test.txt";

    private const string Kitchen = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    /// <summary>One row per room corner: the corner unit and a straight, both from the same family.</summary>
    private static readonly string[] CornerPrefabs =
    {
        Kitchen + "CabinetBase_ACorner01 Variant.prefab",
        Kitchen + "CabinetBase_CCorner01 Variant.prefab",
        Kitchen + "CabinetBase_ECorner01 Variant.prefab",
        Kitchen + "CabinetBase_GCorner01 Variant.prefab",
    };

    private static readonly string[] StraightPrefabs =
    {
        Kitchen + "CabinetBase_A01 Variant.prefab",
        Kitchen + "CabinetBase_C02 Variant.prefab",
        Kitchen + "CabinetBase_E04 Variant.prefab",
        Kitchen + "CabinetBase_G01 Variant.prefab",
    };

    /// <summary>The four room corners as (signX, signZ) of the walls the L stands against.</summary>
    private static readonly Vector2Int[] Corners =
    {
        new(-1, -1), new(1, -1), new(1, 1), new(-1, 1),
    };

    private const float RoomHalf = 6f;
    private const float WallThickness = 0.1f;
    private const int CabinetsPerArm = 2;

    /// <summary>The corner mesh's wall faces, in its own frame: local +Z and local +X.</summary>
    private static readonly Vector3 LocalBackFace = new(0f, 0f, 1f);
    private static readonly Vector3 LocalWallFace = new(1f, 0f, 0f);

    /// <summary>Direction from the unit's centre toward its notch, in its own frame.</summary>
    private static readonly Vector3 LocalNotchDirection = new Vector3(-1f, 0f, -1f).normalized;

    public static string Run()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;
            return $"!! '{open.name}' has unsaved changes. Save or close it, then rebuild.";
        }

        var report = new StringBuilder(8192);
        var exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
        var scene = exists
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);

        BuildShell(scene);
        var parent = new GameObject("TurnTests");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var joints = new List<string>(32);
        var worstSocketGap = 0f;
        var worstOverlapErr = 0f;
        var worstSeat = 0f;
        var worstWall = 0f;
        var worstAngle = 0f;
        var worstNotch = 1f;

        var turns = 0;
        var backOnZCount = 0;
        var backOnXCount = 0;

        for (var c = 0; c < Corners.Length; c++)
        {
            var signX = Corners[c].x;
            var signZ = Corners[c].y;

            var cornerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CornerPrefabs[c]);
            var straightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(StraightPrefabs[c]);
            if (cornerPrefab == null || straightPrefab == null)
            {
                report.AppendLine($"corner {c}: !! missing prefab");
                continue;
            }

            var nZ = new Vector3(0f, 0f, -signZ);
            var nX = new Vector3(-signX, 0f, 0f);
            var wallPointZ = new Vector3(0f, 0f, signZ * RoomHalf);
            var wallPointX = new Vector3(signX * RoomHalf, 0f, 0f);

            // Pick the one assignment of the two wall faces to the two walls that admits a rotation:
            // with the back on a wall, R*right is forced to -(up x thatNormal), and it has to BE the other
            // wall's inward normal reversed.
            var backOnZWalls = Mathf.Abs(Vector3.Dot(Vector3.Cross(Vector3.up, nX), -nZ) - 1f) < 0.001f;

            var nBack = backOnZWalls ? nZ : nX;
            var nOther = backOnZWalls ? nX : nZ;
            var wallPointBack = backOnZWalls ? wallPointZ : wallPointX;
            var wallPointOther = backOnZWalls ? wallPointX : wallPointZ;

            if (backOnZWalls) backOnZCount++;
            else backOnXCount++;

            var rotation = Quaternion.LookRotation(-nBack, Vector3.up);

            var corner = (GameObject)PrefabUtility.InstantiatePrefab(cornerPrefab, scene);
            corner.name = $"Corner{c}_{cornerPrefab.name.Replace(" Variant", string.Empty)}";
            corner.transform.SetParent(parent.transform, false);

            if (!PropSnapSockets.TrySeatSocketOnPlane(corner.transform, PropSnapSockets.SocketBack,
                    wallPointBack, nBack, rotation))
                return $"!! corner {c} has no back socket";
            if (!PropSnapSockets.TrySeatSocketOnPlane(corner.transform, PropSnapSockets.SocketWallRight,
                    wallPointOther, nOther, rotation))
                return $"!! corner {c} has no WallRight socket";

            report.AppendLine($"── CORNER {c}  ({cornerPrefab.name.Replace(" Variant", string.Empty)})  " +
                              $"walls X{signX:+#;-#} Z{signZ:+#;-#}");
            report.AppendLine($"   back on the {(backOnZWalls ? "Z" : "X")} wall (the other assignment admits " +
                              $"no rotation), rotation={rotation.eulerAngles}");

            // THE CHECK THE NUMBERS CANNOT MAKE: the notch has to end up facing into the room.
            var notchWorld = rotation * LocalNotchDirection;
            var intoRoom = (nBack + nOther).normalized;
            var notchAlignment = Vector3.Dot(notchWorld, intoRoom);
            worstNotch = Mathf.Min(worstNotch, notchAlignment);
            report.AppendLine($"   notch faces {notchWorld} vs into-room {intoRoom}  " +
                              $"dot={notchAlignment:F6}  {(notchAlignment > 0.99f ? "OK" : "*** NOTCH IN THE WALL ***")}");

            var seatBack = PlaneDistance(corner, PropSnapSockets.SocketBack, wallPointBack, nBack);
            var seatOther = PlaneDistance(corner, PropSnapSockets.SocketWallRight, wallPointOther, nOther);
            worstSeat = Mathf.Max(worstSeat, Mathf.Max(seatBack, seatOther));
            report.AppendLine($"   seated: back off wall = {seatBack * 1000f:F4} mm, " +
                              $"WallRight off wall = {seatOther * 1000f:F4} mm");

            // ARM A — along the back wall, chained Right-onto-Left so it advances away from the corner.
            var armA = new GameObject($"Corner{c}_ArmA");
            armA.transform.SetParent(parent.transform, false);
            var cursor = PropSnapSockets.FindSocket(corner.transform, PropSnapSockets.SocketLeft);
            if (cursor == null) return $"!! corner {c} has no Left socket";
            MateArm(armA.transform, straightPrefab, scene, PropSnapSockets.SocketRight,
                PropSnapSockets.SocketLeft, cursor, CabinetsPerArm);

            // ARM B — along the other wall, off the corner's FRONT-RIGHT socket, which sits on the same side as
            // the wall face so the arm's back plane lands on that wall.
            var armB = new GameObject($"Corner{c}_ArmB");
            armB.transform.SetParent(parent.transform, false);
            cursor = PropSnapSockets.FindSocket(corner.transform, PropSnapSockets.SocketFrontRight);
            if (cursor == null) return $"!! corner {c} has no FrontRight socket";
            MateArm(armB.transform, straightPrefab, scene, PropSnapSockets.SocketLeft,
                PropSnapSockets.SocketRight, cursor, CabinetsPerArm);

            var axisA = RunAxis(armA.transform);
            var axisB = RunAxis(armB.transform);
            var angleErr = Mathf.Abs(90f - Vector3.Angle(axisA, axisB));
            worstAngle = Mathf.Max(worstAngle, angleErr);

            var overlapErr = 0f;
            var socketGap = 0f;
            MeasureArm(c, "A", corner, PropSnapSockets.SocketLeft, armA.transform,
                PropSnapSockets.SocketRight, PropSnapSockets.SocketLeft, joints, ref socketGap, ref overlapErr);
            MeasureArm(c, "B", corner, PropSnapSockets.SocketFrontRight, armB.transform,
                PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight, joints, ref socketGap, ref overlapErr);

            worstSocketGap = Mathf.Max(worstSocketGap, socketGap);
            worstOverlapErr = Mathf.Max(worstOverlapErr, overlapErr);

            var backErrA = ArmWallError(armA.transform, wallPointBack, nBack);
            var backErrB = ArmWallError(armB.transform, wallPointOther, nOther);
            worstWall = Mathf.Max(worstWall, Mathf.Max(backErrA, backErrB));

            report.AppendLine($"   turn angle = {Vector3.Angle(axisA, axisB):F5} deg");
            report.AppendLine($"   arm backs off their walls = {backErrA * 1000f:F4} / {backErrB * 1000f:F4} mm");
            report.AppendLine();
            turns++;
        }

        AddCameraAndLight(scene);

        report.AppendLine("══ JOINTS (every joint should read socketGap 0.0000 and overlap 10.000) ══");
        foreach (var joint in joints) report.AppendLine(joint);

        report.AppendLine();
        report.AppendLine("══ WORST ACROSS ALL FOUR TURNS ══");
        report.AppendLine($"turns={turns}   back placed on the Z wall {backOnZCount}x, on the X wall {backOnXCount}x");
        report.AppendLine($"worst socket gap        = {worstSocketGap * 1000f:F4} mm");
        report.AppendLine($"worst overlap error     = {worstOverlapErr * 1000f:F4} mm  (against the 10 mm target)");
        report.AppendLine($"worst corner seating    = {worstSeat * 1000f:F4} mm");
        report.AppendLine($"worst back off wall     = {worstWall * 1000f:F4} mm");
        report.AppendLine($"worst turn angle error  = {worstAngle:F6} deg");
        report.AppendLine($"WORST NOTCH ALIGNMENT   = {worstNotch:F6}  (1.0 = facing squarely into the room; " +
                          "a negative value means the notch is buried in a wall)");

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

    private static void MateArm(Transform arm, GameObject prefab, Scene scene, string firstSocket,
        string nextSocket, Transform cursor, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"{arm.name}_{i}";
            piece.transform.SetParent(arm, false);
            PropSnapSockets.TryMateTo(piece.transform, firstSocket, cursor);
            cursor = PropSnapSockets.FindSocket(piece.transform, nextSocket);
        }
    }

    /// <summary>
    ///     Measures the corner-to-first-cabinet joint and then each joint along the arm.
    /// </summary>
    /// <remarks>
    ///     THE AXIS HAS TO COME FROM THE ARM, and the socket pair from the corner. A corner's pivot sits in the
    ///     middle of a 0.78 m box, so the line from it to the first cabinet is a DIAGONAL; projecting two boxes
    ///     onto it reported a 1097 mm gap on a 10 mm joint. And the corner mates through its FRONT socket, not
    ///     its Right, so measuring corner.Right against the cabinet's Left compared two sockets never joined.
    /// </remarks>
    private static void MeasureArm(int cornerIndex, string armLabel, GameObject corner, string cornerSocketName,
        Transform arm, string firstCabinetSocket, string nextCabinetSocket, List<string> joints,
        ref float worstSocketGap, ref float worstOverlapErr)
    {
        if (arm.childCount == 0) return;

        var axis = RunAxis(arm);
        var cornerSocket = PropSnapSockets.FindSocket(corner.transform, cornerSocketName);
        var firstSocket = PropSnapSockets.FindSocket(arm.GetChild(0), firstCabinetSocket);
        var gap = cornerSocket != null && firstSocket != null
            ? Vector3.Distance(cornerSocket.position, firstSocket.position)
            : float.NaN;
        var overlap = Mathf.Min(Extent(corner, axis, false), Extent(arm.GetChild(0).gameObject, axis, false)) -
                      Mathf.Max(Extent(corner, axis, true), Extent(arm.GetChild(0).gameObject, axis, true));
        // POSITIVE overlap means interpenetration here. The interval intersection is sign-invariant in
        // MAGNITUDE but flips sign with the axis, and with the axis taken along the direction of advance an
        // overlap comes out POSITIVE — the opposite of the "next.min - prev.max" convention used elsewhere in
        // this project. Negating it printed every good joint as -10.000 and inflated the error to 20.0007 mm,
        // which reads as a 30 mm overlap on a joint that is exactly right.
        var err = Mathf.Abs(overlap - 0.010f);

        worstSocketGap = Mathf.Max(worstSocketGap, gap);
        worstOverlapErr = Mathf.Max(worstOverlapErr, err);
        joints.Add($"  C{cornerIndex} {armLabel}0: socketGap={gap * 1000f:F4} mm  overlap={overlap * 1000f:F3} mm  " +
                   $"err={err * 1000f:F4} mm");

        for (var i = 1; i < arm.childCount; i++)
        {
            var previous = arm.GetChild(i - 1).gameObject;
            var piece = arm.GetChild(i).gameObject;
            var from = PropSnapSockets.FindSocket(previous.transform,
                armLabel == "A" ? PropSnapSockets.SocketLeft : PropSnapSockets.SocketRight);
            var to = PropSnapSockets.FindSocket(piece.transform,
                armLabel == "A" ? PropSnapSockets.SocketRight : PropSnapSockets.SocketLeft);
            var stepGap = from != null && to != null ? Vector3.Distance(from.position, to.position) : float.NaN;

            var stepOverlap = Mathf.Min(Extent(previous, axis, false), Extent(piece, axis, false)) -
                              Mathf.Max(Extent(previous, axis, true), Extent(piece, axis, true));
            var stepErr = Mathf.Abs(stepOverlap - 0.010f);

            worstSocketGap = Mathf.Max(worstSocketGap, stepGap);
            worstOverlapErr = Mathf.Max(worstOverlapErr, stepErr);
            joints.Add($"  C{cornerIndex} {armLabel}{i}: socketGap={stepGap * 1000f:F4} mm  " +
                       $"overlap={stepOverlap * 1000f:F3} mm  err={stepErr * 1000f:F4} mm");
        }
    }

    private static float ArmWallError(Transform arm, Vector3 wallPoint, Vector3 normal)
    {
        var worst = 0f;
        for (var i = 0; i < arm.childCount; i++)
            worst = Mathf.Max(worst,
                PlaneDistance(arm.GetChild(i).gameObject, PropSnapSockets.SocketBack, wallPoint, normal));

        return worst;
    }

    /// <summary>The direction a run advances, taken from two of ITS OWN pieces rather than from the corner.</summary>
    private static Vector3 RunAxis(Transform arm)
    {
        if (arm.childCount >= 2)
            return (arm.GetChild(1).position - arm.GetChild(0).position).normalized;

        return arm.childCount == 1 ? -arm.GetChild(0).right : Vector3.right;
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

    private static float PlaneDistance(GameObject piece, string socketName, Vector3 planePoint, Vector3 normal)
    {
        var socket = PropSnapSockets.FindSocket(piece.transform, socketName);
        if (socket == null) return float.NaN;
        return Mathf.Abs(Vector3.Dot(socket.position - planePoint, normal));
    }

    private static void BuildShell(Scene scene)
    {
        var span = RoomHalf * 2f;
        Slab(scene, "Floor", new Vector3(0f, -0.05f, 0f),
            new Vector3(span + WallThickness * 2f, 0.1f, span + WallThickness * 2f));

        Slab(scene, "Wall_-Z", new Vector3(0f, 1.5f, -RoomHalf - WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_+Z", new Vector3(0f, 1.5f, RoomHalf + WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_-X", new Vector3(-RoomHalf - WallThickness * 0.5f, 1.5f, 0f),
            new Vector3(WallThickness, 3f, span));
        Slab(scene, "Wall_+X", new Vector3(RoomHalf + WallThickness * 0.5f, 1.5f, 0f),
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
        // High enough to hold all four corners: a 12 m room at 8.5 m with a 60 degree lens sees under 10 m, which
        // framed only the two far turns and cut the near two off entirely.
        camera.transform.SetPositionAndRotation(new Vector3(0f, 15.5f, 0.4f), Quaternion.Euler(84f, 0f, 0f));
        camera.fieldOfView = 55f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 300f;

        var key = new GameObject("KeyLight");
        SceneManager.MoveGameObjectToScene(key, scene);
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.15f;
        keyLight.transform.rotation = Quaternion.Euler(52f, 34f, 0f);

        var fill = new GameObject("FillLight");
        SceneManager.MoveGameObjectToScene(fill, scene);
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.35f;
        fillLight.transform.rotation = Quaternion.Euler(28f, 220f, 0f);
    }
}
