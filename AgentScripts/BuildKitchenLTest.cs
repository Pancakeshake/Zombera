// Builds an L-SHAPED run: a run along one wall, a corner unit in the corner, and a second run along the
// perpendicular wall — joined ONLY by sockets, with the 90-degree turn coming out of the socket normals rather
// than out of a hardcoded rotation.
//
// WHY THE CHAIN RUNS THE WAY IT DOES. A straight cabinet's facing and its run direction are tied together: put
// the back on wall A (facing +Z) and the cabinet's local +X maps to world -X, so a Left-onto-Right chain
// advances in -X. Filling an L outward from a corner therefore has to chain the OTHER way — Right onto Left —
// to advance in +X. That is not a workaround; the mate maths is symmetric and the sockets already support it.
//
// The corner itself is placed deterministically from its measured bounds, because a corner unit is the one piece
// whose position is fixed by the room rather than by a neighbour: its back plane goes on one wall and its
// wall-side X face on the other.
//
// Built in place (see BuildKitchenSocketSnapTest for why saving over a loaded scene path fails).
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class BuildKitchenLTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/KitchenSocketLTurnTest.unity";
    private const string OutFile = "artifacts/kitchen-l-turn.txt";

    private const string StraightA = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_A01 Variant.prefab";
    private const string StraightB = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_A02 Variant.prefab";
    private const string CornerPath = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_ACorner01 Variant.prefab";
    private const string WallCorner = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetWall_ACorner02 Variant.prefab";
    private const string WallA05 = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetWall_A05 Variant.prefab";
    private const string WallA06 = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetWall_A06 Variant.prefab";
    private const string WallA07 = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetWall_A07 Variant.prefab";

    private const int Seed = 4242;
    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;

    /// <summary>Corner of the room the L is built into: wall A on -Z, wall B on -X.</summary>
    private static readonly Vector3 WallPointA = new(0f, 0f, -RoomHalf);
    private static readonly Vector3 WallPointB = new(-RoomHalf, 0f, 0f);

    public static string Run()
    {
        var straightA = AssetDatabase.LoadAssetAtPath<GameObject>(StraightA);
        var straightB = AssetDatabase.LoadAssetAtPath<GameObject>(StraightB);
        var cornerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CornerPath);
        if (straightA == null || straightB == null || cornerPrefab == null) return "!! missing prefab";

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;
            return $"!! '{open.name}' has unsaved changes. Save or close it, then rebuild.";
        }

        var report = new StringBuilder(4096);
        var random = new System.Random(Seed);

        var exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
        var scene = exists
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (var existing in scene.GetRootGameObjects())
            Object.DestroyImmediate(existing);

        BuildShell(scene);

        var root = new GameObject("KitchenL");
        SceneManager.MoveGameObjectToScene(root, scene);

        // Rotating a cabinet 180 about Y puts its back (-Z local) on wall A's -Z and makes its local +Z face
        // the wall-side one, which is what the corner needs for BOTH of its walls.
        var alongWallA = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var alongWallB = Quaternion.LookRotation(new Vector3(-1f, 0f, 0f), Vector3.up);

        var corner = (GameObject)PrefabUtility.InstantiatePrefab(cornerPrefab, scene);
        corner.name = "Corner_ACorner01";
        corner.transform.SetParent(root.transform, false);

        if (!CornerBounds(corner, out var cMin, out var cMax)) return "!! corner has no renderers";

        // Back plane onto wall A, and the local +X face onto wall B. Seated from the WALL SOCKETS rather than
        // from arithmetic on measured bounds: one call per wall, and the two constraints together fix the piece.
        // The previous version computed the offsets by hand and seated the corner 0.7805 m outside the room,
        // because its pivot sits on its local X-MIN face — the opposite end from the straight cabinets.
        if (!PropSnapSockets.TrySeatSocketOnPlane(corner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, alongWallA))
            return "!! corner has no back socket";

        if (!PropSnapSockets.TrySeatSocketOnPlane(corner.transform, PropSnapSockets.SocketWallRight, WallPointB,
                Vector3.right, alongWallA))
            return "!! corner has no WallRight socket";

        report.AppendLine($"seed={Seed} corner origin={corner.transform.position} " +
                          $"bounds X=[{cMin.x:F4},{cMax.x:F4}] Z=[{cMin.z:F4},{cMax.z:F4}]");
        report.AppendLine($"corner seated: back off wall A = " +
                          $"{SocketPlaneDistance(corner, PropSnapSockets.SocketBack, WallPointA, Vector3.forward) * 1000f:F4} mm, " +
                          $"wallRight off wall B = " +
                          $"{SocketPlaneDistance(corner, PropSnapSockets.SocketWallRight, WallPointB, Vector3.right) * 1000f:F4} mm");
        report.AppendLine();

        var joints = new List<string>(16);
        var worstOverlap = 0f;
        var bestOverlap = float.MaxValue;

        // RUN A along wall A, extending +X from the corner: chain Right onto Left so the run advances +X.
        var runA = new GameObject("RunA_alongWallA");
        runA.transform.SetParent(root.transform, false);
        var cornerLeft = PropSnapSockets.FindSocket(corner.transform, PropSnapSockets.SocketLeft);
        if (cornerLeft == null) return "!! corner has no Left socket";

        var wallA = new List<GameObject>(8);
        var previous = corner;
        var cursorSocket = cornerLeft;
        var lengthA = 0f;

        for (var guard = 0; guard < 32; guard++)
        {
            var prefab = random.Next(2) == 0 ? straightA : straightB;
            if (!PropSnapSockets.TryGetRunPitch(prefab.transform, out var pitch)) break;
            if (lengthA + pitch > 2.4f) break;

            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"A_{wallA.Count:D2}_{prefab.name.Replace(" Variant", string.Empty)}";
            piece.transform.SetParent(runA.transform, false);

            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, cursorSocket))
                return "!! run A mate failed";

            wallA.Add(piece);
            previous = piece;
            cursorSocket = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketLeft);
            lengthA += pitch;
        }

        // RUN B along wall B, extending +Z from the corner: the normal Left-onto-Right chain advances +Z.
        var runB = new GameObject("RunB_alongWallB");
        runB.transform.SetParent(root.transform, false);
        var cornerFront = PropSnapSockets.FindSocket(corner.transform, PropSnapSockets.SocketFrontRight);
        if (cornerFront == null) return "!! corner has no FrontRight socket";

        var wallB = new List<GameObject>(8);
        cursorSocket = cornerFront;
        previous = corner;
        var lengthB = 0f;

        for (var guard = 0; guard < 32; guard++)
        {
            var prefab = random.Next(2) == 0 ? straightA : straightB;
            if (!PropSnapSockets.TryGetRunPitch(prefab.transform, out var pitch)) break;
            if (lengthB + pitch > 1.7f) break;

            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"B_{wallB.Count:D2}_{prefab.name.Replace(" Variant", string.Empty)}";
            piece.transform.SetParent(runB.transform, false);

            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketLeft, cursorSocket))
                return "!! run B mate failed";

            wallB.Add(piece);
            previous = piece;
            cursorSocket = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketRight);
            lengthB += pitch;
        }

        AddCameraAndLight(scene, corner);

        ReportRun("A", corner, wallA, joints, ref bestOverlap, ref worstOverlap);
        ReportRun("B", corner, wallB, joints, ref bestOverlap, ref worstOverlap);

        // ── WALL LAYER ───────────────────────────────────────────────────────────────────────────────────
        // The same run-and-turn logic, one storey up. Every height here comes off the sockets: a wall cabinet's
        // sockets sit on its UNDERSIDE (its pivot is the hanging rail at its top), so setting a socket's height
        // IS setting the mounting height.
        const float splashback = 0.600f;   // standard gap between benchtop and overhead cupboards

        var counterY = TopOf(wallA);
        var undersideY = counterY + splashback;

        var wallCornerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WallCorner);
        if (wallCornerPrefab == null) return "!! missing " + WallCorner;

        var wallRoot = new GameObject("KitchenL_Wall");
        wallRoot.transform.SetParent(root.transform, false);

        var wallCorner = (GameObject)PrefabUtility.InstantiatePrefab(wallCornerPrefab, scene);
        wallCorner.name = "WallCorner_ACorner02";
        wallCorner.transform.SetParent(wallRoot.transform, false);

        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, alongWallA))
            return "!! wall corner has no back socket";

        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketWallRight,
                WallPointB, Vector3.right, alongWallA))
            return "!! wall corner has no WallRight socket";

        // Seat the two walls first, then raise the whole assembly: the two are independent constraints.
        if (!PropSnapSockets.TrySetSocketHeight(wallCorner.transform, PropSnapSockets.SocketBack, undersideY))
            return "!! could not set the wall corner's height";

        report.AppendLine();
        report.AppendLine($"WALL LAYER: counter top y={counterY:F4} m, splashback={splashback:F3} m, " +
                          $"wall underside y={undersideY:F4} m");
        report.AppendLine($"wall corner seated: back off wall A = " +
                          $"{SocketPlaneDistance(wallCorner, PropSnapSockets.SocketBack, WallPointA, Vector3.forward) * 1000f:F4} mm, " +
                          $"wallRight off wall B = " +
                          $"{SocketPlaneDistance(wallCorner, PropSnapSockets.SocketWallRight, WallPointB, Vector3.right) * 1000f:F4} mm");

        var wallAStraights = new List<GameObject>(8);
        var wallBStraights = new List<GameObject>(8);
        var wallPrefabs = new[] { WallA05, WallA06, WallA07 };

        cursorSocket = PropSnapSockets.FindSocket(wallCorner.transform, PropSnapSockets.SocketLeft);
        if (cursorSocket == null) return "!! wall corner has no Left socket";

        var wallLengthA = 0f;
        for (var guard = 0; guard < 32; guard++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(wallPrefabs[random.Next(wallPrefabs.Length)]);
            if (prefab == null) break;
            if (!PropSnapSockets.TryGetRunPitch(prefab.transform, out var pitch)) break;
            if (wallLengthA + pitch > 2.4f) break;

            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"WallA_{wallAStraights.Count:D2}_{prefab.name.Replace(" Variant", string.Empty)}";
            piece.transform.SetParent(wallRoot.transform, false);

            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, cursorSocket))
                return "!! wall run A mate failed";

            wallAStraights.Add(piece);
            cursorSocket = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketLeft);
            wallLengthA += pitch;
        }

        cursorSocket = PropSnapSockets.FindSocket(wallCorner.transform, PropSnapSockets.SocketFrontRight);
        if (cursorSocket == null) return "!! wall corner has no FrontRight socket";

        var wallLengthB = 0f;
        for (var guard = 0; guard < 32; guard++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(wallPrefabs[random.Next(wallPrefabs.Length)]);
            if (prefab == null) break;
            if (!PropSnapSockets.TryGetRunPitch(prefab.transform, out var pitch)) break;
            if (wallLengthB + pitch > 1.6f) break;

            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"WallB_{wallBStraights.Count:D2}_{prefab.name.Replace(" Variant", string.Empty)}";
            piece.transform.SetParent(wallRoot.transform, false);

            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketLeft, cursorSocket))
                return "!! wall run B mate failed";

            wallBStraights.Add(piece);
            cursorSocket = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketRight);
            wallLengthB += pitch;
        }

        ReportRun("W-A", wallCorner, wallAStraights, joints, ref bestOverlap, ref worstOverlap);
        ReportRun("W-B", wallCorner, wallBStraights, joints, ref bestOverlap, ref worstOverlap);

        var wallAxisA = wallAStraights.Count > 0 ? wallAStraights[0].transform.right : Vector3.zero;
        var wallAxisB = wallBStraights.Count > 0 ? wallBStraights[0].transform.right : Vector3.zero;

        report.AppendLine();
        report.AppendLine($"WALL RUN A: {wallAStraights.Count} cabinets, {wallLengthA:F3} m   " +
                          $"WALL RUN B: {wallBStraights.Count} cabinets, {wallLengthB:F3} m");
        report.AppendLine($"wall turn angle = {Vector3.Angle(wallAxisA, wallAxisB):F5} deg  (expect 90)");
        report.AppendLine($"wall cabinets stand {(BottomOf(wallAStraights) - counterY) * 1000f:F2} mm above the " +
                          $"counter top, tops at {TopOf(wallAStraights):F4} m");

        var worstWallOffWall = 0f;
        foreach (var piece in wallAStraights)
            worstWallOffWall = Mathf.Max(worstWallOffWall,
                SocketPlaneDistance(piece, PropSnapSockets.SocketBack, WallPointA, Vector3.forward));
        foreach (var piece in wallBStraights)
            worstWallOffWall = Mathf.Max(worstWallOffWall,
                SocketPlaneDistance(piece, PropSnapSockets.SocketBack, WallPointB, Vector3.right));
        report.AppendLine($"worst wall-cabinet back off wall = {worstWallOffWall * 1000f:F3} mm");

        report.AppendLine($"RUN A: {wallA.Count} cabinets, length {lengthA:F3} m");
        report.AppendLine($"RUN B: {wallB.Count} cabinets, length {lengthB:F3} m");
        report.AppendLine();
        foreach (var joint in joints) report.AppendLine(joint);

        // The turn itself: run A's own axis against run B's own axis.
        var axisA = wallA.Count > 0 ? wallA[0].transform.right : Vector3.zero;
        var axisB = wallB.Count > 0 ? wallB[0].transform.right : Vector3.zero;
        report.AppendLine();
        report.AppendLine($"run A axis={axisA}  run B axis={axisB}");
        report.AppendLine($"TURN ANGLE = {Vector3.Angle(axisA, axisB):F5} deg  (expect 90)");
        report.AppendLine($"joint overlap range = {bestOverlap * 1000f:F3} .. {worstOverlap * 1000f:F3} mm " +
                          "(expect 10.000)");

        // Backs on their walls: every piece, both runs, measured off the wall plane it should be sitting on.
        var worstOffWall = 0f;
        foreach (var piece in wallA) worstOffWall = Mathf.Max(worstOffWall, OffWall(piece, WallPointA, Vector3.forward));
        foreach (var piece in wallB) worstOffWall = Mathf.Max(worstOffWall, OffWall(piece, WallPointB, Vector3.right));
        report.AppendLine($"worst back off wall = {worstOffWall * 1000f:F3} mm");

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = exists ? EditorSceneManager.SaveScene(scene) : EditorSceneManager.SaveScene(scene, ScenePath);
        report.AppendLine();
        report.AppendLine($"scene saved={saved} path={scene.path} objects={scene.rootCount}");

        Selection.activeGameObject = corner;
        SceneView.lastActiveSceneView?.FrameSelected();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    /// <summary>Highest point reached by a set of pieces — for the base run, the counter surface.</summary>
    private static float TopOf(List<GameObject> pieces)
    {
        if (pieces.Count == 0) return float.NaN;

        var top = float.MinValue;
        foreach (var piece in pieces)
            foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
                top = Mathf.Max(top, renderer.bounds.max.y);

        return top;
    }

    /// <summary>Lowest point reached by a set of pieces — for the wall run, the underside.</summary>
    private static float BottomOf(List<GameObject> pieces)
    {
        if (pieces.Count == 0) return float.NaN;

        var bottom = float.MaxValue;
        foreach (var piece in pieces)
            foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
                bottom = Mathf.Min(bottom, renderer.bounds.min.y);

        return bottom;
    }

    /// <summary>Distance from a named socket to a wall plane it is supposed to be resting on.</summary>
    private static float SocketPlaneDistance(GameObject piece, string socketName, Vector3 wallPoint,
        Vector3 normal)
    {
        var socket = PropSnapSockets.FindSocket(piece.transform, socketName);
        if (socket == null) return float.NaN;
        return Mathf.Abs(Vector3.Dot(socket.position - wallPoint, normal));
    }

    /// <summary>Distance from a piece's BACK socket to the wall plane it should be resting on.</summary>
    private static float OffWall(GameObject piece, Vector3 wallPoint, Vector3 normal) =>
        SocketPlaneDistance(piece, PropSnapSockets.SocketBack, wallPoint, normal);

    /// <summary>
    ///     How much two pieces' footprints overlap ALONG A GIVEN AXIS. Positive is interpenetration, negative a
    ///     gap.
    /// </summary>
    /// <remarks>
    ///     INTERVAL INTERSECTION, NOT <c>next.min − prev.max</c>, AND THE AXIS IS PASSED IN, NOT DERIVED FROM THE
    ///     TWO ORIGINS. Both shortcuts failed at the corner. The subtraction assumes the pieces advance along the
    ///     axis in a fixed order, which is false when a run is chained OUTWARD from the corner — the run goes
    ///     +X while each cabinet's own axis points −X. Deriving the axis from origin-to-origin is worse still:
    ///     the corner's pivot sits in the middle of a 780 mm box, so the line between it and the first run
    ///     cabinet is a DIAGONAL, and projecting two large boxes onto a diagonal reported a 220 mm overlap on a
    ///     joint that is really 10 mm.
    /// </remarks>
    private static float MeasureOverlap(GameObject first, GameObject second, Vector3 axis)
    {
        var firstMin = Extent(first, axis, true);
        var firstMax = Extent(first, axis, false);
        var secondMin = Extent(second, axis, true);
        var secondMax = Extent(second, axis, false);

        return Mathf.Min(firstMax, secondMax) - Mathf.Max(firstMin, secondMin);
    }

    /// <summary>
    ///     Measures a finished run: the joint from the corner into the first cabinet, then every joint along it.
    ///     Done AFTER the run exists so the axis comes from two real neighbours rather than from the corner.
    /// </summary>
    private static void ReportRun(string label, GameObject corner, List<GameObject> pieces,
        List<string> joints, ref float best, ref float worst)
    {
        if (pieces.Count == 0) return;

        var axis = pieces.Count >= 2
            ? (pieces[1].transform.position - pieces[0].transform.position).normalized
            : pieces[0].transform.right;

        var cornerOverlap = MeasureOverlap(corner, pieces[0], axis);
        joints.Add($"  corner->{label}0: overlap={cornerOverlap * 1000f:F3} mm");
        best = Mathf.Min(best, cornerOverlap);
        worst = Mathf.Max(worst, cornerOverlap);

        for (var i = 1; i < pieces.Count; i++)
        {
            var overlap = MeasureOverlap(pieces[i - 1], pieces[i], axis);
            joints.Add($"  {label} {i - 1}->{i}: overlap={overlap * 1000f:F3} mm");
            best = Mathf.Min(best, overlap);
            worst = Mathf.Max(worst, overlap);
        }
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

    private static bool CornerBounds(GameObject instance, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var renderers = instance.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return false;

        var toLocal = instance.transform.worldToLocalMatrix;
        foreach (var renderer in renderers)
        {
            var local = renderer.localBounds;
            var matrix = toLocal * renderer.transform.localToWorldMatrix;

            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var inLocal = matrix.MultiplyPoint3x4(point);
                min = Vector3.Min(min, inLocal);
                max = Vector3.Max(max, inLocal);
            }
        }

        return true;
    }

    private static void BuildShell(Scene scene)
    {
        var span = RoomHalf * 2f;
        Slab(scene, "Floor", new Vector3(0f, -0.05f, 0f), new Vector3(span, 0.1f, span));

        // Walls A (-Z) and B (-X) are the ones the L stands against; the other two close the box.
        Slab(scene, "Wall_A_back", new Vector3(0f, 1.5f, -RoomHalf - WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_B_back", new Vector3(-RoomHalf - WallThickness * 0.5f, 1.5f, 0f),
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

    private static void AddCameraAndLight(Scene scene, GameObject corner)
    {
        // FRAMED FOR BOTH LEVELS. The first version looked steeply down at the corner to show the base run,
        // which put the wall cabinets entirely outside the frame — the render then came back byte-identical to
        // the base-only one, which reads like a stale image but was just a camera that could not see them.
        var eye = corner.transform.position + new Vector3(2.90f, 1.60f, 2.90f);
        var look = corner.transform.position + new Vector3(1.00f, 1.20f, 1.00f);

        var cameraObject = new GameObject("TestCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.tag = "MainCamera";
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye, Vector3.up));
        camera.fieldOfView = 68f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;

        var key = new GameObject("KeyLight");
        SceneManager.MoveGameObjectToScene(key, scene);
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.2f;
        keyLight.transform.rotation = Quaternion.Euler(48f, 36f, 0f);

        var fill = new GameObject("FillLight");
        SceneManager.MoveGameObjectToScene(fill, scene);
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.35f;
        fillLight.transform.rotation = Quaternion.Euler(28f, 220f, 0f);
    }
}
