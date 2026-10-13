// SINK TEST: a base run containing a sink cabinet, with a basin seated into it through the registration socket.
//
// The run is built the normal way — the sink cabinet is an ordinary base cabinet and mates by its Left/Right
// sockets like any other. The basin then DROPS IN: its SnapSocket_Sink is made to coincide with the cabinet's,
// which is a placement, not a mate.
//
// The report measures what a glance would not: how far the basin overhangs the cutout, where its underside
// lands relative to the cabinet's recess floor, and whether its deck ends up above or below the counter.
//
// Built in place. See BuildKitchenSocketSnapTest for why saving over a loaded scene path fails.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class BuildSinkTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/SinkTest.unity";
    private const string OutFile = "artifacts/sink-test.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private const string SinkCabinet = K + "CabinetBase_A_Sink Variant.prefab";
    private const string Basin = K + "Sink01 Variant.prefab";

    private static readonly string[] RunPrefabs =
    {
        K + "CabinetBase_A02 Variant.prefab",
        SinkCabinet,
        K + "CabinetBase_A04 Variant.prefab",
    };

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;

    public static string Run()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;

            // Only this tool's OWN generated scenes are cleared, and only in memory — opening in Single mode
            // would otherwise discard them. Anything else is refused rather than silently thrown away.
            if (!open.path.Contains("03_Tooling Scenes"))
                return $"!! '{open.name}' has unsaved changes. Save or close it, then rebuild.";

            Zombera.Editor.SceneDirtiness.ClearForTests(
                $"rebuilding {ScenePath} over generated scene '{open.name}'");
        }

        var report = new StringBuilder(4096);
        var exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
        var scene = exists
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);
        BuildShell(scene);

        var parent = new GameObject("SinkTest");
        SceneManager.MoveGameObjectToScene(parent, scene);

        // Wall at -Z, cabinets facing into the room. Chaining Right-onto-Left advances +X.
        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var wallPoint = new Vector3(0f, 0f, -RoomHalf);
        var start = wallPoint + new Vector3(-0.9f, 0f, 0f);

        GameObject sinkCabinet = null;
        GameObject previous = null;

        for (var i = 0; i < RunPrefabs.Length; i++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RunPrefabs[i]);
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"Run_{i}_{prefab.name.Replace(" Variant", string.Empty)}";
            piece.transform.SetParent(parent.transform, false);

            if (previous == null)
            {
                if (!PropSnapSockets.TryPlaceSocketAt(piece.transform, PropSnapSockets.SocketLeft, start,
                        rotation)) return "!! first piece has no Left socket";
            }
            else
            {
                var prevLeft = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft);
                if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, prevLeft))
                    return $"!! could not mate piece {i}";
            }

            if (RunPrefabs[i] == SinkCabinet) sinkCabinet = piece;
            previous = piece;
        }

        if (sinkCabinet == null) return "!! sink cabinet not placed";

        // ── DROP THE BASIN IN ────────────────────────────────────────────────────────────────────────────
        var basinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Basin);
        var basin = (GameObject)PrefabUtility.InstantiatePrefab(basinPrefab, scene);
        basin.name = "Basin_" + basinPrefab.name.Replace(" Variant", string.Empty);
        basin.transform.SetParent(parent.transform, false);

        var cabinetSocket = PropSnapSockets.FindSocket(sinkCabinet.transform, PropSnapSockets.SocketSink);
        if (cabinetSocket == null) return "!! sink cabinet has no SnapSocket_Sink";

        if (!PropSnapSockets.TryPlaceSocketAt(basin.transform, PropSnapSockets.SocketSink,
                cabinetSocket.position, rotation))
            return "!! basin has no SnapSocket_Sink";

        var basinSocket = PropSnapSockets.FindSocket(basin.transform, PropSnapSockets.SocketSink);
        var coincide = Vector3.Distance(cabinetSocket.position, basinSocket.position);

        // ── MEASURE WHAT A GLANCE WOULD MISS ────────────────────────────────────────────────────────────
        TryBounds(sinkCabinet, out _, out var cabinetMax);
        TryBounds(basin, out var basinMin, out var basinMax);

        var cutoutX = 0.6311f;   // measured earlier, at the same grid the cabinet socket was authored with
        var cutoutZ = 0.3901f;
        var cutoutCentre = cabinetSocket.position;

        var basinWidth = basinMax.x - basinMin.x;
        var basinDepth = basinMax.z - basinMin.z;

        report.AppendLine("══ SINK TEST ══");
        report.AppendLine($"run of {RunPrefabs.Length} base cabinets; sink cabinet at index " +
                          $"{System.Array.IndexOf(RunPrefabs, SinkCabinet)}");
        report.AppendLine($"cabinet SnapSocket_Sink world = {cabinetSocket.position}");
        report.AppendLine($"basin   SnapSocket_Sink world = {basinSocket.position}");
        report.AppendLine($"SOCKET COINCIDENCE = {coincide * 1000f:F4} mm  (a drop-in seat is a placement, so " +
                          "this should be 0)");
        report.AppendLine();
        report.AppendLine($"counter surface y = {cabinetMax.y:F4}");
        report.AppendLine($"cutout          {cutoutX:F4} wide x {cutoutZ:F4} deep, centre {cutoutCentre}");
        report.AppendLine($"basin footprint {basinWidth:F4} wide x {basinDepth:F4} deep");
        report.AppendLine($"OVERHANG: basin is {(basinWidth - cutoutX) * 1000f:F1} mm wider and " +
                          $"{(basinDepth - cutoutZ) * 1000f:F1} mm deeper than the cutout");
        report.AppendLine();
        report.AppendLine($"basin Y range = [{basinMin.y:F4}, {basinMax.y:F4}]");
        report.AppendLine($"  highest point is {(basinMax.y - cabinetMax.y) * 1000f:F1} mm " +
                          $"{(basinMax.y > cabinetMax.y ? "ABOVE" : "below")} the counter");
        report.AppendLine($"  lowest point is {basinMin.y * 1000f:F1} mm above the floor");
        report.AppendLine($"cabinet top y = {cabinetMax.y:F4}, cabinet recess floor was y = 0.1200");

        AddCameraAndLight(scene);

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = exists ? EditorSceneManager.SaveScene(scene) : EditorSceneManager.SaveScene(scene, ScenePath);
        report.AppendLine();
        report.AppendLine($"scene saved={saved} path={scene.path} objects={scene.rootCount}");

        Selection.activeGameObject = basin;
        SceneView.lastActiveSceneView?.FrameSelected();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool TryBounds(GameObject go, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return false;

        foreach (var renderer in renderers)
        {
            min = Vector3.Min(min, renderer.bounds.min);
            max = Vector3.Max(max, renderer.bounds.max);
        }

        return true;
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
        camera.transform.SetPositionAndRotation(new Vector3(0.15f, 1.55f, 0.15f), Quaternion.Euler(22f, 180f, 0f));
        camera.fieldOfView = 55f;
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
