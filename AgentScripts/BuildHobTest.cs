// A gas hob seated on a worktop through its centre socket.
//
// One socket each side is enough here because a hob only needs CENTRING — it is not dropping into a cutout, so
// there is no rim that has to reach an edge. The stove origins already sit on their contact plane, so the mating
// is a straight coincidence of the two SnapSocket_Hob positions and the base lands on the counter with no offset.
//
// TWO HObs ARE PLACED ON PURPOSE: GasStove04 (0.3998 wide) fits inside one 0.4119 cabinet, while GasStove03
// (0.8461) straddles three. Both are correct results of the same rule, and seeing them side by side is the point
// — the rule centres a hob on a cabinet and says nothing about how many cabinets it then covers.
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

public static class BuildHobTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/HobTest.unity";
    private const string OutFile = "artifacts/hob-test.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string HobSocket = "SnapSocket_Hob";

    private static readonly string[] RunPrefabs =
    {
        K + "CabinetBase_A01 Variant.prefab",
        K + "CabinetBase_B01 Variant.prefab",
        K + "CabinetBase_C01 Variant.prefab",
        K + "CabinetBase_D01 Variant.prefab",
        K + "CabinetBase_E01 Variant.prefab",
        K + "CabinetBase_F01 Variant.prefab",
        K + "CabinetBase_G01 Variant.prefab",
    };

    /// <summary>Which cabinet each hob sits on, and which hob.</summary>
    private static readonly (int Cabinet, string Hob)[] Hobs =
    {
        (1, K + "GasStove04 Variant.prefab"),
        (4, K + "GasStove03 Variant.prefab"),
    };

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

        var parent = new GameObject("HobTest");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var wallPoint = new Vector3(0f, 0f, -RoomHalf);

        // Run along the wall, chained Right-onto-Left so it advances +X from the left-hand end.
        var arm = new GameObject("Base_Run");
        arm.transform.SetParent(parent.transform, false);

        var cabinets = new GameObject[RunPrefabs.Length];
        for (var i = 0; i < RunPrefabs.Length; i++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RunPrefabs[i]);
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"Cab_{i}_{prefab.name.Replace(" Variant", string.Empty)}";
            piece.transform.SetParent(arm.transform, false);

            if (i == 0)
            {
                var start = wallPoint + new Vector3(-1.35f, 0f, 0f);
                if (!PropSnapSockets.TryPlaceSocketAt(piece.transform, PropSnapSockets.SocketLeft, start,
                        rotation)) return "!! first cabinet has no Left socket";
            }
            else
            {
                var prevLeft = PropSnapSockets.FindSocket(cabinets[i - 1].transform, PropSnapSockets.SocketLeft);
                if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, prevLeft))
                    return $"!! could not mate cabinet {i}";
            }

            cabinets[i] = piece;
        }

        var counterY = TopOf(arm.transform);
        var worstSeat = 0f;
        var seats = new List<string>(4);

        foreach (var (index, hobPath) in Hobs)
        {
            if (index >= cabinets.Length) continue;

            var hobPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(hobPath);
            var hob = (GameObject)PrefabUtility.InstantiatePrefab(hobPrefab, scene);
            hob.name = $"Hob_on_cab{index}_{hobPrefab.name.Replace(" Variant", string.Empty)}";
            hob.transform.SetParent(parent.transform, false);

            var target = PropSnapSockets.FindSocket(cabinets[index].transform, HobSocket);
            if (target == null) return $"!! cabinet {index} has no {HobSocket}";

            if (!PropSnapSockets.TryPlaceSocketAt(hob.transform, HobSocket, target.position, rotation))
                return $"!! {hobPrefab.name} has no {HobSocket}";

            var placed = PropSnapSockets.FindSocket(hob.transform, HobSocket);
            var coincide = Vector3.Distance(target.position, placed.position);
            worstSeat = Mathf.Max(worstSeat, coincide);

            TryBounds(hob, out var hobMin, out var hobMax);
            var overhang = hobMax.x - hobMin.x - 0.4119f;

            seats.Add($"  {hobPrefab.name.Replace(" Variant", string.Empty),-12} on cabinet {index}   " +
                      $"coincide={coincide * 1000f:F4} mm   base y={hobMin.y:F4} (counter {counterY:F4})   " +
                      $"width {hobMax.x - hobMin.x:F4} -> {overhang * 1000f:+0.0;-0.0;0.0} mm vs one cabinet");
        }

        AddCameraAndLight(scene);

        report.AppendLine("══ HOB TEST ══");
        report.AppendLine($"run of {RunPrefabs.Length} cabinets along the wall, counter top y = {counterY:F4}");
        report.AppendLine($"cabinet worktop width = 0.4119 (these are half-width units)");
        report.AppendLine();
        report.AppendLine("══ SEATS ══");
        foreach (var seat in seats) report.AppendLine(seat);
        report.AppendLine();
        report.AppendLine($"worst socket coincidence = {worstSeat * 1000f:F4} mm");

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
        camera.transform.SetPositionAndRotation(new Vector3(0.05f, 1.72f, 0.75f), Quaternion.Euler(26f, 180f, 0f));
        camera.fieldOfView = 58f;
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
