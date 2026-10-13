// MANY SINKS TEST: sink cabinets along ALL FOUR walls, each with a different basin dropped into it.
//
// The cabinets are ordinary base cabinets and mate by their Left/Right run sockets. The basins then DROP IN:
// each basin's SnapSocket_Sink is made to coincide with its cabinet's, which is a placement, not a mate.
//
// Per wall the run direction comes from the rotation, not from a hardcoded axis: rotation = LookRotation(-inward
// normal), and chaining Right-onto-Left advances along rotation * Vector3.right. Guessing the direction per wall
// is how a run ends up buried in plaster.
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

public static class BuildManySinksTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/ManySinksTest.unity";
    private const string OutFile = "artifacts/many-sinks-test.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private const string SocketSink = "SnapSocket_Sink";

    /// <summary>Two sink cabinets per wall, cycling the seven families.</summary>
    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;
    private const int PerWall = 2;

    /// <summary>The common hole the basin corners were sized to at 160 cells.</summary>
    private const float HoleWidth = 0.6311f;
    private const float HoleDepth = 0.4995f;

    /// <summary>The four corner sockets and their sign in the cabinet's local frame, front = -Z.</summary>
    private static readonly (string Name, Vector2Int Sign)[] Corners =
    {
        ("SnapSocket_SinkFrontLeft", new Vector2Int(-1, -1)),
        ("SnapSocket_SinkFrontRight", new Vector2Int(1, -1)),
        ("SnapSocket_SinkBackLeft", new Vector2Int(-1, 1)),
        ("SnapSocket_SinkBackRight", new Vector2Int(1, 1)),
    };

    /// <summary>Inward normal per wall: -Z, +X, +Z, -X — all four sides.</summary>
    private static readonly Vector3[] InwardNormals =
    {
        new(0f, 0f, 1f), new(-1f, 0f, 0f), new(0f, 0f, -1f), new(1f, 0f, 0f),
    };

    private static readonly string[] WallNames = { "-Z back", "+X right", "+Z front", "-X left" };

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

        var parent = new GameObject("ManySinks");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var placed = 0;
        var worstCoincide = 0f;
        var worstJointGap = 0f;
        var worstOverlapErr = 0f;
        var cabinetIndex = 0;
        var basinIndex = 0;
        var seats = new List<string>(16);

        for (var wall = 0; wall < InwardNormals.Length; wall++)
        {
            var normal = InwardNormals[wall];
            var rotation = Quaternion.LookRotation(-normal, Vector3.up);
            var direction = rotation * Vector3.right;
            var wallMid = normal * -RoomHalf;

            var arm = new GameObject($"Wall{wall}_{WallNames[wall]}");
            arm.transform.SetParent(parent.transform, false);

            GameObject previous = null;
            for (var i = 0; i < PerWall; i++)
            {
                var family = Families[cabinetIndex % Families.Length];
                var path = $"{K}CabinetBase_{family}_Sink Variant.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) return "!! missing " + path;

                var cabinet = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                cabinet.name = $"W{wall}_Cab{i}_{family}_Sink";
                cabinet.transform.SetParent(arm.transform, false);

                if (previous == null)
                {
                    var start = wallMid + direction * 0.85f;
                    if (!PropSnapSockets.TryPlaceSocketAt(cabinet.transform, PropSnapSockets.SocketLeft, start,
                            rotation)) return "!! no Left socket";
                }
                else
                {
                    var prevLeft = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft);
                    if (!PropSnapSockets.TryMateTo(cabinet.transform, PropSnapSockets.SocketRight, prevLeft))
                        return "!! could not mate a sink cabinet";

                    var gap = Vector3.Distance(
                        PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft).position,
                        PropSnapSockets.FindSocket(cabinet.transform, PropSnapSockets.SocketRight).position);
                    worstJointGap = Mathf.Max(worstJointGap, gap);

                    var overlap = Mathf.Min(Extent(previous, direction, false), Extent(cabinet, direction, false)) -
                                  Mathf.Max(Extent(previous, direction, true), Extent(cabinet, direction, true));
                    worstOverlapErr = Mathf.Max(worstOverlapErr, Mathf.Abs(overlap - 0.010f));
                }

                // ── DROP A BASIN IN ──────────────────────────────────────────────────────────────────────
                var basinNumber = basinIndex % 7 + 1;
                var basinPath = $"{K}Sink{basinNumber:00} Variant.prefab";
                var basinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basinPath);
                if (basinPrefab == null) return "!! missing " + basinPath;

                var basin = (GameObject)PrefabUtility.InstantiatePrefab(basinPrefab, scene);
                basin.name = $"W{wall}_Basin{i}_Sink{basinNumber:00}";
                basin.transform.SetParent(parent.transform, false);

                var cabinetSocket = PropSnapSockets.FindSocket(cabinet.transform, SocketSink);
                if (cabinetSocket == null) return $"!! {family}_Sink has no {SocketSink}";

                // SOCKET TO SOCKET: the basin's FrontLeft lands on the CABINET's FrontLeft. Both sides now carry
                // four corners, so every corner is checked against its own partner. The previous version checked
                // against a rectangle computed from constants in this file, which is precisely what let six
                // basins report 0.000 mm while disagreeing with their own cabinet's actual gap.
                var cabinetFrontLeft = PropSnapSockets.FindSocket(cabinet.transform, Corners[0].Name);
                if (cabinetFrontLeft == null)
                    return $"!! {family}_Sink has no {Corners[0].Name}";

                if (!PropSnapSockets.TryPlaceSocketAt(basin.transform, Corners[0].Name,
                        cabinetFrontLeft.position, rotation))
                    return $"!! Sink{basinNumber:00} has no {Corners[0].Name}";

                var worstCorner = 0f;
                foreach (var (cornerName, _) in Corners)
                {
                    var basinCorner = PropSnapSockets.FindSocket(basin.transform, cornerName);
                    var cabinetCorner = PropSnapSockets.FindSocket(cabinet.transform, cornerName);
                    if (basinCorner == null || cabinetCorner == null)
                    {
                        worstCorner = float.NaN;
                        break;
                    }

                    worstCorner = Mathf.Max(worstCorner,
                        Vector3.Distance(basinCorner.position, cabinetCorner.position));
                }

                var coincide = worstCorner;
                worstCoincide = Mathf.Max(worstCoincide, coincide);

                TryBounds(basin, out var basinMin, out var basinMax);
                seats.Add($"  W{wall} cab{i} {family}_Sink <- Sink{basinNumber:00}: " +
                          $"coincide={coincide * 1000f:F4} mm  " +
                          $"basin y=[{basinMin.y:F4},{basinMax.y:F4}]  " +
                          $"lowest is {(basinMin.y - 0.1200f) * 1000f:+0.0;-0.0;0.0} mm vs the recess floor");

                previous = cabinet;
                cabinetIndex++;
                basinIndex++;
                placed++;
            }
        }

        AddCameraAndLight(scene);

        report.AppendLine("══ MANY SINKS — sink cabinets on all four walls ══");
        report.AppendLine($"sink cabinets placed = {placed}  ({PerWall} per wall, families cycled)");
        report.AppendLine($"basins seated        = {placed} (types cycled 01..07)");
        report.AppendLine($"worst socket coincidence = {worstCoincide * 1000f:F4} mm");
        report.AppendLine($"worst run joint gap      = {worstJointGap * 1000f:F4} mm");
        report.AppendLine($"worst overlap error      = {worstOverlapErr * 1000f:F4} mm  (against 10 mm)");
        report.AppendLine();
        report.AppendLine("══ SEATS (basin lowest vs the cabinet's recess floor at y=0.1200) ══");
        foreach (var seat in seats) report.AppendLine(seat);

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
        // Steep and high enough to hold all four runs: the 6 m room at 6.2 m on a 72 degree tilt framed only the
        // far two walls and cut the near run off at the bottom edge.
        camera.transform.SetPositionAndRotation(new Vector3(0f, 8.6f, 0.15f), Quaternion.Euler(83f, 0f, 0f));
        camera.fieldOfView = 58f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;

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
