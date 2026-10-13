// FULL KITCHEN RUN: every sink unit, the corner turn, and the upper cupboards — in one run.
//
// The base arm along wall A is a GALLERY OF ALL SEVEN SINK UNITS (CabinetBase_A_Sink .. G_Sink), so every sink
// variant is exercised in one chain rather than one per run. They are the widest pieces in the set (0.8415 m
// against 0.4207) and each family differs slightly, so a run of nothing but sinks is the hardest test of the
// per-piece pitch measurement: if the tool assumed one width, the run would drift by centimetres over seven
// units.
//
// The corner sits at the room corner the assignment rule says is valid for these meshes: a corner's wall faces
// are its local +Z and +X, and at (-X, -Z) that works with the back on the Z wall. See BuildCupboardTurnTest for
// why two of the four room corners cannot take one at all.
//
// Joints are measured in a POST-PASS per arm, because the run axis has to come from two of that arm's own
// pieces. Measuring inline used the corner-to-first-cabinet line, which for a 0.78 m corner box is a DIAGONAL,
// and projected two large boxes onto it.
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

public static class BuildFullKitchenRun
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/FullKitchenRun.unity";
    private const string OutFile = "artifacts/full-kitchen-run.txt";

    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private const string BaseCorner = K + "CabinetBase_ACorner01 Variant.prefab";
    private const string WallCorner = K + "CabinetWall_ACorner02 Variant.prefab";

    /// <summary>Every sink unit in the set, one per style family — the whole gallery, in order.</summary>
    private static readonly string[] AllSinks =
    {
        K + "CabinetBase_A_Sink Variant.prefab",
        K + "CabinetBase_B_Sink Variant.prefab",
        K + "CabinetBase_C_Sink Variant.prefab",
        K + "CabinetBase_D_Sink Variant.prefab",
        K + "CabinetBase_E_Sink Variant.prefab",
        K + "CabinetBase_F_Sink Variant.prefab",
        K + "CabinetBase_G_Sink Variant.prefab",
    };

    private static readonly string[] BaseStraights =
    {
        K + "CabinetBase_A02 Variant.prefab",
        K + "CabinetBase_C03 Variant.prefab",
        K + "CabinetBase_E01 Variant.prefab",
    };

    private static readonly string[] WallStraights =
    {
        K + "CabinetWall_A05 Variant.prefab",
        K + "CabinetWall_A06 Variant.prefab",
        K + "CabinetWall_C05 Variant.prefab",
        K + "CabinetWall_E06 Variant.prefab",
        K + "CabinetWall_G05 Variant.prefab",
    };

    private const float RoomHalf = 6f;
    private const float WallThickness = 0.1f;
    private const float Splashback = 0.600f;

    private static readonly Vector3 WallPointA = new(0f, 0f, -RoomHalf);
    private static readonly Vector3 WallPointB = new(-RoomHalf, 0f, 0f);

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
        var parent = new GameObject("FullKitchen");
        SceneManager.MoveGameObjectToScene(parent, scene);

        // The corner's wall faces are local +Z and +X; at this room corner the back goes on the Z wall.
        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);

        var corner = Instantiate(BaseCorner, "Corner_Base", parent.transform, scene);
        if (!PropSnapSockets.TrySeatSocketOnPlane(corner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, rotation)) return "!! base corner has no back socket";
        if (!PropSnapSockets.TrySeatSocketOnPlane(corner.transform, PropSnapSockets.SocketWallRight, WallPointB,
                Vector3.right, rotation)) return "!! base corner has no WallRight socket";

        var joints = new List<string>(48);
        var stats = new Stats();
        var sinkPitches = new List<string>(8);

        // ── BASE ARM A: the whole sink gallery, chained Right-onto-Left so it advances away from the corner ──
        var armA = new GameObject("Base_ArmA_sinkGallery");
        armA.transform.SetParent(parent.transform, false);
        var cursor = PropSnapSockets.FindSocket(corner.transform, PropSnapSockets.SocketLeft);

        foreach (var sinkPath in AllSinks)
        {
            var sinkPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(sinkPath);
            if (sinkPrefab == null) return "!! missing " + sinkPath;

            var before = sinkPrefab.transform.position;
            var piece = Instantiate(sinkPath, sinkPrefab.name.Replace(" Variant", string.Empty), armA.transform,
                scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, cursor))
                return "!! sink gallery mate failed";

            PropSnapSockets.TryGetRunPitch(sinkPrefab.transform, out var pitch);
            sinkPitches.Add($"{sinkPrefab.name.Replace(" Variant", string.Empty)}={pitch:F4}");

            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketLeft);
            _ = before;
        }

        // ── BASE ARM B: the short return, off the corner's front socket ──────────────────────────────────
        var armB = new GameObject("Base_ArmB");
        armB.transform.SetParent(parent.transform, false);
        cursor = PropSnapSockets.FindSocket(corner.transform, PropSnapSockets.SocketFrontRight);
        for (var i = 0; i < BaseStraights.Length; i++)
        {
            var piece = Instantiate(BaseStraights[i], $"BaseB_{i}", armB.transform, scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketLeft, cursor))
                return "!! base arm B mate failed";

            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketRight);
        }

        // ── WALL LAYER: upper cupboards over the same L, a splashback above the counter ──────────────────
        var counterY = TopOf(armA.transform);
        var undersideY = counterY + Splashback;

        var wallCorner = Instantiate(WallCorner, "Corner_Wall", parent.transform, scene);
        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, rotation)) return "!! wall corner has no back socket";
        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketWallRight,
                WallPointB, Vector3.right, rotation)) return "!! wall corner has no WallRight socket";
        if (!PropSnapSockets.TrySetSocketHeight(wallCorner.transform, PropSnapSockets.SocketBack, undersideY))
            return "!! could not set the wall corner height";

        var wallArmA = new GameObject("Wall_ArmA");
        wallArmA.transform.SetParent(parent.transform, false);
        cursor = PropSnapSockets.FindSocket(wallCorner.transform, PropSnapSockets.SocketLeft);
        foreach (var path in WallStraights)
        {
            var piece = Instantiate(path, $"WallA_{wallArmA.transform.childCount}", wallArmA.transform, scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, cursor))
                return "!! wall arm A mate failed";

            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketLeft);
        }

        var wallArmB = new GameObject("Wall_ArmB");
        wallArmB.transform.SetParent(parent.transform, false);
        cursor = PropSnapSockets.FindSocket(wallCorner.transform, PropSnapSockets.SocketFrontRight);
        for (var i = 0; i < 3; i++)
        {
            var piece = Instantiate(WallStraights[i], $"WallB_{i}", wallArmB.transform, scene);
            if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketLeft, cursor))
                return "!! wall arm B mate failed";

            cursor = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketRight);
        }

        // ── MEASURE, per arm, now that every arm has its own two pieces to take an axis from ────────────
        MeasureArm("A", corner, PropSnapSockets.SocketLeft, armA.transform, PropSnapSockets.SocketRight,
            PropSnapSockets.SocketLeft, joints, stats);
        MeasureArm("B", corner, PropSnapSockets.SocketFrontRight, armB.transform, PropSnapSockets.SocketLeft,
            PropSnapSockets.SocketRight, joints, stats);
        MeasureArm("WA", wallCorner, PropSnapSockets.SocketLeft, wallArmA.transform, PropSnapSockets.SocketRight,
            PropSnapSockets.SocketLeft, joints, stats);
        MeasureArm("WB", wallCorner, PropSnapSockets.SocketFrontRight, wallArmB.transform,
            PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight, joints, stats);

        stats.WorstAngle = Mathf.Max(stats.WorstAngle,
            Mathf.Abs(90f - Vector3.Angle(RunAxis(armA.transform), RunAxis(armB.transform))));
        stats.WorstAngle = Mathf.Max(stats.WorstAngle,
            Mathf.Abs(90f - Vector3.Angle(RunAxis(wallArmA.transform), RunAxis(wallArmB.transform))));

        AddCameraAndLight(scene);

        report.AppendLine($"══ SINK GALLERY — all {AllSinks.Length} sink units chained in one run ══");
        report.AppendLine("   " + string.Join("  ", sinkPitches));
        report.AppendLine($"   gallery length = {SumPitch(armA.transform):F4} m");
        report.AppendLine();
        report.AppendLine($"BASE: corner + {armA.transform.childCount} sinks + {armB.transform.childCount} straights");
        report.AppendLine($"  turn angle = {Vector3.Angle(RunAxis(armA.transform), RunAxis(armB.transform)):F5} deg");
        report.AppendLine($"WALL: corner + {wallArmA.transform.childCount} + {wallArmB.transform.childCount} cupboards");
        report.AppendLine($"  turn angle = " +
                          $"{Vector3.Angle(RunAxis(wallArmA.transform), RunAxis(wallArmB.transform)):F5} deg");
        report.AppendLine($"  counter top y = {counterY:F4} m, splashback = {Splashback:F3} m, " +
                          $"cupboard underside y = {undersideY:F4} m");
        report.AppendLine($"  cupboards stand {(BottomOf(wallArmA.transform) - counterY) * 1000f:F2} mm above the " +
                          $"counter, tops at {TopOf(wallArmA.transform):F4} m");
        report.AppendLine();
        report.AppendLine("══ JOINTS ══");
        foreach (var joint in joints) report.AppendLine(joint);

        report.AppendLine();
        report.AppendLine("══ WORST ACROSS THE WHOLE RUN ══");
        report.AppendLine($"joints={stats.Joints}");
        report.AppendLine($"worst socket gap       = {stats.WorstSocketGap * 1000f:F4} mm");
        report.AppendLine($"worst overlap error    = {stats.WorstOverlapErr * 1000f:F4} mm  (against the 10 mm target)");
        report.AppendLine($"worst back off wall    = {stats.WorstWall * 1000f:F4} mm   (base and wall, both arms)");
        report.AppendLine($"worst turn angle error = {stats.WorstAngle:F6} deg");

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

    private sealed class Stats
    {
        public int Joints;
        public float WorstSocketGap;
        public float WorstOverlapErr;
        public float WorstWall;
        public float WorstAngle;
    }

    /// <summary>
    ///     Measures the corner-to-first-cabinet joint and every joint along the arm, using the arm's own axis.
    /// </summary>
    private static void MeasureArm(string label, GameObject corner, string cornerSocketName, Transform arm,
        string firstPieceSocket, string nextPieceSocket, List<string> joints, Stats stats)
    {
        if (arm.childCount == 0) return;
        var axis = RunAxis(arm);

        Add(label + "0", corner, cornerSocketName, arm.GetChild(0).gameObject, firstPieceSocket, axis, joints,
            stats, firstIsCorner: true);

        for (var i = 1; i < arm.childCount; i++)
        {
            // The pair that is actually mated inside an arm is (prev.Left, next.Right) for arm A and
            // (prev.Right, next.Left) for arm B — NOT prev.Left against next.Left. Getting that wrong compared
            // two sockets a whole cabinet apart and reported an 831 mm "gap" on a joint that is 10 mm.
            var from = label == "WA" || label == "A" ? PropSnapSockets.SocketLeft : PropSnapSockets.SocketRight;
            Add($"{label}{i}", arm.GetChild(i - 1).gameObject, from, arm.GetChild(i).gameObject,
                firstPieceSocket, axis, joints, stats, firstIsCorner: false);
        }
    }

    private static void Add(string label, GameObject first, string firstSocket, GameObject second,
        string secondSocket, Vector3 axis, List<string> joints, Stats stats, bool firstIsCorner)
    {
        var a = PropSnapSockets.FindSocket(first.transform, firstSocket);
        var b = PropSnapSockets.FindSocket(second.transform, secondSocket);
        var gap = a != null && b != null ? Vector3.Distance(a.position, b.position) : float.NaN;

        var overlap = Mathf.Min(Extent(first, axis, false), Extent(second, axis, false)) -
                      Mathf.Max(Extent(first, axis, true), Extent(second, axis, true));
        var err = Mathf.Abs(overlap - 0.010f);

        stats.Joints++;
        stats.WorstSocketGap = Mathf.Max(stats.WorstSocketGap, gap);
        stats.WorstOverlapErr = Mathf.Max(stats.WorstOverlapErr, err);

        // The CORNER spans both walls, so measuring its back against the arm's wall reports half its width —
        // 390 mm of "off wall" on a piece that is seated at 0.0000 mm on both. Only arm pieces are checked here;
        // the corner is verified where it is seated.
        var wall = WallError(second, axis);
        if (!firstIsCorner) wall = Mathf.Max(wall, WallError(first, axis));
        stats.WorstWall = Mathf.Max(stats.WorstWall, wall);

        joints.Add($"  {label,-4}: socketGap={gap * 1000f:F4} mm  overlap={overlap * 1000f:F3} mm  " +
                   $"err={err * 1000f:F4} mm");
    }

    /// <summary>Distance from a piece's back socket to whichever of the two walls its arm runs along.</summary>
    private static float WallError(GameObject piece, Vector3 axis)
    {
        var back = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketBack);
        if (back == null) return float.NaN;

        // Arm A runs along X, so it stands on wall A (-Z); arm B runs along Z, so it stands on wall B (-X).
        var onWallA = Mathf.Abs(Vector3.Dot(axis, Vector3.right)) > 0.5f;
        var wallPoint = onWallA ? WallPointA : WallPointB;
        var normal = onWallA ? Vector3.forward : Vector3.right;
        return Mathf.Abs(Vector3.Dot(back.position - wallPoint, normal));
    }

    private static Vector3 RunAxis(Transform arm) =>
        arm.childCount >= 2 ? (arm.GetChild(1).position - arm.GetChild(0).position).normalized : Vector3.right;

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

    private static float SumPitch(Transform arm)
    {
        var total = 0f;
        for (var i = 0; i < arm.childCount; i++)
            if (PropSnapSockets.TryGetRunPitch(arm.GetChild(i), out var pitch))
                total += pitch;

        return total;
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

    private static GameObject Instantiate(string path, string name, Transform parent, Scene scene)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.name = name;
        go.transform.SetParent(parent, false);
        return go;
    }

    private static void BuildShell(Scene scene)
    {
        var span = RoomHalf * 2f;
        Slab(scene, "Floor", new Vector3(0f, -0.05f, 0f),
            new Vector3(span + WallThickness * 2f, 0.1f, span + WallThickness * 2f));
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

    private static void AddCameraAndLight(Scene scene)
    {
        var cameraObject = new GameObject("TestCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.tag = "MainCamera";
        camera.transform.SetPositionAndRotation(new Vector3(4.6f, 1.95f, 3.1f), Quaternion.Euler(6f, 224f, 0f));
        camera.fieldOfView = 62f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 300f;

        var key = new GameObject("KeyLight");
        SceneManager.MoveGameObjectToScene(key, scene);
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.15f;
        keyLight.transform.rotation = Quaternion.Euler(50f, 34f, 0f);

        var fill = new GameObject("FillLight");
        SceneManager.MoveGameObjectToScene(fill, scene);
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.35f;
        fillLight.transform.rotation = Quaternion.Euler(28f, 220f, 0f);
    }
}
