// Every gas stove, each seated on its own cabinet so all seven can be compared at once.
//
// THE CABINETS ARE SPACED, NOT CHAINED. Chaining them into a run would put them 0.42 apart and the wide hobs -
// GasStove03 is 0.8461, GasStove05 0.7605 - would overlap their neighbours, hiding the very shapes this scene
// exists to show. Each cabinet is placed independently on the wall at 0.85 m pitch, wide enough for the widest
// hob to sit clear, and each stove is then seated through its own centre socket.
//
// Seating is by socket on every one, so this doubles as a check that all seven register the same way rather than
// only the two the earlier test used.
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

public static class BuildAllStovesTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/AllStovesTest.unity";
    private const string OutFile = "artifacts/all-stoves-test.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string HobSocket = "SnapSocket_Hob";

    private static readonly string[] Stoves =
    {
        K + "GasStove01 Variant.prefab", K + "GasStove02 Variant.prefab",
        K + "GasStove03 Variant.prefab", K + "GasStove04 Variant.prefab",
        K + "GasStove05 Variant.prefab", K + "GasStove06 Variant.prefab",
        K + "GasStove07 Variant.prefab",
    };

    private const string Cabinet = K + "CabinetBase_A01 Variant.prefab";

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;
    private const float Pitch = 0.85f;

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

        var parent = new GameObject("AllStoves");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var wallPoint = new Vector3(0f, 0f, -RoomHalf);
        var cabinetPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Cabinet);

        var seats = new List<string>(8);
        var worstSeat = 0f;
        var worstBase = 0f;
        float counterY = 0f;

        for (var i = 0; i < Stoves.Length; i++)
        {
            // Left to right, centred on the wall.
            var x = (i - (Stoves.Length - 1) * 0.5f) * Pitch;

            var cabinet = (GameObject)PrefabUtility.InstantiatePrefab(cabinetPrefab, scene);
            cabinet.name = $"Cab_{i}";
            cabinet.transform.SetParent(parent.transform, false);
            if (!PropSnapSockets.TryPlaceSocketAt(cabinet.transform, PropSnapSockets.SocketLeft,
                    wallPoint + new Vector3(x, 0f, 0f), rotation)) return "!! cabinet has no Left socket";

            if (i == 0) counterY = TopOf(cabinet.transform);

            var stovePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Stoves[i]);
            var stove = (GameObject)PrefabUtility.InstantiatePrefab(stovePrefab, scene);
            stove.name = $"Stove{i + 1:00}_x{x:F2}";
            stove.transform.SetParent(parent.transform, false);

            var target = PropSnapSockets.FindSocket(cabinet.transform, HobSocket);
            if (target == null) return $"!! cabinet has no {HobSocket}";

            if (!PropSnapSockets.TryPlaceSocketAt(stove.transform, HobSocket, target.position, rotation))
                return $"!! {stovePrefab.name} has no {HobSocket}";

            var placed = PropSnapSockets.FindSocket(stove.transform, HobSocket);
            var coincide = Vector3.Distance(target.position, placed.position);
            worstSeat = Mathf.Max(worstSeat, coincide);

            TryBounds(stove, out var min, out var max);
            worstBase = Mathf.Max(worstBase, Mathf.Abs(min.y - counterY));

            seats.Add($"  GasStove{i + 1:00}  {max.x - min.x:F4} wide x {max.z - min.z:F4} deep x " +
                      $"{max.y - min.y:F4} tall   coincide={coincide * 1000f:F4} mm   base y={min.y:F4}");
        }

        AddCameraAndLight(scene);

        report.AppendLine("══ ALL SEVEN GAS STOVES, each on its own cabinet ══");
        report.AppendLine($"cabinets at {Pitch:F2} m pitch, counter top y = {counterY:F4}");
        report.AppendLine();
        foreach (var seat in seats) report.AppendLine(seat);
        report.AppendLine();
        report.AppendLine($"worst socket coincidence = {worstSeat * 1000f:F4} mm");
        report.AppendLine($"worst base off the counter = {worstBase * 1000f:F4} mm");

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

    private static float TopOf(Transform go)
    {
        var top = float.MinValue;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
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
        // Far enough back and wide enough to hold all seven at 0.85 m pitch: about 6 m of wall.
        camera.transform.SetPositionAndRotation(new Vector3(0f, 1.95f, 1.35f), Quaternion.Euler(14f, 180f, 0f));
        camera.fieldOfView = 62f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;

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
