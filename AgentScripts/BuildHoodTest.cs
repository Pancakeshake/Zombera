// A hob on a base cabinet with a hood under the wall cupboard above it — the two-level test.
//
// This is the case the sockets exist for: the hob is centred on a BASE cabinet and the hood hangs from a WALL
// cabinet, and those are two independent runs. What has to hold is that both end up on the same vertical axis.
//
// The wall cabinet's exhaust socket copies the hob socket's X/Z, so the alignment does not depend on the two runs
// happening to be stacked square — it holds because both sides were authored from the same datum.
//
// Verified three ways: the hood-to-cupboard socket coincidence, the hood's centre against the hob's centre in
// plan, and the hood's top plane against the cupboard's underside.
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

public static class BuildHoodTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/HoodTest.unity";
    private const string OutFile = "artifacts/hood-test.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private const string HobSocket = "SnapSocket_Hob";
    private const string ExhaustSocket = "SnapSocket_Exhaust";
    private const float Splashback = 0.600f;

    private static readonly string[] BaseRun =
    {
        K + "CabinetBase_A01 Variant.prefab",
        K + "CabinetBase_A02 Variant.prefab",
        K + "CabinetBase_A03 Variant.prefab",
        K + "CabinetBase_A04 Variant.prefab",
        K + "CabinetBase_A01 Variant.prefab",
    };

    private static readonly string[] WallRun =
    {
        K + "CabinetWall_A05 Variant.prefab",
        K + "CabinetWall_A06 Variant.prefab",
        K + "CabinetWall_A05 Variant.prefab",
    };

    private const string Hob = K + "GasStove01 Variant.prefab";
    private const string Hood = K + "KitchenExhaust03 Variant.prefab";

    /// <summary>Which base cabinet carries the hob, and which wall cabinet carries the hood.</summary>
    private const int HobOnBase = 2;
    private const int HoodOnWall = 2;

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;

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

        var report = new StringBuilder(4096);
        var exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
        var scene = exists
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);
        BuildShell(scene);

        var parent = new GameObject("HoodTest");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var wallPoint = new Vector3(0f, 0f, -RoomHalf);

        // ── BASE RUN with the hob ────────────────────────────────────────────────────────────────────────
        var baseArm = new GameObject("Base_Run");
        baseArm.transform.SetParent(parent.transform, false);
        var bases = Chain(BaseRun, baseArm.transform, scene, wallPoint + new Vector3(-1.05f, 0f, 0f), rotation);
        var counterY = TopOf(baseArm.transform);

        var hobPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Hob);
        var hob = (GameObject)PrefabUtility.InstantiatePrefab(hobPrefab, scene);
        hob.name = "Hob";
        hob.transform.SetParent(parent.transform, false);

        var hobTarget = PropSnapSockets.FindSocket(bases[HobOnBase].transform, HobSocket);
        if (hobTarget == null) return "!! base cabinet has no " + HobSocket;
        if (!PropSnapSockets.TryPlaceSocketAt(hob.transform, HobSocket, hobTarget.position, rotation))
            return "!! hob has no " + HobSocket;

        // ── WALL RUN with the hood ───────────────────────────────────────────────────────────────────────
        var wallArm = new GameObject("Wall_Run");
        wallArm.transform.SetParent(parent.transform, false);

        var undersideY = counterY + Splashback;
        // SAME start X as the base run, so the two chosen cabinets stack. Placing the runs at different X is
        // exactly what made the first attempt report a 428 mm misalignment - one whole cabinet pitch.
        var walls = Chain(WallRun, wallArm.transform, scene, wallPoint + new Vector3(-1.05f, 0f, 0f), rotation);

        // Each wall cabinet is lifted so its UNDERSIDE sits at the splashback height. The wall cabinets' Back
        // socket IS the underside (local y = -0.6296), so it is set to that height directly. Adding an offset for
        // the socket's own local Y double-counted it and put the cupboards BELOW the counter.
        foreach (var cabinet in walls)
        {
            if (!PropSnapSockets.TrySetSocketHeight(cabinet.transform, PropSnapSockets.SocketBack, undersideY))
                return "!! could not set wall cabinet height";
        }

        var hoodPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Hood);
        var hood = (GameObject)PrefabUtility.InstantiatePrefab(hoodPrefab, scene);
        hood.name = "Hood";
        hood.transform.SetParent(parent.transform, false);

        var hoodTarget = PropSnapSockets.FindSocket(walls[HoodOnWall].transform, ExhaustSocket);
        if (hoodTarget == null) return "!! wall cabinet has no " + ExhaustSocket;
        if (!PropSnapSockets.TryPlaceSocketAt(hood.transform, ExhaustSocket, hoodTarget.position, rotation))
            return "!! hood has no " + ExhaustSocket;

        var hoodSocket = PropSnapSockets.FindSocket(hood.transform, ExhaustSocket);
        var coincide = Vector3.Distance(hoodTarget.position, hoodSocket.position);

        AddCameraAndLight(scene);

        TryBounds(hob, out _, out var hobMax);
        TryBounds(hob, out var hobMin, out _);
        TryBounds(hood, out var hMin, out var hMax);
        TryBounds(walls[HoodOnWall], out var cMin, out _);

        var hobCentreX = (hobMin.x + hobMax.x) * 0.5f;
        var hobCentreZ = (hobMin.z + hobMax.z) * 0.5f;
        var hoodCentreX = (hMin.x + hMax.x) * 0.5f;
        var hoodCentreZ = (hMin.z + hMax.z) * 0.5f;

        report.AppendLine("══ HOOD TEST — a hob below, a hood under the cupboard above ══");
        report.AppendLine($"base run {BaseRun.Length} cabinets, wall run {WallRun.Length} cupboards");
        report.AppendLine($"counter top y = {counterY:F4}   cupboard underside y = {cMin.y:F4}   " +
                          $"splashback {(cMin.y - counterY) * 1000f:F1} mm");
        report.AppendLine();
        report.AppendLine($"hood/cupboard socket coincidence = {coincide * 1000f:F4} mm");
        report.AppendLine($"hood top y = {hMax.y:F4} vs cupboard underside y = {cMin.y:F4}  " +
                          $"(gap {(hMax.y - cMin.y) * 1000f:+0.0;-0.0;0.0} mm)");
        report.AppendLine();
        report.AppendLine($"ALIGNMENT of the hood over the hob (world XZ):");
        report.AppendLine($"  hob  centre X={hobCentreX:F4}  Z={hobCentreZ:F4}");
        report.AppendLine($"  hood centre X={hoodCentreX:F4}  Z={hoodCentreZ:F4}");
        report.AppendLine($"  MISALIGNMENT  X={(hoodCentreX - hobCentreX) * 1000f:+0.0;-0.0;0.0} mm  " +
                          $"Z={(hoodCentreZ - hobCentreZ) * 1000f:+0.0;-0.0;0.0} mm");
        report.AppendLine($"  hood clearance above the hob = {(hMin.y - hobMax.y) * 1000f:F1} mm");

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = exists ? EditorSceneManager.SaveScene(scene) : EditorSceneManager.SaveScene(scene, ScenePath);
        report.AppendLine();
        report.AppendLine($"scene saved={saved} path={scene.path} objects={scene.rootCount}");

        Selection.activeGameObject = hood;
        SceneView.lastActiveSceneView?.FrameSelected();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static GameObject[] Chain(string[] paths, Transform parent, Scene scene, Vector3 start,
        Quaternion rotation)
    {
        var pieces = new GameObject[paths.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"{parent.name}_{i}";
            piece.transform.SetParent(parent, false);

            if (i == 0)
            {
                PropSnapSockets.TryPlaceSocketAt(piece.transform, PropSnapSockets.SocketLeft, start, rotation);
            }
            else
            {
                var prevLeft = PropSnapSockets.FindSocket(pieces[i - 1].transform, PropSnapSockets.SocketLeft);
                PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, prevLeft);
            }

            pieces[i] = piece;
        }

        return pieces;
    }

    private static void TryBounds(GameObject go, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            min = Vector3.Min(min, renderer.bounds.min);
            max = Vector3.Max(max, renderer.bounds.max);
        }
    }

    private static float TopOf(Transform arm)
    {
        var top = float.MinValue;
        for (var i = 0; i < arm.childCount; i++)
            foreach (var renderer in arm.GetChild(i).GetComponentsInChildren<Renderer>(true))
                top = Mathf.Max(top, renderer.bounds.max.y);

        return top;
    }

    private static void BuildShell(Scene scene)
    {
        var span = RoomHalf * 2f;
        Slab(scene, "Floor", new Vector3(0f, -0.05f, 0f),
            new Vector3(span + WallThickness * 2f, 0.1f, span + WallThickness * 2f));
        Slab(scene, "Wall_back", new Vector3(0f, 1.5f, -RoomHalf - WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_front", new Vector3(0f, 1.5f, RoomHalf + WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_left", new Vector3(-RoomHalf - WallThickness * 0.5f, 1.5f, 0f),
            new Vector3(WallThickness, 3f, span));
        Slab(scene, "Wall_right", new Vector3(RoomHalf + WallThickness * 0.5f, 1.5f, 0f),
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
        camera.transform.SetPositionAndRotation(new Vector3(0.35f, 1.55f, 0.95f), Quaternion.Euler(16f, 196f, 0f));
        camera.fieldOfView = 56f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;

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
